using System.Text;
using CampusCare.Application.Common;
using CampusCare.Application.Dtos;
using CampusCare.Application.Interfaces;
using CampusCare.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace CampusCare.Application.Services;

public class AnalyticsService(IAppDbContext db, ICurrentUser user, IClock clock) : IAnalyticsService
{
    private record Row(
        int Id, TicketStatus Status, Priority Priority, string Category, string Department, string Building,
        DateTime CreatedAt, DateTime? ResolvedAt, DateTime? FirstRespondedAt, DateTime ResolutionDueAt,
        DateTime ResponseDueAt, bool Breached, int? Rating);

    private static bool IsResolved(Row r) => r.Status is TicketStatus.Resolved or TicketStatus.Closed;
    private static bool IsOpen(Row r) => r.Status is not (TicketStatus.Resolved or TicketStatus.Closed or TicketStatus.Rejected);

    public async Task<DashboardDto> GetDashboardAsync(DateTime? from, DateTime? to, CancellationToken ct = default)
    {
        if (user.Role == Roles.Student) throw new Domain.Exceptions.ForbiddenException("Analytics are not available to students.");

        var now = clock.UtcNow;
        var start = from ?? now.AddDays(-90);
        var end = to ?? now.AddDays(1);

        var rows = await db.Tickets.AsNoTracking().ApplyScope(user)
            .Where(t => t.CreatedAt >= start && t.CreatedAt <= end)
            .Select(t => new Row(
                t.Id, t.Status, t.Priority, t.Category.Name, t.Department.Name, t.Location.Building,
                t.CreatedAt, t.ResolvedAt, t.FirstRespondedAt, t.ResolutionDueAt, t.ResponseDueAt, t.IsSlaBreached,
                t.Feedback != null ? t.Feedback.Rating : (int?)null))
            .ToListAsync(ct);

        var resolved = rows.Where(r => r.ResolvedAt != null).ToList();

        var trendStart = now.Date.AddDays(-29);
        var trend = Enumerable.Range(0, 30).Select(i => trendStart.AddDays(i))
            .Select(day => new TrendPoint(day,
                rows.Count(r => r.CreatedAt.Date == day),
                rows.Count(r => r.ResolvedAt != null && r.ResolvedAt.Value.Date == day)))
            .ToList();

        return new DashboardDto(
            TotalTickets: rows.Count,
            OpenTickets: rows.Count(IsOpen),
            ResolvedTickets: rows.Count(IsResolved),
            BreachedTickets: rows.Count(r => r.Breached),
            SlaCompliancePercent: Compliance(resolved),
            AvgResolutionHours: AvgHours(resolved),
            AvgFirstResponseMinutes: Round(rows.Where(r => r.FirstRespondedAt != null)
                .Select(r => (r.FirstRespondedAt!.Value - r.CreatedAt).TotalMinutes).DefaultIfEmpty(double.NaN).Average()),
            AvgRating: Round(rows.Where(r => r.Rating != null).Select(r => (double)r.Rating!.Value).DefaultIfEmpty(double.NaN).Average()),
            ByStatus: Count(rows, r => r.Status.ToString()),
            ByPriority: Count(rows, r => r.Priority.ToString()),
            ByCategory: Count(rows, r => r.Category).Take(10).ToList(),
            HotspotBuildings: Count(rows, r => r.Building).Take(5).ToList(),
            Departments: rows.GroupBy(r => r.Department).Select(g =>
            {
                var done = g.Where(r => r.ResolvedAt != null).ToList();
                return new DepartmentPerformanceDto(
                    g.Key, g.Count(), g.Count(IsOpen), g.Count(IsResolved), g.Count(r => r.Breached),
                    AvgHours(done), Compliance(done),
                    Round(g.Where(r => r.Rating != null).Select(r => (double)r.Rating!.Value).DefaultIfEmpty(double.NaN).Average()));
            }).OrderByDescending(d => d.Total).ToList(),
            Trend: trend);
    }

    public async Task<IReadOnlyList<TicketListItemDto>> GetSlaBreachesAsync(CancellationToken ct = default)
    {
        if (user.Role == Roles.Student) throw new Domain.Exceptions.ForbiddenException();

        var now = clock.UtcNow;
        var rows = await db.Tickets.AsNoTracking().ApplyScope(user)
            .Where(t => t.IsSlaBreached && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected)
            .OrderBy(t => t.ResolutionDueAt)
            .Take(200)
            .Select(t => new
            {
                t.Id, t.TicketNumber, t.Title, t.Status, t.Priority,
                Category = t.Category.Name, Department = t.Department.Name,
                Building = t.Location.Building, t.Location.Floor, t.Location.Room,
                CreatedBy = t.CreatedBy.FullName,
                AssignedTo = t.AssignedTo != null ? t.AssignedTo.FullName : null,
                t.CreatedAt, t.ResolutionDueAt, t.IsSlaBreached
            })
            .ToListAsync(ct);

        return rows.Select(r => new TicketListItemDto(r.Id, r.TicketNumber, r.Title, r.Status, r.Priority, r.Category,
            r.Department, $"{r.Building}, Floor {r.Floor}, {r.Room}", r.CreatedBy, r.AssignedTo, r.CreatedAt,
            r.ResolutionDueAt, r.IsSlaBreached, Math.Round((r.ResolutionDueAt - now).TotalMinutes, 0))).ToList();
    }

    public async Task<byte[]> ExportTicketsCsvAsync(DateTime? from, DateTime? to, CancellationToken ct = default)
    {
        if (user.Role == Roles.Student) throw new Domain.Exceptions.ForbiddenException();

        var start = from ?? DateTime.MinValue;
        var end = to ?? DateTime.MaxValue;
        var rows = await db.Tickets.AsNoTracking().ApplyScope(user)
            .Where(t => t.CreatedAt >= start && t.CreatedAt <= end)
            .OrderBy(t => t.CreatedAt)
            .Select(t => new
            {
                t.TicketNumber, t.Title, Category = t.Category.Name, Department = t.Department.Name,
                Building = t.Location.Building, t.Location.Floor, t.Location.Room,
                t.Priority, t.Status, CreatedBy = t.CreatedBy.FullName,
                AssignedTo = t.AssignedTo != null ? t.AssignedTo.FullName : null,
                t.CreatedAt, t.FirstRespondedAt, t.ResolvedAt, t.ResolutionDueAt, t.IsSlaBreached, t.ReopenCount,
                Rating = t.Feedback != null ? t.Feedback.Rating : (int?)null
            })
            .ToListAsync(ct);

        var sb = new StringBuilder();
        sb.AppendLine("TicketNumber,Title,Category,Department,Location,Priority,Status,CreatedBy,AssignedTo,CreatedAtUtc,FirstResponseUtc,ResolvedAtUtc,DueAtUtc,SlaBreached,ReopenCount,Rating,ResolutionHours");
        foreach (var r in rows)
        {
            var resolutionHours = r.ResolvedAt is null ? "" : Math.Round((r.ResolvedAt.Value - r.CreatedAt).TotalHours, 2).ToString(System.Globalization.CultureInfo.InvariantCulture);
            sb.AppendLine(string.Join(',',
                Csv(r.TicketNumber), Csv(r.Title), Csv(r.Category), Csv(r.Department),
                Csv($"{r.Building} F{r.Floor} {r.Room}"), r.Priority, r.Status, Csv(r.CreatedBy), Csv(r.AssignedTo),
                Iso(r.CreatedAt), Iso(r.FirstRespondedAt), Iso(r.ResolvedAt), Iso(r.ResolutionDueAt),
                r.IsSlaBreached, r.ReopenCount, r.Rating?.ToString() ?? "", resolutionHours));
        }

        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    // ---- helpers ----
    private static List<CountItem> Count(IEnumerable<Row> rows, Func<Row, string> key) =>
        rows.GroupBy(key).Select(g => new CountItem(g.Key, g.Count())).OrderByDescending(c => c.Count).ToList();

    private static double? Compliance(List<Row> resolved) =>
        resolved.Count == 0 ? null : Math.Round(resolved.Count(r => r.ResolvedAt <= r.ResolutionDueAt) * 100.0 / resolved.Count, 1);

    private static double? AvgHours(List<Row> resolved) =>
        resolved.Count == 0 ? null : Math.Round(resolved.Average(r => (r.ResolvedAt!.Value - r.CreatedAt).TotalHours), 1);

    private static double? Round(double value) => double.IsNaN(value) ? null : Math.Round(value, 1);

    private static string Iso(DateTime? d) => d?.ToString("yyyy-MM-dd HH:mm:ss") ?? "";

    private static string Csv(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        // Neutralise spreadsheet formula injection, then quote.
        if (value[0] is '=' or '+' or '-' or '@') value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
