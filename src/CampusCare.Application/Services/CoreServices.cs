using CampusCare.Application.Common;
using CampusCare.Application.Dtos;
using CampusCare.Application.Interfaces;
using CampusCare.Domain.Entities;
using CampusCare.Domain.Enums;
using CampusCare.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CampusCare.Application.Services;

public class AuditService(IAppDbContext db, ICurrentUser user, IClock clock) : IAuditService
{
    public void Log(string action, string entityName, string? entityId, string? details = null) =>
        db.AuditLogs.Add(new AuditLog
        {
            UserId = user.Id,
            Action = action,
            EntityName = entityName,
            EntityId = entityId,
            Details = details,
            CreatedAt = clock.UtcNow
        });
}

public class AssignmentService(IAppDbContext db) : IAssignmentService
{
    private static readonly TicketStatus[] ActiveStatuses =
        [TicketStatus.Assigned, TicketStatus.InProgress, TicketStatus.Escalated, TicketStatus.Reopened, TicketStatus.OnHold];

    private static int Weight(Priority p) => p switch
    {
        Priority.Critical => 4,
        Priority.High => 3,
        Priority.Medium => 2,
        _ => 1
    };

    public async Task<AppUser?> PickStaffAsync(int departmentId, CancellationToken ct = default)
    {
        var staff = await db.InRole(Roles.Staff)
            .Where(u => u.DepartmentId == departmentId && u.IsActive && u.IsAvailable)
            .ToListAsync(ct);
        if (staff.Count == 0) return null;

        var active = await db.Tickets
            .Where(t => t.DepartmentId == departmentId && t.AssignedToId != null && ActiveStatuses.Contains(t.Status))
            .Select(t => new { t.AssignedToId, t.Priority })
            .ToListAsync(ct);

        var load = active
            .GroupBy(a => a.AssignedToId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(a => Weight(a.Priority)));

        return staff
            .OrderBy(s => load.GetValueOrDefault(s.Id))
            .ThenBy(s => s.Id)
            .First();
    }

    public void Apply(Ticket ticket, AppUser staff, int? assignedById, bool automatic, string? reason, DateTime now)
    {
        if (ticket.Status is TicketStatus.Resolved or TicketStatus.Closed or TicketStatus.Rejected)
            throw new BusinessRuleException($"A {ticket.Status} ticket cannot be assigned.");

        foreach (var open in ticket.Assignments.Where(a => a.UnassignedAt == null))
            open.UnassignedAt = now;

        ticket.Assignments.Add(new TicketAssignment
        {
            AssignedToId = staff.Id,
            AssignedById = assignedById,
            AssignedAt = now,
            IsAutomatic = automatic,
            Reason = reason
        });
        ticket.AssignedToId = staff.Id;

        var old = ticket.Status;
        if (old != TicketStatus.Assigned)
        {
            ticket.Status = TicketStatus.Assigned;
            ticket.History.Add(new TicketHistory
            {
                OldStatus = old,
                NewStatus = TicketStatus.Assigned,
                ChangedById = assignedById,
                Note = reason,
                ChangedAt = now
            });
        }
    }
}

public class SlaService(IAppDbContext db, IOptions<SlaOptions> options, IMemoryCache cache) : ISlaService
{
    private const string CacheKey = "sla-configs";

    private async Task<List<SlaConfiguration>> LoadAsync(CancellationToken ct)
    {
        var configs = await cache.GetOrCreateAsync(CacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
            return await db.SlaConfigurations.AsNoTracking().ToListAsync(ct);
        });
        return configs ?? new List<SlaConfiguration>();
    }

    public async Task<(DateTime ResponseDueAt, DateTime ResolutionDueAt)> CalculateDueDatesAsync(
        Priority priority, DateTime startUtc, CancellationToken ct = default)
    {
        var config = (await LoadAsync(ct)).FirstOrDefault(c => c.Priority == priority)
                     ?? throw new BusinessRuleException($"No SLA is configured for {priority} priority.");

        var calc = new SlaCalculator(options.Value);
        return (calc.AddMinutes(startUtc, config.ResponseMinutes, config.UseBusinessHours),
                calc.AddMinutes(startUtc, config.ResolutionMinutes, config.UseBusinessHours));
    }

    public async Task<IReadOnlyList<SlaConfigDto>> GetConfigurationsAsync(CancellationToken ct = default) =>
        (await LoadAsync(ct))
            .OrderByDescending(c => c.Priority)
            .Select(c => new SlaConfigDto(c.Priority, c.ResponseMinutes, c.ResolutionMinutes, c.ReminderThresholdPercent, c.UseBusinessHours))
            .ToList();

    public async Task<SlaConfigDto> UpdateConfigurationAsync(Priority priority, UpdateSlaRequest r, CancellationToken ct = default)
    {
        if (r.ResponseMinutes <= 0 || r.ResolutionMinutes <= 0 || r.ResponseMinutes > r.ResolutionMinutes)
            throw new BusinessRuleException("Response and resolution times must be positive and response must not exceed resolution.");
        if (r.ReminderThresholdPercent is < 1 or > 99)
            throw new BusinessRuleException("Reminder threshold must be between 1 and 99 percent.");

        var config = await db.SlaConfigurations.FirstOrDefaultAsync(c => c.Priority == priority, ct);
        if (config is null)
        {
            config = new SlaConfiguration { Priority = priority };
            db.SlaConfigurations.Add(config);
        }

        config.ResponseMinutes = r.ResponseMinutes;
        config.ResolutionMinutes = r.ResolutionMinutes;
        config.ReminderThresholdPercent = r.ReminderThresholdPercent;
        config.UseBusinessHours = r.UseBusinessHours;
        await db.SaveChangesAsync(ct);
        cache.Remove(CacheKey);

        return new SlaConfigDto(priority, config.ResponseMinutes, config.ResolutionMinutes, config.ReminderThresholdPercent, config.UseBusinessHours);
    }
}

public class CategoryClassifier(IAppDbContext db) : ICategoryClassifier
{
    /// <summary>Keyword-based auto classification: the category with the most keyword hits wins.</summary>
    public async Task<Category?> ClassifyAsync(string title, string? description, CancellationToken ct = default)
    {
        var text = " " + TextSimilarity.Normalize($"{title} {description}") + " ";
        var categories = await db.Categories.AsNoTracking()
            .Where(c => c.IsActive && c.Keywords != null)
            .ToListAsync(ct);

        Category? best = null;
        var bestScore = 0;
        foreach (var category in categories)
        {
            var score = category.Keywords!
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(k => TextSimilarity.Normalize(k).Trim())
                .Where(k => k.Length > 0)
                .Count(k => text.Contains(" " + k + " "));

            if (score > bestScore)
            {
                best = category;
                bestScore = score;
            }
        }

        return best;
    }
}

public class DuplicateDetectionService(IAppDbContext db, IClock clock) : IDuplicateDetectionService
{
    public const double Threshold = 0.4;
    private static readonly TicketStatus[] OpenStatuses =
        [TicketStatus.Submitted, TicketStatus.Assigned, TicketStatus.InProgress, TicketStatus.OnHold, TicketStatus.Escalated, TicketStatus.Reopened];

    /// <summary>
    /// Looks for open tickets in the same category and building during the last 72 hours whose
    /// text is similar enough to be the same underlying problem.
    /// </summary>
    public async Task<IReadOnlyList<DuplicateCandidateDto>> FindCandidatesAsync(
        int categoryId, Location location, string title, string? description, CancellationToken ct = default)
    {
        var since = clock.UtcNow.AddHours(-72);
        var building = location.Building;

        var recent = await db.Tickets.AsNoTracking()
            .Where(t => t.CategoryId == categoryId
                        && t.CreatedAt >= since
                        && OpenStatuses.Contains(t.Status)
                        && t.Location.Building == building)
            .Select(t => new { t.Id, t.TicketNumber, t.Title, t.Description, t.Status })
            .ToListAsync(ct);

        var text = $"{title} {description}";
        return recent
            .Select(t => new DuplicateCandidateDto(t.Id, t.TicketNumber, t.Title, t.Status,
                Math.Round(TextSimilarity.Jaccard(text, $"{t.Title} {t.Description}"), 2)))
            .Where(c => c.Similarity >= Threshold)
            .OrderByDescending(c => c.Similarity)
            .Take(5)
            .ToList();
    }
}

public class NotificationService(IAppDbContext db, ICurrentUser user, IClock clock, IEmailSender email,
    ILogger<NotificationService> logger) : INotificationService
{
    public void Enqueue(int userId, string title, string message, NotificationType type, Ticket? ticket = null, bool sendEmail = true) =>
        db.Notifications.Add(new Notification
        {
            UserId = userId,
            Title = title,
            Message = message,
            Type = type,
            Ticket = ticket,
            SendEmail = sendEmail,
            CreatedAt = clock.UtcNow
        });

    public async Task<IReadOnlyList<NotificationDto>> ListAsync(bool unreadOnly, CancellationToken ct = default)
    {
        var uid = user.RequireId();
        var query = db.Notifications.AsNoTracking().Where(n => n.UserId == uid);
        if (unreadOnly) query = query.Where(n => !n.IsRead);

        return await query
            .OrderByDescending(n => n.CreatedAt)
            .Take(100)
            .Select(n => new NotificationDto(n.Id, n.Title, n.Message, n.Type, n.TicketId, n.IsRead, n.CreatedAt))
            .ToListAsync(ct);
    }

    public Task<int> UnreadCountAsync(CancellationToken ct = default)
    {
        var uid = user.RequireId();
        return db.Notifications.CountAsync(n => n.UserId == uid && !n.IsRead, ct);
    }

    public async Task MarkReadAsync(int id, CancellationToken ct = default)
    {
        var uid = user.RequireId();
        var n = await db.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == uid, ct)
                ?? throw new NotFoundException("Notification not found.");
        n.IsRead = true;
        await db.SaveChangesAsync(ct);
    }

    public async Task MarkAllReadAsync(CancellationToken ct = default)
    {
        var uid = user.RequireId();
        var unread = await db.Notifications.Where(n => n.UserId == uid && !n.IsRead).ToListAsync(ct);
        foreach (var n in unread) n.IsRead = true;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Sends queued emails after the transaction that created them has committed.</summary>
    public async Task<int> DispatchPendingEmailsAsync(CancellationToken ct = default)
    {
        var pending = await db.Notifications
            .Include(n => n.User)
            .Where(n => n.SendEmail && !n.EmailSent)
            .OrderBy(n => n.Id)
            .Take(50)
            .ToListAsync(ct);

        var sent = 0;
        foreach (var n in pending)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(n.User.Email))
                    await email.SendAsync(n.User.Email, $"[CampusCare] {n.Title}", n.Message, ct);
                n.EmailSent = true;
                sent++;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Email for notification {Id} failed; will retry.", n.Id);
            }
        }

        if (pending.Count > 0) await db.SaveChangesAsync(ct);
        return sent;
    }
}
