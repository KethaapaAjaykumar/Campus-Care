using CampusCare.Application.Common;
using CampusCare.Application.Dtos;
using CampusCare.Application.Interfaces;
using CampusCare.Domain;
using CampusCare.Domain.Entities;
using CampusCare.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CampusCare.Application.Services;

/// <summary>
/// The SLA monitor. Runs outside any HTTP request (see SlaMonitorService in Infrastructure).
///   75% of the window used  -> reminder to the assignee
///   response deadline passed -> response breach flagged
///   resolution deadline passed -> breach flagged, escalated to the department head (level 1)
///   overdue by another 50% of the window -> escalated to an admin (level 2)
///   resolved for N hours without being reopened -> closed automatically
/// </summary>
public class EscalationService(IAppDbContext db, INotificationService notifier, IClock clock, IOptions<SlaOptions> options) : IEscalationService
{
    private static readonly TicketStatus[] Monitored =
        [TicketStatus.Submitted, TicketStatus.Assigned, TicketStatus.InProgress, TicketStatus.Escalated, TicketStatus.Reopened];

    public async Task<EscalationRunResult> RunAsync(CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        int reminders = 0, breaches = 0, responseBreaches = 0, escalations = 0;

        var thresholds = await db.SlaConfigurations.AsNoTracking().ToDictionaryAsync(c => c.Priority, c => c.ReminderThresholdPercent, ct);
        var heads = await db.InRole(Roles.DepartmentHead).Where(u => u.IsActive).ToListAsync(ct);
        var admin = await db.InRole(Roles.Admin).Where(u => u.IsActive).OrderBy(u => u.Id).FirstOrDefaultAsync(ct);

        var tickets = await db.Tickets
            .Include(t => t.Escalations)
            .Include(t => t.History)
            .Where(t => Monitored.Contains(t.Status))
            .ToListAsync(ct);

        foreach (var t in tickets)
        {
            var head = heads.FirstOrDefault(h => h.DepartmentId == t.DepartmentId);
            var notifyTarget = t.AssignedToId ?? head?.Id;
            var consumed = t.SlaPercentConsumed(now);
            var threshold = thresholds.GetValueOrDefault(t.Priority, 75);

            // 1. Reminder
            if (!t.ReminderSent && consumed >= threshold && now < t.ResolutionDueAt)
            {
                t.ReminderSent = true;
                reminders++;
                if (notifyTarget is int target)
                    notifier.Enqueue(target, "SLA reminder",
                        $"{t.TicketNumber} has used {consumed:0}% of its resolution time (due {t.ResolutionDueAt:dd MMM HH:mm} UTC).",
                        NotificationType.Reminder, t);
            }

            // 2. Response SLA
            if (!t.IsResponseBreached && t.FirstRespondedAt is null && now > t.ResponseDueAt)
            {
                t.IsResponseBreached = true;
                responseBreaches++;
                if (notifyTarget is int target)
                    notifier.Enqueue(target, "First response overdue",
                        $"{t.TicketNumber} has not had a first response yet.", NotificationType.SlaBreach, t);
            }

            // 3. Resolution SLA breach -> level 1 escalation
            if (!t.IsSlaBreached && now >= t.ResolutionDueAt)
            {
                t.IsSlaBreached = true;
                breaches++;
                if (Escalate(t, head, 1, "Resolution SLA breached", now)) escalations++;
                if (t.AssignedToId is int assignee)
                    notifier.Enqueue(assignee, "SLA breached", $"{t.TicketNumber} is past its deadline.", NotificationType.SlaBreach, t);
                notifier.Enqueue(t.CreatedById, "Your complaint is delayed",
                    $"{t.TicketNumber} is taking longer than promised. We have escalated it.", NotificationType.SlaBreach, t, sendEmail: false);
            }

            // 4. Level 2 escalation to an admin
            var window = (t.ResolutionDueAt - t.SlaStartedAt).TotalMinutes;
            if (t.IsSlaBreached && t.EscalationLevel == 1 && now >= t.ResolutionDueAt.AddMinutes(window * 0.5))
            {
                if (Escalate(t, admin, 2, "Still unresolved long after the SLA deadline", now)) escalations++;
            }
        }

        // 5. Auto-close
        var closeBefore = now.AddHours(-options.Value.AutoCloseAfterHours);
        var autoClose = await db.Tickets
            .Include(t => t.History)
            .Where(t => t.Status == TicketStatus.Resolved && t.ResolvedAt != null && t.ResolvedAt <= closeBefore)
            .ToListAsync(ct);
        foreach (var t in autoClose)
        {
            t.Status = TicketStatus.Closed;
            t.ClosedAt = now;
            t.History.Add(new TicketHistory
            {
                OldStatus = TicketStatus.Resolved,
                NewStatus = TicketStatus.Closed,
                Note = $"Closed automatically after {options.Value.AutoCloseAfterHours}h without reopening",
                ChangedAt = now
            });
        }

        await db.SaveChangesAsync(ct);
        return new EscalationRunResult(reminders, breaches, responseBreaches, escalations, autoClose.Count);
    }

    private bool Escalate(Ticket t, AppUser? to, int level, string reason, DateTime now)
    {
        if (to is null) return false;

        t.Escalations.Add(new Escalation { EscalatedToId = to.Id, Level = level, Reason = reason, EscalatedAt = now });
        t.EscalationLevel = level;

        if (t.Status != TicketStatus.Escalated && TicketWorkflow.IsAllowed(t.Status, TicketStatus.Escalated))
        {
            t.History.Add(new TicketHistory { OldStatus = t.Status, NewStatus = TicketStatus.Escalated, Note = reason, ChangedAt = now });
            t.Status = TicketStatus.Escalated;
        }

        notifier.Enqueue(to.Id, $"Escalation level {level}", $"{t.TicketNumber} ({t.Priority}): {reason}.", NotificationType.Escalation, t);
        return true;
    }
}
