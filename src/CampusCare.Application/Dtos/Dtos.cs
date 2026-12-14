using CampusCare.Domain.Enums;

namespace CampusCare.Application.Dtos;

// ---------- Auth & users ----------
public record RegisterRequest(string FullName, string Email, string Password, string? StudentId);
public record LoginRequest(string Email, string Password);
public record UserDto(int Id, string FullName, string Email, string Role, int? DepartmentId, string? DepartmentName, bool IsAvailable, bool IsActive);
public record AuthResponse(string Token, DateTime ExpiresAt, UserDto User);
public record CreateUserRequest(string FullName, string Email, string Password, string Role, int? DepartmentId, string? ExternalId);

// ---------- Tickets ----------
public record CreateTicketRequest(string Title, string Description, int LocationId, int? CategoryId, Priority? Priority);
public record UpdateTicketRequest(string? Title, string? Description, Priority? Priority);
public record TransitionRequest(TicketStatus NewStatus, string? Note);
public record AssignRequest(int StaffId, string? Reason);
public record CommentRequest(string Message, bool IsInternal);
public record FeedbackRequest(int Rating, string? Comment);
public record DuplicateCheckRequest(string Title, string? Description, int LocationId, int? CategoryId);

public record TicketQuery(
    TicketStatus? Status = null,
    Priority? Priority = null,
    int? DepartmentId = null,
    int? CategoryId = null,
    int? AssignedToId = null,
    bool? Breached = null,
    bool? Mine = null,
    string? Search = null,
    int Page = 1,
    int PageSize = 20);

public record TicketListItemDto(
    int Id, string TicketNumber, string Title, TicketStatus Status, Priority Priority,
    string Category, string Department, string Location, string CreatedBy, string? AssignedTo,
    DateTime CreatedAt, DateTime ResolutionDueAt, bool IsSlaBreached, double? MinutesRemaining);

public record CommentDto(int Id, string User, string Message, bool IsInternal, DateTime CreatedAt);
public record HistoryDto(TicketStatus? OldStatus, TicketStatus NewStatus, string? ChangedBy, string? Note, DateTime ChangedAt);
public record AssignmentDto(string AssignedTo, string? AssignedBy, bool IsAutomatic, string? Reason, DateTime AssignedAt, DateTime? UnassignedAt);
public record EscalationDto(string EscalatedTo, int Level, string Reason, DateTime EscalatedAt);
public record AttachmentDto(int Id, string FileName, string ContentType, long SizeBytes, DateTime UploadedAt);
public record FeedbackDto(int Rating, string? Comment, DateTime CreatedAt);

public record TicketDetailDto(
    int Id, string TicketNumber, string Title, string Description, TicketStatus Status, Priority Priority,
    string Category, string Department, string Location, string CreatedBy, string? AssignedTo, int? AssignedToId,
    DateTime CreatedAt, DateTime? FirstRespondedAt, DateTime ResponseDueAt, DateTime ResolutionDueAt,
    DateTime? ResolvedAt, DateTime? ClosedAt, bool IsSlaBreached, int ReopenCount, int EscalationLevel,
    double SlaPercentConsumed, string? DuplicateOf, string? ResolutionNote,
    IReadOnlyList<TicketStatus> AllowedNextStatuses,
    IReadOnlyList<CommentDto> Comments, IReadOnlyList<HistoryDto> History,
    IReadOnlyList<AssignmentDto> Assignments, IReadOnlyList<EscalationDto> Escalations,
    IReadOnlyList<AttachmentDto> Attachments, FeedbackDto? Feedback);

public record DuplicateCandidateDto(int TicketId, string TicketNumber, string Title, TicketStatus Status, double Similarity);

// ---------- Organization ----------
public record DepartmentDto(int Id, string Name, string Code, IReadOnlyList<CategoryDto> Categories);
public record CategoryDto(int Id, string Name, int DepartmentId, Priority DefaultPriority);
public record LocationDto(int Id, string Building, int Floor, string Room, string DisplayName, string QrToken);
public record CreateDepartmentRequest(string Name, string Code, string? Email);
public record CreateCategoryRequest(string Name, int DepartmentId, Priority DefaultPriority, string? Keywords);
public record CreateLocationRequest(string Building, int Floor, string Room, double? Latitude, double? Longitude);

// ---------- SLA ----------
public record SlaConfigDto(Priority Priority, int ResponseMinutes, int ResolutionMinutes, int ReminderThresholdPercent, bool UseBusinessHours);
public record UpdateSlaRequest(int ResponseMinutes, int ResolutionMinutes, int ReminderThresholdPercent, bool UseBusinessHours);

// ---------- Notifications ----------
public record NotificationDto(int Id, string Title, string Message, NotificationType Type, int? TicketId, bool IsRead, DateTime CreatedAt);

// ---------- Work orders ----------
public record CreateWorkOrderRequest(int TicketId, string Description, int? AssignedToId, DateTime? ScheduledFor);
public record UpdateWorkOrderRequest(WorkOrderStatus Status, decimal? MaterialsCost, double? LabourHours);
public record WorkOrderDto(int Id, string WorkOrderNumber, int TicketId, string TicketNumber, string Description,
    WorkOrderStatus Status, string? AssignedTo, DateTime? ScheduledFor, DateTime? CompletedAt, decimal MaterialsCost, double LabourHours);

// ---------- Network ----------
public record CreateMeasurementRequest(int LocationId, double DownloadMbps, double UploadMbps, double LatencyMs,
    double PacketLossPercent, int? SignalStrengthDbm, int? TicketId);

public record NetworkZoneDto(int LocationId, string Location, string Building, int Floor, double? Latitude, double? Longitude,
    int Samples, double AvgDownloadMbps, double AvgLatencyMs, double AvgPacketLoss, int NetworkTickets,
    double QualityScore, string Rating);

// ---------- Analytics ----------
public record CountItem(string Name, int Count);
public record DepartmentPerformanceDto(string Department, int Total, int Open, int Resolved, int Breached,
    double? AvgResolutionHours, double? SlaCompliancePercent, double? AvgRating);
public record TrendPoint(DateTime Date, int Created, int Resolved);

public record DashboardDto(
    int TotalTickets, int OpenTickets, int ResolvedTickets, int BreachedTickets,
    double? SlaCompliancePercent, double? AvgResolutionHours, double? AvgFirstResponseMinutes, double? AvgRating,
    IReadOnlyList<CountItem> ByStatus, IReadOnlyList<CountItem> ByPriority, IReadOnlyList<CountItem> ByCategory,
    IReadOnlyList<CountItem> HotspotBuildings, IReadOnlyList<DepartmentPerformanceDto> Departments,
    IReadOnlyList<TrendPoint> Trend);

public record EscalationRunResult(int Reminders, int ResolutionBreaches, int ResponseBreaches, int Escalations, int AutoClosed);
