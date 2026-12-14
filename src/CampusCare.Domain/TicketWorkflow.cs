using CampusCare.Domain.Enums;

namespace CampusCare.Domain;

/// <summary>
/// The ticket state machine. Arbitrary status changes are not allowed:
/// every move must be a known transition AND be permitted for the actor's role.
/// </summary>
public static class TicketWorkflow
{
    private static readonly Dictionary<TicketStatus, TicketStatus[]> Allowed = new()
    {
        [TicketStatus.Submitted] = [TicketStatus.Assigned, TicketStatus.Escalated, TicketStatus.Rejected],
        [TicketStatus.Assigned] = [TicketStatus.InProgress, TicketStatus.OnHold, TicketStatus.Escalated, TicketStatus.Rejected],
        [TicketStatus.InProgress] = [TicketStatus.OnHold, TicketStatus.Resolved, TicketStatus.Escalated, TicketStatus.Assigned],
        [TicketStatus.OnHold] = [TicketStatus.InProgress, TicketStatus.Assigned],
        [TicketStatus.Escalated] = [TicketStatus.InProgress, TicketStatus.Resolved, TicketStatus.Assigned],
        [TicketStatus.Resolved] = [TicketStatus.Closed, TicketStatus.Reopened],
        [TicketStatus.Reopened] = [TicketStatus.Assigned, TicketStatus.InProgress, TicketStatus.Escalated],
        [TicketStatus.Closed] = [],
        [TicketStatus.Rejected] = []
    };

    public static bool IsAllowed(TicketStatus from, TicketStatus to) =>
        Allowed.TryGetValue(from, out var targets) && targets.Contains(to);

    public static IReadOnlyList<TicketStatus> NextStatuses(TicketStatus from) =>
        Allowed.TryGetValue(from, out var t) ? t : [];

    /// <summary>Role-level permission on top of <see cref="IsAllowed"/>.</summary>
    public static bool CanRoleTransition(string? role, TicketStatus from, TicketStatus to)
    {
        if (!IsAllowed(from, to)) return false;

        return role switch
        {
            Roles.Admin or Roles.SuperAdmin or Roles.DepartmentHead => true,

            // Reporter can only confirm the fix or reopen it.
            Roles.Student => from == TicketStatus.Resolved && to is TicketStatus.Closed or TicketStatus.Reopened,

            // Staff work the ticket but cannot reject, close, or reopen.
            Roles.Staff => to is TicketStatus.InProgress or TicketStatus.OnHold or TicketStatus.Resolved or TicketStatus.Escalated,

            _ => false
        };
    }
}
