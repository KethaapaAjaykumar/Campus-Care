using CampusCare.Domain.Enums;

namespace CampusCare.Domain.Entities;

public class SlaConfiguration
{
    public int Id { get; set; }
    public Priority Priority { get; set; }
    public int ResponseMinutes { get; set; }
    public int ResolutionMinutes { get; set; }

    /// <summary>A reminder is sent when this percentage of the resolution window is used.</summary>
    public int ReminderThresholdPercent { get; set; } = 75;

    /// <summary>When true, only working hours (and non-holidays) count towards the deadlines.</summary>
    public bool UseBusinessHours { get; set; }
}

public class Notification
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public int? TicketId { get; set; }
    public Ticket? Ticket { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public NotificationType Type { get; set; }
    public bool IsRead { get; set; }
    public bool SendEmail { get; set; }
    public bool EmailSent { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class WorkOrder
{
    public int Id { get; set; }
    public string WorkOrderNumber { get; set; } = string.Empty;
    public int TicketId { get; set; }
    public Ticket Ticket { get; set; } = null!;
    public int? AssignedToId { get; set; }
    public AppUser? AssignedTo { get; set; }
    public string Description { get; set; } = string.Empty;
    public WorkOrderStatus Status { get; set; } = WorkOrderStatus.Planned;
    public DateTime? ScheduledFor { get; set; }
    public DateTime? CompletedAt { get; set; }
    public decimal MaterialsCost { get; set; }
    public double LabourHours { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class NetworkMeasurement
{
    public int Id { get; set; }
    public int LocationId { get; set; }
    public Location Location { get; set; } = null!;
    public double DownloadMbps { get; set; }
    public double UploadMbps { get; set; }
    public double LatencyMs { get; set; }
    public double PacketLossPercent { get; set; }
    public int? SignalStrengthDbm { get; set; }
    public MeasurementSource Source { get; set; }
    public int? TicketId { get; set; }
    public int? MeasuredById { get; set; }
    public DateTime MeasuredAt { get; set; }
}

public class AuditLog
{
    public long Id { get; set; }
    public int? UserId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string EntityName { get; set; } = string.Empty;
    public string? EntityId { get; set; }
    public string? Details { get; set; }
    public DateTime CreatedAt { get; set; }
}
