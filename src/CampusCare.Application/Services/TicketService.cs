using CampusCare.Application.Common;
using CampusCare.Application.Dtos;
using CampusCare.Application.Interfaces;
using CampusCare.Domain;
using CampusCare.Domain.Entities;
using CampusCare.Domain.Enums;
using CampusCare.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace CampusCare.Application.Services;

public class TicketService(
    IAppDbContext db,
    ICurrentUser user,
    IClock clock,
    ISlaService sla,
    IAssignmentService assignment,
    IDuplicateDetectionService duplicates,
    ICategoryClassifier classifier,
    INotificationService notifier,
    IAuditService audit,
    IFileStorage storage) : ITicketService
{
    private static readonly string[] AllowedExtensions = [".jpg", ".jpeg", ".png", ".pdf"];
    private const long MaxAttachmentBytes = 5 * 1024 * 1024;

    // ------------------------------------------------------------------ create

    public async Task<TicketDetailDto> CreateAsync(CreateTicketRequest req, CancellationToken ct = default)
    {
        var uid = user.RequireId();
        if (string.IsNullOrWhiteSpace(req.Title) || req.Title.Trim().Length > 200)
            throw new BusinessRuleException("Title is required and must be at most 200 characters.");
        if (string.IsNullOrWhiteSpace(req.Description))
            throw new BusinessRuleException("Description is required.");

        var location = await db.Locations.AsNoTracking().FirstOrDefaultAsync(l => l.Id == req.LocationId, ct)
                       ?? throw new NotFoundException("Location not found.");

        Category category;
        if (req.CategoryId is int categoryId)
        {
            category = await db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == categoryId && c.IsActive, ct)
                       ?? throw new NotFoundException("Category not found.");
        }
        else
        {
            category = await classifier.ClassifyAsync(req.Title, req.Description, ct)
                       ?? throw new BusinessRuleException("The category could not be detected automatically. Please choose one.");
        }

        var now = clock.UtcNow;
        var priority = req.Priority ?? category.DefaultPriority;
        var (responseDue, resolutionDue) = await sla.CalculateDueDatesAsync(priority, now, ct);
        var candidates = await duplicates.FindCandidatesAsync(category.Id, location, req.Title, req.Description, ct);
        var duplicate = candidates.FirstOrDefault();

        var ticket = new Ticket
        {
            Title = req.Title.Trim(),
            Description = req.Description.Trim(),
            Priority = priority,
            Status = TicketStatus.Submitted,
            CategoryId = category.Id,
            DepartmentId = category.DepartmentId,
            LocationId = location.Id,
            CreatedById = uid,
            CreatedAt = now,
            SlaStartedAt = now,
            ResponseDueAt = responseDue,
            ResolutionDueAt = resolutionDue,
            DuplicateOfTicketId = duplicate?.TicketId
        };
        AddHistory(ticket, null, TicketStatus.Submitted, uid, "Ticket created");

        var staff = await assignment.PickStaffAsync(category.DepartmentId, ct);
        if (staff is not null)
        {
            assignment.Apply(ticket, staff, null, true, "Auto-assigned to the staff member with the lowest workload", now);
            notifier.Enqueue(staff.Id, "New ticket assigned",
                $"{priority} priority: \"{ticket.Title}\" at {location.DisplayName}.", NotificationType.Assignment, ticket);
        }
        else
        {
            var heads = await db.InRole(Roles.DepartmentHead)
                .Where(u => u.DepartmentId == category.DepartmentId && u.IsActive).ToListAsync(ct);
            foreach (var head in heads)
                notifier.Enqueue(head.Id, "Unassigned ticket",
                    $"No staff were available for \"{ticket.Title}\". Please assign it manually.", NotificationType.Assignment, ticket);
        }

        notifier.Enqueue(uid, "Complaint received",
            $"We received \"{ticket.Title}\". Expected resolution by {resolutionDue:dd MMM yyyy HH:mm} UTC.",
            NotificationType.General, ticket);
        if (duplicate is not null)
            notifier.Enqueue(uid, "Possible duplicate",
                $"Your complaint looks similar to {duplicate.TicketNumber}. We linked them so the team fixes both together.",
                NotificationType.Duplicate, ticket, sendEmail: false);

        db.Tickets.Add(ticket);
        await SaveWithTicketNumberAsync(ticket, now.Year, ct);

        audit.Log("TicketCreated", nameof(Ticket), ticket.Id.ToString(), $"{ticket.TicketNumber} ({priority})");
        await db.SaveChangesAsync(ct);

        return await GetAsync(ticket.Id, ct);
    }

    private async Task SaveWithTicketNumberAsync(Ticket ticket, int year, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            ticket.TicketNumber = await NextTicketNumberAsync(year, ct);
            try
            {
                await db.SaveChangesAsync(ct);
                return;
            }
            catch (DbUpdateException) when (attempt < 2)
            {
                // Two tickets were created at the same instant and picked the same number: try the next one.
            }
        }
    }

    private async Task<string> NextTicketNumberAsync(int year, CancellationToken ct)
    {
        var prefix = $"CC-{year}-";
        var last = await db.Tickets
            .Where(t => t.TicketNumber.StartsWith(prefix))
            .OrderByDescending(t => t.TicketNumber)
            .Select(t => t.TicketNumber)
            .FirstOrDefaultAsync(ct);

        var next = last is not null && int.TryParse(last[prefix.Length..], out var n) ? n + 1 : 1;
        return $"{prefix}{next:D5}";
    }

    // ------------------------------------------------------------------ read

    public async Task<PagedResult<TicketListItemDto>> ListAsync(TicketQuery q, CancellationToken ct = default)
    {
        var uid = user.RequireId();
        var query = db.Tickets.AsNoTracking().ApplyScope(user);

        if (q.Status is not null) query = query.Where(t => t.Status == q.Status);
        if (q.Priority is not null) query = query.Where(t => t.Priority == q.Priority);
        if (q.DepartmentId is not null) query = query.Where(t => t.DepartmentId == q.DepartmentId);
        if (q.CategoryId is not null) query = query.Where(t => t.CategoryId == q.CategoryId);
        if (q.AssignedToId is not null) query = query.Where(t => t.AssignedToId == q.AssignedToId);
        if (q.Breached is not null) query = query.Where(t => t.IsSlaBreached == q.Breached);
        if (q.Mine == true) query = query.Where(t => t.CreatedById == uid || t.AssignedToId == uid);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim();
            query = query.Where(t => t.Title.Contains(s) || t.TicketNumber.Contains(s) || t.Description.Contains(s));
        }

        var page = Math.Max(1, q.Page);
        var pageSize = Math.Clamp(q.PageSize, 1, 100);
        var total = await query.CountAsync(ct);

        var rows = await query
            .OrderByDescending(t => t.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(t => new
            {
                t.Id, t.TicketNumber, t.Title, t.Status, t.Priority,
                Category = t.Category.Name,
                Department = t.Department.Name,
                Building = t.Location.Building, t.Location.Floor, t.Location.Room,
                CreatedBy = t.CreatedBy.FullName,
                AssignedTo = t.AssignedTo != null ? t.AssignedTo.FullName : null,
                t.CreatedAt, t.ResolutionDueAt, t.IsSlaBreached
            })
            .ToListAsync(ct);

        var now = clock.UtcNow;
        var items = rows.Select(r => new TicketListItemDto(
            r.Id, r.TicketNumber, r.Title, r.Status, r.Priority, r.Category, r.Department,
            $"{r.Building}, Floor {r.Floor}, {r.Room}", r.CreatedBy, r.AssignedTo,
            r.CreatedAt, r.ResolutionDueAt, r.IsSlaBreached,
            r.Status is TicketStatus.Resolved or TicketStatus.Closed or TicketStatus.Rejected
                ? null
                : Math.Round((r.ResolutionDueAt - now).TotalMinutes, 0))).ToList();

        return new PagedResult<TicketListItemDto> { Items = items, Page = page, PageSize = pageSize, TotalCount = total };
    }

    public async Task<TicketDetailDto> GetAsync(int id, CancellationToken ct = default)
    {
        var t = await db.Tickets.AsNoTracking().AsSplitQuery()
                    .ApplyScope(user)
                    .Include(x => x.Category)
                    .Include(x => x.Department)
                    .Include(x => x.Location)
                    .Include(x => x.CreatedBy)
                    .Include(x => x.AssignedTo)
                    .Include(x => x.DuplicateOf)
                    .Include(x => x.Comments).ThenInclude(c => c.User)
                    .Include(x => x.History).ThenInclude(h => h.ChangedBy)
                    .Include(x => x.Assignments).ThenInclude(a => a.AssignedTo)
                    .Include(x => x.Assignments).ThenInclude(a => a.AssignedBy)
                    .Include(x => x.Escalations).ThenInclude(e => e.EscalatedTo)
                    .Include(x => x.Attachments)
                    .Include(x => x.Feedback)
                    .FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundException("Ticket not found.");

        var hideInternal = user.Role == Roles.Student;
        var role = user.Role;

        return new TicketDetailDto(
            t.Id, t.TicketNumber, t.Title, t.Description, t.Status, t.Priority,
            t.Category.Name, t.Department.Name, t.Location.DisplayName, t.CreatedBy.FullName,
            t.AssignedTo?.FullName, t.AssignedToId,
            t.CreatedAt, t.FirstRespondedAt, t.ResponseDueAt, t.ResolutionDueAt, t.ResolvedAt, t.ClosedAt,
            t.IsSlaBreached, t.ReopenCount, t.EscalationLevel,
            Math.Round(t.SlaPercentConsumed(clock.UtcNow), 1),
            t.DuplicateOf?.TicketNumber, t.ResolutionNote,
            TicketWorkflow.NextStatuses(t.Status).Where(s => TicketWorkflow.CanRoleTransition(role, t.Status, s)).ToList(),
            t.Comments.Where(c => !(hideInternal && c.IsInternal)).OrderBy(c => c.CreatedAt)
                .Select(c => new CommentDto(c.Id, c.User.FullName, c.Message, c.IsInternal, c.CreatedAt)).ToList(),
            t.History.OrderBy(h => h.ChangedAt)
                .Select(h => new HistoryDto(h.OldStatus, h.NewStatus, h.ChangedBy?.FullName, h.Note, h.ChangedAt)).ToList(),
            t.Assignments.OrderBy(a => a.AssignedAt)
                .Select(a => new AssignmentDto(a.AssignedTo.FullName, a.AssignedBy?.FullName, a.IsAutomatic, a.Reason, a.AssignedAt, a.UnassignedAt)).ToList(),
            t.Escalations.OrderBy(e => e.EscalatedAt)
                .Select(e => new EscalationDto(e.EscalatedTo.FullName, e.Level, e.Reason, e.EscalatedAt)).ToList(),
            t.Attachments.Select(a => new AttachmentDto(a.Id, a.FileName, a.ContentType, a.SizeBytes, a.UploadedAt)).ToList(),
            t.Feedback is null ? null : new FeedbackDto(t.Feedback.Rating, t.Feedback.Comment, t.Feedback.CreatedAt));
    }

    // ------------------------------------------------------------------ update

    public async Task<TicketDetailDto> UpdateAsync(int id, UpdateTicketRequest req, CancellationToken ct = default)
    {
        var ticket = await LoadForUpdateAsync(id, ct);
        var uid = user.RequireId();
        var isManager = user.Role is Roles.DepartmentHead or Roles.Admin or Roles.SuperAdmin;
        var isOwnerEditing = user.Role == Roles.Student && ticket.CreatedById == uid && ticket.Status == TicketStatus.Submitted;

        if (!isManager && !isOwnerEditing)
            throw new ForbiddenException("Only the reporter can edit a ticket, and only before it is assigned.");

        if (req.Title is not null)
        {
            if (string.IsNullOrWhiteSpace(req.Title) || req.Title.Length > 200) throw new BusinessRuleException("Invalid title.");
            ticket.Title = req.Title.Trim();
        }
        if (req.Description is not null)
        {
            if (string.IsNullOrWhiteSpace(req.Description)) throw new BusinessRuleException("Invalid description.");
            ticket.Description = req.Description.Trim();
        }
        if (req.Priority is not null && req.Priority != ticket.Priority)
        {
            if (!isManager) throw new ForbiddenException("Only managers can change the priority.");
            var (responseDue, resolutionDue) = await sla.CalculateDueDatesAsync(req.Priority.Value, ticket.SlaStartedAt, ct);
            audit.Log("PriorityChanged", nameof(Ticket), ticket.Id.ToString(), $"{ticket.Priority} -> {req.Priority}");
            ticket.Priority = req.Priority.Value;
            ticket.ResponseDueAt = responseDue;
            ticket.ResolutionDueAt = resolutionDue;
        }

        audit.Log("TicketUpdated", nameof(Ticket), ticket.Id.ToString());
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    // ------------------------------------------------------------------ workflow

    public async Task<TicketDetailDto> TransitionAsync(int id, TransitionRequest req, CancellationToken ct = default)
    {
        var uid = user.RequireId();
        var ticket = await LoadForUpdateAsync(id, ct);
        var from = ticket.Status;
        var to = req.NewStatus;

        if (!TicketWorkflow.IsAllowed(from, to))
            throw new BusinessRuleException($"A ticket cannot move from {from} to {to}.");
        if (!TicketWorkflow.CanRoleTransition(user.Role, from, to))
            throw new ForbiddenException($"Your role cannot move a ticket from {from} to {to}.");
        if (user.Role == Roles.Staff && ticket.AssignedToId != uid)
            throw new ForbiddenException("Only the assigned staff member can update this ticket.");
        if (to is TicketStatus.Rejected or TicketStatus.Reopened or TicketStatus.OnHold && string.IsNullOrWhiteSpace(req.Note))
            throw new BusinessRuleException($"A note is required when moving a ticket to {to}.");
        if (to == TicketStatus.InProgress && ticket.AssignedToId is null)
            throw new BusinessRuleException("Assign the ticket before starting work.");

        var now = clock.UtcNow;

        if (from == TicketStatus.OnHold && ticket.HoldStartedAt is DateTime heldSince)
        {
            // Pause the SLA clock: push the deadlines out by the time spent waiting.
            var held = now - heldSince;
            ticket.ResolutionDueAt += held;
            ticket.ResponseDueAt += held;
            ticket.HoldStartedAt = null;
        }

        switch (to)
        {
            case TicketStatus.InProgress:
                ticket.FirstRespondedAt ??= now;
                break;
            case TicketStatus.OnHold:
                ticket.HoldStartedAt = now;
                break;
            case TicketStatus.Resolved:
                ticket.ResolvedAt = now;
                ticket.FirstRespondedAt ??= now;
                ticket.ResolutionNote = req.Note;
                break;
            case TicketStatus.Closed:
                ticket.ClosedAt = now;
                break;
            case TicketStatus.Reopened:
                ticket.ReopenCount++;
                ticket.ResolvedAt = null;
                ticket.ClosedAt = null;
                ticket.SlaStartedAt = now;
                ticket.ReminderSent = false;
                ticket.IsSlaBreached = false;
                ticket.IsResponseBreached = false;
                ticket.EscalationLevel = 0;
                var (responseDue, resolutionDue) = await sla.CalculateDueDatesAsync(ticket.Priority, now, ct);
                ticket.ResponseDueAt = responseDue;
                ticket.ResolutionDueAt = resolutionDue;
                break;
        }

        ticket.Status = to;
        AddHistory(ticket, from, to, uid, req.Note);
        audit.Log("StatusChanged", nameof(Ticket), ticket.Id.ToString(), $"{from} -> {to}");

        await EnqueueStatusNotificationsAsync(ticket, from, to, req.Note, ct);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    private async Task EnqueueStatusNotificationsAsync(Ticket t, TicketStatus from, TicketStatus to, string? note, CancellationToken ct)
    {
        var actor = user.Id;
        switch (to)
        {
            case TicketStatus.Resolved:
                notifier.Enqueue(t.CreatedById, "Your complaint was resolved",
                    $"{t.TicketNumber} \"{t.Title}\" is marked resolved. Please confirm it, or reopen it within 3 days if the problem is still there.",
                    NotificationType.Resolution, t);
                break;
            case TicketStatus.Rejected:
                notifier.Enqueue(t.CreatedById, "Your complaint was rejected", $"{t.TicketNumber}: {note}", NotificationType.StatusChange, t);
                break;
            case TicketStatus.Reopened:
                if (t.AssignedToId is int assignee && assignee != actor)
                    notifier.Enqueue(assignee, "Ticket reopened", $"{t.TicketNumber} was reopened: {note}", NotificationType.StatusChange, t);
                var heads = await db.InRole(Roles.DepartmentHead).Where(u => u.DepartmentId == t.DepartmentId).ToListAsync(ct);
                foreach (var head in heads)
                    notifier.Enqueue(head.Id, "Ticket reopened", $"{t.TicketNumber} was reopened: {note}", NotificationType.StatusChange, t);
                break;
            case TicketStatus.Closed:
                break;
            default:
                if (t.CreatedById != actor)
                    notifier.Enqueue(t.CreatedById, "Ticket update", $"{t.TicketNumber} moved from {from} to {to}.", NotificationType.StatusChange, t);
                break;
        }
    }

    // ------------------------------------------------------------------ assignment

    public async Task<TicketDetailDto> AssignAsync(int id, AssignRequest req, CancellationToken ct = default)
    {
        var uid = user.RequireId();
        if (user.Role is not (Roles.DepartmentHead or Roles.Admin or Roles.SuperAdmin))
            throw new ForbiddenException("Only department heads and admins can assign tickets.");

        var ticket = await LoadForUpdateAsync(id, ct);
        var staff = await db.InRole(Roles.Staff).FirstOrDefaultAsync(u => u.Id == req.StaffId && u.IsActive, ct)
                    ?? throw new NotFoundException("Staff member not found.");
        if (staff.DepartmentId != ticket.DepartmentId)
            throw new BusinessRuleException("The staff member does not belong to this ticket's department.");

        assignment.Apply(ticket, staff, uid, false, req.Reason ?? "Manually assigned", clock.UtcNow);
        notifier.Enqueue(staff.Id, "Ticket assigned to you", $"{ticket.TicketNumber}: {ticket.Title}", NotificationType.Assignment, ticket);
        audit.Log("TicketAssigned", nameof(Ticket), ticket.Id.ToString(), $"to user {staff.Id}");

        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>
    /// A staff member takes an unassigned ticket from their department queue. Two people clicking
    /// "claim" at the same moment is handled by the ticket's concurrency token: the second save
    /// fails with a concurrency exception, which the API maps to HTTP 409.
    /// </summary>
    public async Task<TicketDetailDto> ClaimAsync(int id, CancellationToken ct = default)
    {
        var uid = user.RequireId();
        if (user.Role != Roles.Staff) throw new ForbiddenException("Only staff can claim tickets.");

        var ticket = await LoadForUpdateAsync(id, ct);
        if (ticket.DepartmentId != user.DepartmentId)
            throw new ForbiddenException("This ticket belongs to another department.");
        if (ticket.AssignedToId is not null || ticket.Status != TicketStatus.Submitted)
            throw new ConflictException("This ticket has already been taken.");

        var me = await db.Users.FirstAsync(u => u.Id == uid, ct);
        assignment.Apply(ticket, me, uid, false, "Claimed by staff", clock.UtcNow);
        notifier.Enqueue(ticket.CreatedById, "Your complaint was picked up",
            $"{me.FullName} is now handling {ticket.TicketNumber}.", NotificationType.Assignment, ticket);
        audit.Log("TicketClaimed", nameof(Ticket), ticket.Id.ToString());

        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    // ------------------------------------------------------------------ comments, feedback, files

    public async Task<CommentDto> AddCommentAsync(int id, CommentRequest req, CancellationToken ct = default)
    {
        var uid = user.RequireId();
        if (string.IsNullOrWhiteSpace(req.Message)) throw new BusinessRuleException("Comment cannot be empty.");
        if (req.IsInternal && user.Role == Roles.Student) throw new ForbiddenException("Students cannot add internal notes.");

        var ticket = await LoadForUpdateAsync(id, ct);
        var now = clock.UtcNow;

        var comment = new TicketComment { UserId = uid, Message = req.Message.Trim(), IsInternal = req.IsInternal, CreatedAt = now };
        ticket.Comments.Add(comment);

        var isReporter = ticket.CreatedById == uid;
        if (!isReporter && ticket.FirstRespondedAt is null && user.Role is Roles.Staff or Roles.DepartmentHead)
            ticket.FirstRespondedAt = now;

        if (!req.IsInternal)
        {
            var target = isReporter ? ticket.AssignedToId : ticket.CreatedById;
            if (target is int targetId)
                notifier.Enqueue(targetId, "New comment", $"{ticket.TicketNumber}: {Shorten(req.Message)}", NotificationType.Comment, ticket);
        }

        await db.SaveChangesAsync(ct);
        var author = await db.Users.AsNoTracking().FirstAsync(u => u.Id == uid, ct);
        return new CommentDto(comment.Id, author.FullName, comment.Message, comment.IsInternal, comment.CreatedAt);
    }

    public async Task<FeedbackDto> SubmitFeedbackAsync(int id, FeedbackRequest req, CancellationToken ct = default)
    {
        var uid = user.RequireId();
        if (req.Rating is < 1 or > 5) throw new BusinessRuleException("Rating must be between 1 and 5.");

        var ticket = await db.Tickets.Include(t => t.Feedback).ApplyScope(user).FirstOrDefaultAsync(t => t.Id == id, ct)
                     ?? throw new NotFoundException("Ticket not found.");
        if (ticket.CreatedById != uid) throw new ForbiddenException("Only the reporter can rate a ticket.");
        if (ticket.Status is not (TicketStatus.Resolved or TicketStatus.Closed))
            throw new BusinessRuleException("You can rate a ticket once it is resolved.");
        if (ticket.Feedback is not null) throw new ConflictException("Feedback was already submitted for this ticket.");

        var feedback = new Feedback { TicketId = ticket.Id, UserId = uid, Rating = req.Rating, Comment = req.Comment?.Trim(), CreatedAt = clock.UtcNow };
        db.Feedbacks.Add(feedback);
        await db.SaveChangesAsync(ct);
        return new FeedbackDto(feedback.Rating, feedback.Comment, feedback.CreatedAt);
    }

    public async Task<AttachmentDto> AddAttachmentAsync(int id, Stream content, string fileName, string contentType, long size, CancellationToken ct = default)
    {
        var uid = user.RequireId();
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (!AllowedExtensions.Contains(extension)) throw new BusinessRuleException("Only JPG, PNG and PDF files are allowed.");
        if (size <= 0 || size > MaxAttachmentBytes) throw new BusinessRuleException("File must be between 1 byte and 5 MB.");

        var ticket = await LoadForUpdateAsync(id, ct);
        if (ticket.Attachments.Count >= 5) throw new BusinessRuleException("A ticket can have at most 5 attachments.");

        var path = await storage.SaveAsync(content, extension, ct);
        var attachment = new TicketAttachment
        {
            FileName = Path.GetFileName(fileName),
            FilePath = path,
            ContentType = contentType,
            SizeBytes = size,
            UploadedById = uid,
            UploadedAt = clock.UtcNow
        };
        ticket.Attachments.Add(attachment);
        await db.SaveChangesAsync(ct);
        return new AttachmentDto(attachment.Id, attachment.FileName, attachment.ContentType, attachment.SizeBytes, attachment.UploadedAt);
    }

    public async Task<(Stream Content, string ContentType, string FileName)> GetAttachmentAsync(int ticketId, int attachmentId, CancellationToken ct = default)
    {
        var attachment = await db.Tickets.AsNoTracking().ApplyScope(user)
                             .Where(t => t.Id == ticketId)
                             .SelectMany(t => t.Attachments)
                             .FirstOrDefaultAsync(a => a.Id == attachmentId, ct)
                         ?? throw new NotFoundException("Attachment not found.");

        var stream = await storage.OpenAsync(attachment.FilePath, ct) ?? throw new NotFoundException("File is missing from storage.");
        return (stream, attachment.ContentType, attachment.FileName);
    }

    public async Task<IReadOnlyList<DuplicateCandidateDto>> CheckDuplicatesAsync(DuplicateCheckRequest req, CancellationToken ct = default)
    {
        var location = await db.Locations.AsNoTracking().FirstOrDefaultAsync(l => l.Id == req.LocationId, ct)
                       ?? throw new NotFoundException("Location not found.");

        var categoryId = req.CategoryId ?? (await classifier.ClassifyAsync(req.Title, req.Description, ct))?.Id;
        if (categoryId is null) return [];

        return await duplicates.FindCandidatesAsync(categoryId.Value, location, req.Title, req.Description, ct);
    }

    // ------------------------------------------------------------------ helpers

    private async Task<Ticket> LoadForUpdateAsync(int id, CancellationToken ct) =>
        await db.Tickets
            .Include(t => t.Assignments)
            .Include(t => t.Attachments)
            .ApplyScope(user)
            .FirstOrDefaultAsync(t => t.Id == id, ct)
        ?? throw new NotFoundException("Ticket not found.");

    private void AddHistory(Ticket ticket, TicketStatus? from, TicketStatus to, int? by, string? note) =>
        ticket.History.Add(new TicketHistory { OldStatus = from, NewStatus = to, ChangedById = by, Note = note, ChangedAt = clock.UtcNow });

    private static string Shorten(string text) => text.Length <= 120 ? text : text[..117] + "...";
}
