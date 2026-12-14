using CampusCare.Application.Common;
using CampusCare.Application.Dtos;
using CampusCare.Application.Interfaces;
using CampusCare.Domain.Entities;
using CampusCare.Domain.Enums;
using CampusCare.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace CampusCare.Application.Services;

public class NetworkService(IAppDbContext db, ICurrentUser user, IClock clock) : INetworkService
{
    public async Task<NetworkZoneDto> RecordAsync(CreateMeasurementRequest r, CancellationToken ct = default)
    {
        if (r.DownloadMbps < 0 || r.UploadMbps < 0 || r.LatencyMs < 0 || r.PacketLossPercent is < 0 or > 100)
            throw new BusinessRuleException("Measurement values are out of range.");
        if (!await db.Locations.AnyAsync(l => l.Id == r.LocationId, ct)) throw new NotFoundException("Location not found.");

        var source = user.Role is Roles.Student ? MeasurementSource.Reported : MeasurementSource.Manual;
        db.NetworkMeasurements.Add(new NetworkMeasurement
        {
            LocationId = r.LocationId,
            DownloadMbps = r.DownloadMbps,
            UploadMbps = r.UploadMbps,
            LatencyMs = r.LatencyMs,
            PacketLossPercent = r.PacketLossPercent,
            SignalStrengthDbm = r.SignalStrengthDbm,
            TicketId = r.TicketId,
            MeasuredById = user.Id,
            Source = source,
            MeasuredAt = clock.UtcNow
        });
        await db.SaveChangesAsync(ct);

        var zones = await GetZonesAsync(30, ct);
        return zones.First(z => z.LocationId == r.LocationId);
    }

    public async Task<IReadOnlyList<NetworkZoneDto>> GetZonesAsync(int days, CancellationToken ct = default)
    {
        var since = clock.UtcNow.AddDays(-Math.Clamp(days, 1, 365));

        var stats = await db.NetworkMeasurements.AsNoTracking()
            .Where(m => m.MeasuredAt >= since)
            .GroupBy(m => m.LocationId)
            .Select(g => new
            {
                LocationId = g.Key,
                Samples = g.Count(),
                Down = g.Average(m => m.DownloadMbps),
                Latency = g.Average(m => m.LatencyMs),
                Loss = g.Average(m => m.PacketLossPercent)
            })
            .ToListAsync(ct);

        var ids = stats.Select(s => s.LocationId).ToList();
        var locations = await db.Locations.AsNoTracking().Where(l => ids.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);

        var networkTickets = await db.Tickets.AsNoTracking()
            .Where(t => t.CreatedAt >= since && t.Category.Name.Contains("Network"))
            .GroupBy(t => t.LocationId)
            .Select(g => new { LocationId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.LocationId, x => x.Count, ct);

        return stats.Select(s =>
        {
            var loc = locations[s.LocationId];
            var score = NetworkScore.Compute(s.Down, s.Latency, s.Loss);
            return new NetworkZoneDto(loc.Id, loc.DisplayName, loc.Building, loc.Floor, loc.Latitude, loc.Longitude,
                s.Samples, Math.Round(s.Down, 1), Math.Round(s.Latency, 1), Math.Round(s.Loss, 2),
                networkTickets.GetValueOrDefault(loc.Id), score, NetworkScore.Classify(score));
        }).OrderBy(z => z.QualityScore).ToList();
    }

    public async Task<IReadOnlyList<NetworkZoneDto>> GetWeakZonesAsync(int days, CancellationToken ct = default) =>
        (await GetZonesAsync(days, ct)).Where(z => z.Rating == "Weak").ToList();
}

public class WorkOrderService(IAppDbContext db, ICurrentUser user, IClock clock, INotificationService notifier) : IWorkOrderService
{
    public async Task<WorkOrderDto> CreateAsync(CreateWorkOrderRequest r, CancellationToken ct = default)
    {
        if (user.Role is Roles.Student) throw new ForbiddenException();
        if (string.IsNullOrWhiteSpace(r.Description)) throw new BusinessRuleException("Description is required.");

        var ticket = await db.Tickets.ApplyScope(user).FirstOrDefaultAsync(t => t.Id == r.TicketId, ct)
                     ?? throw new NotFoundException("Ticket not found.");

        var count = await db.WorkOrders.CountAsync(ct);
        var order = new WorkOrder
        {
            WorkOrderNumber = $"WO-{clock.UtcNow.Year}-{count + 1:D5}",
            TicketId = ticket.Id,
            AssignedToId = r.AssignedToId ?? ticket.AssignedToId,
            Description = r.Description.Trim(),
            ScheduledFor = r.ScheduledFor,
            CreatedAt = clock.UtcNow
        };
        db.WorkOrders.Add(order);

        if (order.AssignedToId is int staffId && staffId != user.Id)
            notifier.Enqueue(staffId, "New work order", $"{order.WorkOrderNumber} for {ticket.TicketNumber}", NotificationType.Assignment, ticket);

        await db.SaveChangesAsync(ct);
        return (await ListAsync(ticket.Id, ct)).First(w => w.Id == order.Id);
    }

    public async Task<WorkOrderDto> UpdateAsync(int id, UpdateWorkOrderRequest r, CancellationToken ct = default)
    {
        if (user.Role is Roles.Student) throw new ForbiddenException();

        var order = await db.WorkOrders.Include(w => w.Ticket).FirstOrDefaultAsync(w => w.Id == id, ct)
                    ?? throw new NotFoundException("Work order not found.");
        var visible = await db.Tickets.ApplyScope(user).AnyAsync(t => t.Id == order.TicketId, ct);
        if (!visible) throw new NotFoundException("Work order not found.");

        order.Status = r.Status;
        if (r.MaterialsCost is not null) order.MaterialsCost = r.MaterialsCost.Value;
        if (r.LabourHours is not null) order.LabourHours = r.LabourHours.Value;
        order.CompletedAt = r.Status == WorkOrderStatus.Completed ? clock.UtcNow : null;

        await db.SaveChangesAsync(ct);
        return (await ListAsync(order.TicketId, ct)).First(w => w.Id == id);
    }

    public async Task<IReadOnlyList<WorkOrderDto>> ListAsync(int? ticketId, CancellationToken ct = default)
    {
        if (user.Role is Roles.Student) throw new ForbiddenException();

        var visibleTickets = db.Tickets.AsNoTracking().ApplyScope(user);
        var query = db.WorkOrders.AsNoTracking().Where(w => visibleTickets.Any(t => t.Id == w.TicketId));
        if (ticketId is not null) query = query.Where(w => w.TicketId == ticketId);

        return await query.OrderByDescending(w => w.CreatedAt).Take(200)
            .Select(w => new WorkOrderDto(w.Id, w.WorkOrderNumber, w.TicketId, w.Ticket.TicketNumber, w.Description, w.Status,
                w.AssignedTo != null ? w.AssignedTo.FullName : null, w.ScheduledFor, w.CompletedAt, w.MaterialsCost, w.LabourHours))
            .ToListAsync(ct);
    }
}

public class OrganizationService(IAppDbContext db, IAuditService audit) : IOrganizationService
{
    public async Task<IReadOnlyList<DepartmentDto>> GetDepartmentsAsync(CancellationToken ct = default)
    {
        var departments = await db.Departments.AsNoTracking().Include(d => d.Categories.Where(c => c.IsActive))
            .Where(d => d.IsActive).OrderBy(d => d.Name).ToListAsync(ct);
        return departments.Select(ToDto).ToList();
    }

    public async Task<DepartmentDto> CreateDepartmentAsync(CreateDepartmentRequest r, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(r.Name) || string.IsNullOrWhiteSpace(r.Code)) throw new BusinessRuleException("Name and code are required.");
        if (await db.Departments.AnyAsync(d => d.Code == r.Code, ct)) throw new ConflictException("A department with this code already exists.");

        var dept = new Department { Name = r.Name.Trim(), Code = r.Code.Trim().ToUpperInvariant(), Email = r.Email };
        db.Departments.Add(dept);
        audit.Log("DepartmentCreated", nameof(Department), null, dept.Name);
        await db.SaveChangesAsync(ct);
        return ToDto(dept);
    }

    public async Task<CategoryDto> CreateCategoryAsync(CreateCategoryRequest r, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) throw new BusinessRuleException("Name is required.");
        if (!await db.Departments.AnyAsync(d => d.Id == r.DepartmentId, ct)) throw new NotFoundException("Department not found.");

        var category = new Category { Name = r.Name.Trim(), DepartmentId = r.DepartmentId, DefaultPriority = r.DefaultPriority, Keywords = r.Keywords };
        db.Categories.Add(category);
        audit.Log("CategoryCreated", nameof(Category), null, category.Name);
        await db.SaveChangesAsync(ct);
        return new CategoryDto(category.Id, category.Name, category.DepartmentId, category.DefaultPriority);
    }

    public async Task<IReadOnlyList<LocationDto>> GetLocationsAsync(string? building, CancellationToken ct = default)
    {
        var query = db.Locations.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(building)) query = query.Where(l => l.Building.Contains(building));
        var items = await query.OrderBy(l => l.Building).ThenBy(l => l.Floor).ThenBy(l => l.Room).ToListAsync(ct);
        return items.Select(ToDto).ToList();
    }

    public async Task<LocationDto> CreateLocationAsync(CreateLocationRequest r, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(r.Building) || string.IsNullOrWhiteSpace(r.Room)) throw new BusinessRuleException("Building and room are required.");
        var location = new Location { Building = r.Building.Trim(), Floor = r.Floor, Room = r.Room.Trim(), Latitude = r.Latitude, Longitude = r.Longitude };
        db.Locations.Add(location);
        await db.SaveChangesAsync(ct);
        return ToDto(location);
    }

    public async Task<LocationDto> GetLocationByQrAsync(string token, CancellationToken ct = default)
    {
        var location = await db.Locations.AsNoTracking().FirstOrDefaultAsync(l => l.QrToken == token, ct)
                       ?? throw new NotFoundException("Unknown QR code.");
        return ToDto(location);
    }

    private static DepartmentDto ToDto(Department d) =>
        new(d.Id, d.Name, d.Code, d.Categories.Select(c => new CategoryDto(c.Id, c.Name, c.DepartmentId, c.DefaultPriority)).ToList());

    private static LocationDto ToDto(Location l) => new(l.Id, l.Building, l.Floor, l.Room, l.DisplayName, l.QrToken);
}
