using CampusCare.Application.Common;
using CampusCare.Application.Dtos;
using CampusCare.Domain.Entities;
using CampusCare.Domain.Enums;

namespace CampusCare.Application.Interfaces;

public interface ITicketService
{
    Task<TicketDetailDto> CreateAsync(CreateTicketRequest request, CancellationToken ct = default);
    Task<PagedResult<TicketListItemDto>> ListAsync(TicketQuery query, CancellationToken ct = default);
    Task<TicketDetailDto> GetAsync(int id, CancellationToken ct = default);
    Task<TicketDetailDto> UpdateAsync(int id, UpdateTicketRequest request, CancellationToken ct = default);
    Task<TicketDetailDto> TransitionAsync(int id, TransitionRequest request, CancellationToken ct = default);
    Task<TicketDetailDto> AssignAsync(int id, AssignRequest request, CancellationToken ct = default);
    Task<TicketDetailDto> ClaimAsync(int id, CancellationToken ct = default);
    Task<CommentDto> AddCommentAsync(int id, CommentRequest request, CancellationToken ct = default);
    Task<FeedbackDto> SubmitFeedbackAsync(int id, FeedbackRequest request, CancellationToken ct = default);
    Task<AttachmentDto> AddAttachmentAsync(int id, Stream content, string fileName, string contentType, long size, CancellationToken ct = default);
    Task<(Stream Content, string ContentType, string FileName)> GetAttachmentAsync(int ticketId, int attachmentId, CancellationToken ct = default);
    Task<IReadOnlyList<DuplicateCandidateDto>> CheckDuplicatesAsync(DuplicateCheckRequest request, CancellationToken ct = default);
}

public interface IAssignmentService
{
    /// <summary>Picks the available staff member in the department with the lowest priority-weighted workload.</summary>
    Task<AppUser?> PickStaffAsync(int departmentId, CancellationToken ct = default);

    /// <summary>Creates the assignment record, closes any previous one and moves the ticket to Assigned.</summary>
    void Apply(Ticket ticket, AppUser staff, int? assignedById, bool automatic, string? reason, DateTime now);
}

public interface ISlaService
{
    Task<(DateTime ResponseDueAt, DateTime ResolutionDueAt)> CalculateDueDatesAsync(Priority priority, DateTime startUtc, CancellationToken ct = default);
    Task<IReadOnlyList<SlaConfigDto>> GetConfigurationsAsync(CancellationToken ct = default);
    Task<SlaConfigDto> UpdateConfigurationAsync(Priority priority, UpdateSlaRequest request, CancellationToken ct = default);
}

public interface IEscalationService
{
    /// <summary>One pass of the SLA monitor: reminders, breach marking, escalation, auto-close.</summary>
    Task<EscalationRunResult> RunAsync(CancellationToken ct = default);
}

public interface INotificationService
{
    /// <summary>Adds a notification to the current unit of work. The caller saves.</summary>
    void Enqueue(int userId, string title, string message, NotificationType type, Ticket? ticket = null, bool sendEmail = true);
    Task<IReadOnlyList<NotificationDto>> ListAsync(bool unreadOnly, CancellationToken ct = default);
    Task<int> UnreadCountAsync(CancellationToken ct = default);
    Task MarkReadAsync(int id, CancellationToken ct = default);
    Task MarkAllReadAsync(CancellationToken ct = default);
    Task<int> DispatchPendingEmailsAsync(CancellationToken ct = default);
}

public interface IEmailSender
{
    Task SendAsync(string toEmail, string subject, string body, CancellationToken ct = default);
}

public interface IFileStorage
{
    Task<string> SaveAsync(Stream content, string extension, CancellationToken ct = default);
    Task<Stream?> OpenAsync(string relativePath, CancellationToken ct = default);
}

public interface IAuditService
{
    /// <summary>Adds an audit record to the current unit of work. The caller saves.</summary>
    void Log(string action, string entityName, string? entityId, string? details = null);
}

public interface IDuplicateDetectionService
{
    Task<IReadOnlyList<DuplicateCandidateDto>> FindCandidatesAsync(int categoryId, Location location, string title, string? description, CancellationToken ct = default);
}

public interface ICategoryClassifier
{
    Task<Category?> ClassifyAsync(string title, string? description, CancellationToken ct = default);
}

public interface IAnalyticsService
{
    Task<DashboardDto> GetDashboardAsync(DateTime? from, DateTime? to, CancellationToken ct = default);
    Task<IReadOnlyList<TicketListItemDto>> GetSlaBreachesAsync(CancellationToken ct = default);
    Task<byte[]> ExportTicketsCsvAsync(DateTime? from, DateTime? to, CancellationToken ct = default);
}

public interface INetworkService
{
    Task<NetworkZoneDto> RecordAsync(CreateMeasurementRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<NetworkZoneDto>> GetZonesAsync(int days, CancellationToken ct = default);
    Task<IReadOnlyList<NetworkZoneDto>> GetWeakZonesAsync(int days, CancellationToken ct = default);
}

public interface IWorkOrderService
{
    Task<WorkOrderDto> CreateAsync(CreateWorkOrderRequest request, CancellationToken ct = default);
    Task<WorkOrderDto> UpdateAsync(int id, UpdateWorkOrderRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<WorkOrderDto>> ListAsync(int? ticketId, CancellationToken ct = default);
}

public interface IOrganizationService
{
    Task<IReadOnlyList<DepartmentDto>> GetDepartmentsAsync(CancellationToken ct = default);
    Task<DepartmentDto> CreateDepartmentAsync(CreateDepartmentRequest request, CancellationToken ct = default);
    Task<CategoryDto> CreateCategoryAsync(CreateCategoryRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<LocationDto>> GetLocationsAsync(string? building, CancellationToken ct = default);
    Task<LocationDto> CreateLocationAsync(CreateLocationRequest request, CancellationToken ct = default);
    Task<LocationDto> GetLocationByQrAsync(string token, CancellationToken ct = default);
}

public interface IAuthService
{
    Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken ct = default);
    Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct = default);
}

public interface IUserService
{
    Task<IReadOnlyList<UserDto>> ListAsync(string? role, int? departmentId, CancellationToken ct = default);
    Task<UserDto> GetMeAsync(CancellationToken ct = default);
    Task<UserDto> CreateAsync(CreateUserRequest request, CancellationToken ct = default);
    Task<UserDto> SetAvailabilityAsync(bool isAvailable, CancellationToken ct = default);
    Task<UserDto> SetActiveAsync(int userId, bool isActive, CancellationToken ct = default);
}
