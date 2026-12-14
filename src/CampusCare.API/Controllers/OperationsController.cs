using CampusCare.Application.Dtos;
using CampusCare.Application.Interfaces;
using CampusCare.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusCare.API.Controllers;

[ApiController]
[Authorize]
[Route("api")]
public class OperationsController(
    INotificationService notifications,
    ISlaService sla,
    IEscalationService escalation,
    IAnalyticsService analytics,
    INetworkService network,
    IWorkOrderService workOrders) : ControllerBase
{
    // ----- notifications -----
    [HttpGet("notifications")]
    public async Task<ActionResult<IReadOnlyList<NotificationDto>>> Notifications([FromQuery] bool unreadOnly, CancellationToken ct)
        => Ok(await notifications.ListAsync(unreadOnly, ct));

    [HttpGet("notifications/unread-count")]
    public async Task<ActionResult<object>> UnreadCount(CancellationToken ct)
        => Ok(new { count = await notifications.UnreadCountAsync(ct) });

    [HttpPost("notifications/{id:int}/read")]
    public async Task<IActionResult> MarkRead(int id, CancellationToken ct)
    {
        await notifications.MarkReadAsync(id, ct);
        return NoContent();
    }

    [HttpPost("notifications/read-all")]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct)
    {
        await notifications.MarkAllReadAsync(ct);
        return NoContent();
    }

    // ----- SLA -----
    [HttpGet("sla")]
    public async Task<ActionResult<IReadOnlyList<SlaConfigDto>>> SlaConfigs(CancellationToken ct)
        => Ok(await sla.GetConfigurationsAsync(ct));

    [HttpPut("sla/{priority}"), Authorize(Roles = "Admin,SuperAdmin")]
    public async Task<ActionResult<SlaConfigDto>> UpdateSla(Priority priority, UpdateSlaRequest request, CancellationToken ct)
        => Ok(await sla.UpdateConfigurationAsync(priority, request, ct));

    [HttpGet("sla/breaches"), Authorize(Roles = "DepartmentHead,Admin,SuperAdmin")]
    public async Task<ActionResult<IReadOnlyList<TicketListItemDto>>> Breaches(CancellationToken ct)
        => Ok(await analytics.GetSlaBreachesAsync(ct));

    /// <summary>Runs one escalation pass immediately (the background job does this every minute).</summary>
    [HttpPost("sla/run"), Authorize(Roles = "Admin,SuperAdmin")]
    public async Task<ActionResult<EscalationRunResult>> RunNow(CancellationToken ct)
        => Ok(await escalation.RunAsync(ct));

    // ----- analytics -----
    [HttpGet("analytics/dashboard"), Authorize(Roles = "DepartmentHead,Admin,SuperAdmin")]
    public async Task<ActionResult<DashboardDto>> Dashboard([FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken ct)
        => Ok(await analytics.GetDashboardAsync(from, to, ct));

    [HttpGet("analytics/export/tickets.csv"), Authorize(Roles = "DepartmentHead,Admin,SuperAdmin")]
    public async Task<IActionResult> ExportCsv([FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken ct)
        => File(await analytics.ExportTicketsCsvAsync(from, to, ct), "text/csv", $"campuscare-tickets-{DateTime.UtcNow:yyyyMMdd}.csv");

    // ----- network quality (M8) -----
    [HttpPost("network/measurements")]
    public async Task<ActionResult<NetworkZoneDto>> RecordMeasurement(CreateMeasurementRequest request, CancellationToken ct)
        => Ok(await network.RecordAsync(request, ct));

    [HttpGet("network/zones"), Authorize(Roles = "Staff,DepartmentHead,Admin,SuperAdmin")]
    public async Task<ActionResult<IReadOnlyList<NetworkZoneDto>>> Zones([FromQuery] int days = 30, CancellationToken ct = default)
        => Ok(await network.GetZonesAsync(days, ct));

    [HttpGet("network/weak-zones"), Authorize(Roles = "Staff,DepartmentHead,Admin,SuperAdmin")]
    public async Task<ActionResult<IReadOnlyList<NetworkZoneDto>>> WeakZones([FromQuery] int days = 30, CancellationToken ct = default)
        => Ok(await network.GetWeakZonesAsync(days, ct));

    // ----- work orders -----
    [HttpGet("work-orders"), Authorize(Roles = "Staff,DepartmentHead,Admin,SuperAdmin")]
    public async Task<ActionResult<IReadOnlyList<WorkOrderDto>>> WorkOrders([FromQuery] int? ticketId, CancellationToken ct)
        => Ok(await workOrders.ListAsync(ticketId, ct));

    [HttpPost("work-orders"), Authorize(Roles = "Staff,DepartmentHead,Admin,SuperAdmin")]
    public async Task<ActionResult<WorkOrderDto>> CreateWorkOrder(CreateWorkOrderRequest request, CancellationToken ct)
        => Ok(await workOrders.CreateAsync(request, ct));

    [HttpPut("work-orders/{id:int}"), Authorize(Roles = "Staff,DepartmentHead,Admin,SuperAdmin")]
    public async Task<ActionResult<WorkOrderDto>> UpdateWorkOrder(int id, UpdateWorkOrderRequest request, CancellationToken ct)
        => Ok(await workOrders.UpdateAsync(id, request, ct));
}
