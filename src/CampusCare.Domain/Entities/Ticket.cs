using CampusCare.Domain.Enums;

namespace CampusCare.Domain.Entities;

public class Ticket
{
    public int Id { get; set; }

    /// <summary>Human friendly unique number, e.g. CC-2026-00001.</summary>
    public string TicketNumber { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public Priority Priority { get; set; }
    public TicketStatus Status { get; set; } = TicketStatus.Submitted;

    public int CategoryId { get; set; }
    public Category Category { get; set; } = null!;
    public int DepartmentId { get; set; }
    public Department Department { get; set; } = null!;
    public int LocationId { get; set; }
    public Location Location { get; set; } = null!;

    public int CreatedById { get; set; }
    public AppUser CreatedBy { get; set; } = null!;
    public int? AssignedToId { get; set; }
    public AppUser? AssignedTo { get; set; }

    public int? DuplicateOfTicketId { get; set; }
    public Ticket? DuplicateOf { get; set; }

    // ---- timestamps (all UTC) ----
    public DateTime CreatedAt { get; set; }
    public DateTime? FirstRespondedAt { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public DateTime? ClosedAt { get; set; }

    // ---- SLA ----
    public DateTime SlaStartedAt { get; set; }
    public DateTime ResponseDueAt { get; set; }
    public DateTime ResolutionDueAt { get; set; }
    public DateTime? HoldStartedAt { get; set; }
    public bool ReminderSent { get; set; }
    public bool IsSlaBreached { get; set; }
    public bool IsResponseBreached { get; set; }
    public int EscalationLevel { get; set; }
    public int ReopenCount { get; set; }
    public string? ResolutionNote { get; set; }

    /// <summary>Optimistic concurrency token - regenerated on every update by the DbContext.</summary>
    public Guid ConcurrencyStamp { get; set; } = Guid.NewGuid();

    public List<TicketAssignment> Assignments { get; set; } = new();
    public List<TicketComment> Comments { get; set; } = new();
    public List<TicketAttachment> Attachments { get; set; } = new();
    public List<TicketHistory> History { get; set; } = new();
    public List<Escalation> Escalations { get; set; } = new();
    public List<WorkOrder> WorkOrders { get; set; } = new();
    public Feedback? Feedback { get; set; }

    /// <summary>How much of the resolution window has been used (0-100+). Paused while OnHold.</summary>
    public double SlaPercentConsumed(DateTime now)
    {
        var total = (ResolutionDueAt - SlaStartedAt).TotalMinutes;
        if (total <= 0) return 100;
        var effectiveNow = Status == TicketStatus.OnHold && HoldStartedAt.HasValue ? HoldStartedAt.Value : now;
        return Math.Max(0, (effectiveNow - SlaStartedAt).TotalMinutes / total * 100);
    }

    public bool IsOpen => Status is not (TicketStatus.Resolved or TicketStatus.Closed or TicketStatus.Rejected);
}

public class TicketAssignment
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public Ticket Ticket { get; set; } = null!;
    public int AssignedToId { get; set; }
    public AppUser AssignedTo { get; set; } = null!;
    public int? AssignedById { get; set; }
    public AppUser? AssignedBy { get; set; }
    public DateTime AssignedAt { get; set; }
    public DateTime? UnassignedAt { get; set; }
    public bool IsAutomatic { get; set; }
    public string? Reason { get; set; }
}

public class TicketComment
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public Ticket Ticket { get; set; } = null!;
    public int UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public string Message { get; set; } = string.Empty;

    /// <summary>Internal notes are hidden from students.</summary>
    public bool IsInternal { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class TicketAttachment
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public Ticket Ticket { get; set; } = null!;
    public string FileName { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public int UploadedById { get; set; }
    public AppUser UploadedBy { get; set; } = null!;
    public DateTime UploadedAt { get; set; }
}

public class TicketHistory
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public Ticket Ticket { get; set; } = null!;
    public TicketStatus? OldStatus { get; set; }
    public TicketStatus NewStatus { get; set; }

    /// <summary>Null means the change was made by the system (escalation job, auto-close ...).</summary>
    public int? ChangedById { get; set; }
    public AppUser? ChangedBy { get; set; }
    public string? Note { get; set; }
    public DateTime ChangedAt { get; set; }
}

public class Escalation
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public Ticket Ticket { get; set; } = null!;
    public int EscalatedToId { get; set; }
    public AppUser EscalatedTo { get; set; } = null!;
    public int Level { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime EscalatedAt { get; set; }
}

public class Feedback
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public Ticket Ticket { get; set; } = null!;
    public int UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public int Rating { get; set; }
    public string? Comment { get; set; }
    public DateTime CreatedAt { get; set; }
}
