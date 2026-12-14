using CampusCare.Domain.Entities;
using CampusCare.Domain.Enums;
using CampusCare.Domain.Exceptions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CampusCare.Application.Common;

public interface IClock
{
    DateTime UtcNow { get; }
}

public class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}

public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    int? Id { get; }
    string? Role { get; }
    int? DepartmentId { get; }
}

public static class CurrentUserExtensions
{
    public static int RequireId(this ICurrentUser user) =>
        user.Id ?? throw new ForbiddenException("Authentication required.");

    public static bool IsAdmin(this ICurrentUser user) => user.Role is Roles.Admin or Roles.SuperAdmin;
}

/// <summary>What the application layer needs from the database. Implemented by AppDbContext.</summary>
public interface IAppDbContext
{
    DbSet<AppUser> Users { get; }
    DbSet<IdentityRole<int>> Roles { get; }
    DbSet<IdentityUserRole<int>> UserRoles { get; }
    DbSet<Department> Departments { get; }
    DbSet<Category> Categories { get; }
    DbSet<Location> Locations { get; }
    DbSet<Ticket> Tickets { get; }
    DbSet<TicketAssignment> TicketAssignments { get; }
    DbSet<TicketComment> TicketComments { get; }
    DbSet<TicketAttachment> TicketAttachments { get; }
    DbSet<TicketHistory> TicketHistory { get; }
    DbSet<Escalation> Escalations { get; }
    DbSet<Feedback> Feedbacks { get; }
    DbSet<SlaConfiguration> SlaConfigurations { get; }
    DbSet<Notification> Notifications { get; }
    DbSet<WorkOrder> WorkOrders { get; }
    DbSet<NetworkMeasurement> NetworkMeasurements { get; }
    DbSet<AuditLog> AuditLogs { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

public static class QueryExtensions
{
    /// <summary>Users that belong to the given role.</summary>
    public static IQueryable<AppUser> InRole(this IAppDbContext db, string role) =>
        from u in db.Users
        join ur in db.UserRoles on u.Id equals ur.UserId
        join r in db.Roles on ur.RoleId equals r.Id
        where r.Name == role
        select u;

    /// <summary>
    /// Resource-level authorization: restricts a ticket query to what the current user may see.
    /// Enforced in the backend so hiding buttons in the UI is never the only protection.
    /// </summary>
    public static IQueryable<Ticket> ApplyScope(this IQueryable<Ticket> query, ICurrentUser user)
    {
        var uid = user.Id ?? -1;
        int? dept = user.DepartmentId;

        return user.Role switch
        {
            Roles.Student => query.Where(t => t.CreatedById == uid),
            Roles.Staff => query.Where(t => t.AssignedToId == uid || t.DepartmentId == dept),
            Roles.DepartmentHead => query.Where(t => t.DepartmentId == dept),
            Roles.Admin or Roles.SuperAdmin => query,
            _ => query.Where(_ => false)
        };
    }
}

public class PagedResult<T>
{
    public IReadOnlyList<T> Items { get; init; } = [];
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

public class JwtOptions
{
    public string Issuer { get; set; } = "CampusCare";
    public string Audience { get; set; } = "CampusCare.Clients";
    public string Key { get; set; } = string.Empty;
    public int ExpiryMinutes { get; set; } = 480;
}

public class SlaOptions
{
    public int WorkStartHour { get; set; } = 9;
    public int WorkEndHour { get; set; } = 17;

    /// <summary>Campus time zone offset from UTC in minutes (India = 330).</summary>
    public int UtcOffsetMinutes { get; set; } = 330;

    /// <summary>Holidays as yyyy-MM-dd strings. Sundays are always non-working days.</summary>
    public List<string> Holidays { get; set; } = new();

    public int AutoCloseAfterHours { get; set; } = 72;
}
