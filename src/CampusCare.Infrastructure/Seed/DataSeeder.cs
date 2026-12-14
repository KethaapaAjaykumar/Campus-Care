using CampusCare.Application.Common;
using CampusCare.Domain.Entities;
using CampusCare.Domain.Enums;
using CampusCare.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CampusCare.Infrastructure.Seed;

/// <summary>
/// Loads realistic demo data: 6 departments, ~13 categories, ~75 locations, ~60 users, 180 tickets
/// spread over the last 60 days (with histories, comments, SLA breaches, escalations, feedback,
/// work orders, notifications) and ~800 Wi-Fi measurements with deliberately weak zones.
/// The random generator is seeded, so every run produces the same shape of data.
/// All demo accounts use the password in <see cref="DemoPassword"/>.
/// </summary>
public class DataSeeder(
    AppDbContext db,
    UserManager<AppUser> users,
    RoleManager<IdentityRole<int>> roleManager,
    IOptions<SlaOptions> slaOptions,
    ILogger<DataSeeder> logger)
{
    public const string DemoPassword = "Campus@123";
    private const int TicketCount = 180;

    private readonly Random _rng = new(42);
    private DateTime _now;

    private record People(
        AppUser SuperAdmin, AppUser Admin,
        Dictionary<string, AppUser> Heads,
        Dictionary<string, List<AppUser>> Staff,
        List<AppUser> Students);

    // Locations whose Wi-Fi is deliberately bad (building, floor) so the heatmap has something to show.
    private static readonly HashSet<(string, int)> WeakZones =
        [("Central Library", 2), ("Boys Hostel 1", 2), ("Boys Hostel 1", 3), ("Academic Block B", 3), ("Central Cafeteria", 0)];
    private static readonly HashSet<(string, int)> FairZones =
        [("Girls Hostel 1", 3), ("Academic Block A", 0), ("Administration Block", 1)];

    private static readonly (string Name, int Weight)[] CategoryWeights =
    [
        ("Network & Wi-Fi", 22), ("Computers & Projectors", 6), ("Accounts & Software", 6), ("Electrical Fault", 12),
        ("Air Conditioning", 6), ("Lift & Elevator", 2), ("Plumbing & Water", 12), ("Civil & Furniture", 8),
        ("Cleanliness", 9), ("Pest Control", 3), ("Hostel & Mess", 8), ("Safety & Security", 4), ("Parking & Gate", 2)
    ];

    public async Task SeedAsync(CancellationToken ct = default)
    {
        if (await db.Departments.AnyAsync(ct))
        {
            logger.LogInformation("Database already contains data; skipping the demo seed.");
            return;
        }

        _now = DateTime.UtcNow;
        logger.LogInformation("Seeding demo data (this takes a few seconds)...");

        foreach (var role in Roles.All)
            if (!await roleManager.RoleExistsAsync(role))
                await roleManager.CreateAsync(new IdentityRole<int>(role));

        var departments = SeedDepartments();
        await db.SaveChangesAsync(ct);

        var categories = SeedCategories(departments);
        var locations = SeedLocations();
        var slaConfigs = SeedSla();
        await db.SaveChangesAsync(ct);

        var people = await SeedUsersAsync(departments);

        var tickets = BuildTickets(departments, categories, locations, slaConfigs, people);
        db.Tickets.AddRange(tickets);
        await db.SaveChangesAsync(ct);

        LinkDuplicates(tickets);
        SeedWorkOrders(tickets);
        SeedNotifications(tickets, people, departments);
        SeedNetworkMeasurements(locations);
        db.AuditLogs.Add(new AuditLog { Action = "DatabaseSeeded", EntityName = "System", Details = $"{tickets.Count} demo tickets", CreatedAt = _now });
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Demo data ready: {Tickets} tickets. Log in as admin@campuscare.edu / {Password}", tickets.Count, DemoPassword);
    }

    // ------------------------------------------------------------------ reference data

    private Dictionary<string, Department> SeedDepartments()
    {
        var list = new[]
        {
            new Department { Code = "IT", Name = "IT Services", Email = "it@campuscare.edu" },
            new Department { Code = "ELEC", Name = "Electrical & Maintenance", Email = "electrical@campuscare.edu" },
            new Department { Code = "CIVIL", Name = "Civil & Plumbing", Email = "civil@campuscare.edu" },
            new Department { Code = "HK", Name = "Housekeeping", Email = "housekeeping@campuscare.edu" },
            new Department { Code = "HOSTEL", Name = "Hostel Administration", Email = "hostel@campuscare.edu" },
            new Department { Code = "SEC", Name = "Security & Transport", Email = "security@campuscare.edu" }
        };
        db.Departments.AddRange(list);
        return list.ToDictionary(d => d.Code);
    }

    private Dictionary<string, Category> SeedCategories(Dictionary<string, Department> d)
    {
        var defs = new (string Name, string Dept, Priority Priority, string Keywords)[]
        {
            ("Network & Wi-Fi", "IT", Priority.High, "wifi, internet, network, lan, router, bandwidth, ethernet, no connectivity, access point"),
            ("Computers & Projectors", "IT", Priority.Medium, "computer, pc, projector, printer, keyboard, monitor, lab system, laptop"),
            ("Accounts & Software", "IT", Priority.Medium, "login, log in, password, portal, erp, software, license, email id"),
            ("Electrical Fault", "ELEC", Priority.High, "light, tubelight, switch, socket, power, fan, mcb, short circuit, electricity, bulb, sparking"),
            ("Air Conditioning", "ELEC", Priority.Medium, "ac, air conditioner, air conditioning, cooling, compressor"),
            ("Lift & Elevator", "ELEC", Priority.Critical, "lift, elevator, stuck between floors"),
            ("Plumbing & Water", "CIVIL", Priority.Medium, "tap, leak, leaking, pipe, water, drain, flush, washroom, plumbing, drinking water"),
            ("Civil & Furniture", "CIVIL", Priority.Low, "bench, desk, door, window, ceiling, crack, furniture, wall, plaster, hinge, chair"),
            ("Cleanliness", "HK", Priority.Low, "dirty, garbage, cleaning, cleaned, dustbin, smell, sweeping, litter"),
            ("Pest Control", "HK", Priority.Medium, "cockroach, cockroaches, rats, mosquito, pest, termite, breeding"),
            ("Hostel & Mess", "HOSTEL", Priority.Medium, "mess, hostel, warden, laundry, roommate, food quality"),
            ("Safety & Security", "SEC", Priority.High, "theft, security, cctv, lost, stranger, fight, harassment, suspicious"),
            ("Parking & Gate", "SEC", Priority.Low, "parking, vehicle, gate, traffic, gate pass")
        };

        var result = new Dictionary<string, Category>();
        foreach (var def in defs)
        {
            var category = new Category { Name = def.Name, Department = d[def.Dept], DefaultPriority = def.Priority, Keywords = def.Keywords };
            db.Categories.Add(category);
            result[def.Name] = category;
        }
        return result;
    }

    private List<Location> SeedLocations()
    {
        // (building, floors, room naming)
        var buildings = new (string Name, int Floors, Func<int, int, string> Room)[]
        {
            ("Academic Block A", 4, (f, n) => $"A-{f}0{n}"),
            ("Academic Block B", 4, (f, n) => $"B-{f}0{n}"),
            ("Central Library", 3, (f, n) => n switch { 1 => "Reading Hall", 2 => "Digital Section", _ => "Reference Section" }),
            ("Computer Centre", 2, (f, n) => $"Lab {f * 3 + n}"),
            ("Administration Block", 2, (f, n) => n switch { 1 => "Reception", 2 => "Accounts Office", _ => "Conference Room" }),
            ("Boys Hostel 1", 4, (f, n) => $"Room {f}0{n}"),
            ("Girls Hostel 1", 4, (f, n) => $"Room {f}0{n}"),
            ("Central Cafeteria", 1, (f, n) => n switch { 1 => "Dining Hall", 2 => "Kitchen", _ => "Seating Area" }),
            ("Sports Complex", 1, (f, n) => n == 1 ? "Gymnasium" : "Indoor Court"),
            ("Main Gate", 1, (f, n) => n == 1 ? "Entry Gate" : "Parking Area")
        };

        var result = new List<Location>();
        var index = 0;
        foreach (var b in buildings)
        {
            var baseLat = 30.9000 + (index % 3) * 0.0011;
            var baseLng = 75.8560 + index * 0.0013;
            var roomsPerFloor = b.Name is "Sports Complex" or "Main Gate" ? 2 : 3;

            for (var floor = 0; floor < b.Floors; floor++)
                for (var n = 1; n <= roomsPerFloor; n++)
                    result.Add(new Location
                    {
                        Building = b.Name,
                        Floor = floor,
                        Room = b.Room(floor, n),
                        Latitude = Math.Round(baseLat + n * 0.00008, 6),
                        Longitude = Math.Round(baseLng + floor * 0.00005, 6),
                        QrToken = Guid.NewGuid().ToString("N")
                    });
            index++;
        }

        db.Locations.AddRange(result);
        return result;
    }

    private Dictionary<Priority, SlaConfiguration> SeedSla()
    {
        // Low priority counts working hours only: 960 min = 16 working hours = two working days.
        var configs = new[]
        {
            new SlaConfiguration { Priority = Priority.Critical, ResponseMinutes = 15, ResolutionMinutes = 120, ReminderThresholdPercent = 75 },
            new SlaConfiguration { Priority = Priority.High, ResponseMinutes = 30, ResolutionMinutes = 480, ReminderThresholdPercent = 75 },
            new SlaConfiguration { Priority = Priority.Medium, ResponseMinutes = 120, ResolutionMinutes = 1440, ReminderThresholdPercent = 75 },
            new SlaConfiguration { Priority = Priority.Low, ResponseMinutes = 240, ResolutionMinutes = 960, ReminderThresholdPercent = 75, UseBusinessHours = true }
        };
        db.SlaConfigurations.AddRange(configs);
        return configs.ToDictionary(c => c.Priority);
    }

    // ------------------------------------------------------------------ users

    private async Task<People> SeedUsersAsync(Dictionary<string, Department> departments)
    {
        var superAdmin = await CreateUserAsync("superadmin@campuscare.edu", "Priya Nandan (Super Admin)", Roles.SuperAdmin, null, "EMP-0001");
        var admin = await CreateUserAsync("admin@campuscare.edu", "Arjun Kapoor (Admin)", Roles.Admin, null, "EMP-0002");

        var headNames = new Dictionary<string, string>
        {
            ["IT"] = "Dr. Anil Mehta", ["ELEC"] = "Er. Prakash Nair", ["CIVIL"] = "Er. Suresh Gill",
            ["HK"] = "Mrs. Anita Bedi", ["HOSTEL"] = "Dr. Meenakshi Rao", ["SEC"] = "Col. Harbans Dhillon"
        };
        var staffNames = new Dictionary<string, string[]>
        {
            ["IT"] = ["Rohit Sharma", "Neha Verma", "Karan Malhotra", "Simran Kaur"],
            ["ELEC"] = ["Gurpreet Singh", "Amit Kumar", "Harjit Singh"],
            ["CIVIL"] = ["Balwinder Singh", "Sunil Yadav", "Manpreet Kaur"],
            ["HK"] = ["Sunita Devi", "Ramesh Lal", "Kavita Rani"],
            ["HOSTEL"] = ["Jaspreet Kaur", "Vikram Chauhan"],
            ["SEC"] = ["Sukhdev Singh", "Rajesh Thakur"]
        };

        var heads = new Dictionary<string, AppUser>();
        var staff = new Dictionary<string, List<AppUser>>();
        var empNo = 10;
        foreach (var (code, dept) in departments)
        {
            heads[code] = await CreateUserAsync($"head.{code.ToLower()}@campuscare.edu", headNames[code], Roles.DepartmentHead, dept.Id, $"EMP-{empNo++:D4}");
            staff[code] = new List<AppUser>();
            var n = 1;
            foreach (var name in staffNames[code])
                staff[code].Add(await CreateUserAsync($"{code.ToLower()}.staff{n++}@campuscare.edu", name, Roles.Staff, dept.Id, $"EMP-{empNo++:D4}"));
        }

        // One electrician is on leave: auto-assignment must skip them.
        var onLeave = staff["ELEC"][^1];
        onLeave.IsAvailable = false;
        await users.UpdateAsync(onLeave);

        string[] first = ["Aarav", "Vihaan", "Aditya", "Ishaan", "Rohan", "Kabir", "Arnav", "Dev", "Ananya", "Diya", "Isha", "Kavya", "Meera", "Naina", "Priya", "Riya", "Saanvi", "Tanya", "Harleen", "Gagan"];
        string[] last = ["Sharma", "Singh", "Verma", "Gupta", "Kaur", "Bansal", "Chopra", "Arora", "Mehta", "Bajwa", "Sandhu", "Grewal"];
        var students = new List<AppUser>();
        for (var i = 1; i <= 30; i++)
            students.Add(await CreateUserAsync($"student{i:D2}@campuscare.edu", $"{first[(i * 7) % first.Length]} {last[(i * 5) % last.Length]}",
                Roles.Student, null, $"CS26{i:D3}"));

        return new People(superAdmin, admin, heads, staff, students);
    }

    private async Task<AppUser> CreateUserAsync(string email, string fullName, string role, int? departmentId, string externalId)
    {
        var user = new AppUser
        {
            UserName = email, Email = email, EmailConfirmed = true, FullName = fullName, ExternalId = externalId,
            DepartmentId = departmentId, CreatedAt = _now.AddDays(-90)
        };
        var result = await users.CreateAsync(user, DemoPassword);
        if (!result.Succeeded)
            throw new InvalidOperationException($"Could not seed {email}: {string.Join("; ", result.Errors.Select(e => e.Description))}");
        await users.AddToRoleAsync(user, role);
        return user;
    }

    // ------------------------------------------------------------------ tickets

    private List<Ticket> BuildTickets(
        Dictionary<string, Department> departments, Dictionary<string, Category> categories, List<Location> locations,
        Dictionary<Priority, SlaConfiguration> sla, People people)
    {
        var calc = new SlaCalculator(slaOptions.Value);
        var deptCodeById = departments.ToDictionary(d => d.Value.Id, d => d.Key);
        var load = people.Staff.Values.SelectMany(s => s).ToDictionary(s => s.Id, _ => 0.0);

        var weighted = new List<Category>();
        foreach (var (name, weight) in CategoryWeights)
            for (var i = 0; i < weight; i++) weighted.Add(categories[name]);

        var result = new List<Ticket>();

        for (var i = 0; i < TicketCount; i++)
        {
            var category = Pick(weighted);
            var location = PickLocation(category.Name, locations);
            var student = Pick(people.Students);
            var priority = Vary(category.DefaultPriority);
            var created = _now.AddDays(-Math.Pow(_rng.NextDouble(), 1.3) * 60).AddMinutes(-10);
            var config = sla[priority];
            var deptCode = deptCodeById[category.DepartmentId];
            var head = people.Heads[deptCode];
            var (title, description) = Compose(category.Name, location);

            var responseDue = calc.AddMinutes(created, config.ResponseMinutes, config.UseBusinessHours);
            var resolutionDue = calc.AddMinutes(created, config.ResolutionMinutes, config.UseBusinessHours);
            var window = resolutionDue - created;

            var t = new Ticket
            {
                Title = title, Description = description, Priority = priority,
                CategoryId = category.Id, DepartmentId = category.DepartmentId, LocationId = location.Id,
                CreatedById = student.Id, CreatedAt = created, SlaStartedAt = created,
                ResponseDueAt = responseDue, ResolutionDueAt = resolutionDue, Status = TicketStatus.Submitted
            };
            History(t, null, TicketStatus.Submitted, student.Id, "Ticket created", created);

            // ~4% are rejected (out of scope / not a real issue).
            if (_rng.NextDouble() < 0.04)
            {
                var at = created.AddHours(Next(1, 6));
                t.Status = TicketStatus.Rejected;
                History(t, TicketStatus.Submitted, TicketStatus.Rejected, head.Id, "Not a campus maintenance issue - please contact the concerned office.", at);
                result.Add(t);
                continue;
            }

            // ---- auto-assignment: lowest workload among available staff ----
            var staff = people.Staff[deptCode].Where(s => s.IsAvailable).OrderBy(s => load[s.Id] + _rng.NextDouble()).First();
            var assignedAt = created.AddMinutes(Next(1, 4));
            t.Assignments.Add(new TicketAssignment { AssignedToId = staff.Id, AssignedAt = assignedAt, IsAutomatic = true, Reason = "Auto-assigned to the staff member with the lowest workload" });
            t.AssignedToId = staff.Id;
            t.Status = TicketStatus.Assigned;
            History(t, TicketStatus.Submitted, TicketStatus.Assigned, null, "Auto-assigned", assignedAt);

            // ---- timeline decisions ----
            var respFactor = _rng.NextDouble() < 0.88 ? Next(0.1, 0.95) : Next(1.1, 2.5);
            var firstResponse = assignedAt.AddMinutes(config.ResponseMinutes * respFactor);
            var resFactor = _rng.NextDouble() < 0.78 ? Next(0.15, 0.95) : Next(1.05, 2.2);
            var resolvedAt = created + window * resFactor;
            var isResolved = resolvedAt <= _now;

            if (isResolved)
            {
                var started = firstResponse < resolvedAt ? firstResponse : assignedAt.AddMinutes(1);
                t.FirstRespondedAt = started;
                t.Status = TicketStatus.InProgress;
                History(t, TicketStatus.Assigned, TicketStatus.InProgress, staff.Id, null, started);
                t.IsResponseBreached = started > responseDue;

                var from = TicketStatus.InProgress;
                if (resolvedAt > resolutionDue)
                {
                    t.IsSlaBreached = true;
                    t.EscalationLevel = 1;
                    t.Escalations.Add(new Escalation { EscalatedToId = head.Id, Level = 1, Reason = "Resolution SLA breached", EscalatedAt = resolutionDue });
                    History(t, TicketStatus.InProgress, TicketStatus.Escalated, null, "Resolution SLA breached", resolutionDue);
                    from = TicketStatus.Escalated;
                }

                var note = Pick(ResolutionNotes[deptCode]);
                History(t, from, TicketStatus.Resolved, staff.Id, note, resolvedAt);
                t.Status = TicketStatus.Resolved;
                t.ResolvedAt = resolvedAt;
                t.ResolutionNote = note;

                // ~6% are reopened once because the problem came back.
                var reopenAt = resolvedAt.AddHours(Next(2, 20));
                if (_rng.NextDouble() < 0.06 && reopenAt < _now.AddHours(-2))
                {
                    t.ReopenCount = 1;
                    History(t, TicketStatus.Resolved, TicketStatus.Reopened, student.Id, "The problem came back after a few hours.", reopenAt);
                    t.SlaStartedAt = reopenAt;
                    t.ResolutionDueAt = calc.AddMinutes(reopenAt, config.ResolutionMinutes, config.UseBusinessHours);
                    t.ResponseDueAt = calc.AddMinutes(reopenAt, config.ResponseMinutes, config.UseBusinessHours);
                    t.IsSlaBreached = false;
                    t.EscalationLevel = t.Escalations.Count > 0 ? 1 : 0;
                    var finalAt = reopenAt + (t.ResolutionDueAt - reopenAt) * Next(0.2, 0.9);

                    if (finalAt <= _now)
                    {
                        History(t, TicketStatus.Reopened, TicketStatus.InProgress, staff.Id, null, reopenAt.AddMinutes(20));
                        History(t, TicketStatus.InProgress, TicketStatus.Resolved, staff.Id, "Replaced the faulty part and tested again.", finalAt);
                        t.ResolvedAt = finalAt;
                        t.Status = TicketStatus.Resolved;
                    }
                    else
                    {
                        t.ResolvedAt = null;
                        t.ResolutionNote = null;
                        t.Status = TicketStatus.Reopened;
                    }
                }

                if (t.Status == TicketStatus.Resolved)
                {
                    var closeAt = t.ResolvedAt!.Value.AddHours(Next(8, 70));
                    if (closeAt <= _now)
                    {
                        var byStudent = _rng.NextDouble() < 0.7;
                        History(t, TicketStatus.Resolved, TicketStatus.Closed, byStudent ? student.Id : null,
                            byStudent ? "Confirmed by reporter" : "Closed automatically after 72h without reopening", closeAt);
                        t.Status = TicketStatus.Closed;
                        t.ClosedAt = closeAt;
                    }
                }

                if (t.ResolvedAt is not null && _rng.NextDouble() < 0.7)
                {
                    var rating = t.IsSlaBreached || t.ReopenCount > 0
                        ? Pick(new[] { 1, 2, 2, 3, 3, 4 })
                        : Pick(new[] { 3, 4, 4, 5, 5, 5 });
                    var feedbackAt = t.ResolvedAt.Value.AddHours(Next(1, 30));
                    if (feedbackAt <= _now)
                        t.Feedback = new Feedback
                        {
                            UserId = student.Id, Rating = rating, CreatedAt = feedbackAt,
                            Comment = Pick(rating >= 4 ? PositiveFeedback : NegativeFeedback)
                        };
                }

                load[staff.Id] += 0.2;
            }
            else
            {
                // ---- still open ----
                var started = firstResponse <= _now;
                if (started)
                {
                    t.FirstRespondedAt = firstResponse;
                    t.Status = TicketStatus.InProgress;
                    History(t, TicketStatus.Assigned, TicketStatus.InProgress, staff.Id, null, firstResponse);
                }
                t.IsResponseBreached = started ? firstResponse > responseDue : _now > responseDue;

                if (_now > resolutionDue)
                {
                    t.IsSlaBreached = true;
                    t.EscalationLevel = 1;
                    t.Escalations.Add(new Escalation { EscalatedToId = head.Id, Level = 1, Reason = "Resolution SLA breached", EscalatedAt = resolutionDue });
                    History(t, t.Status, TicketStatus.Escalated, null, "Resolution SLA breached", resolutionDue);
                    t.Status = TicketStatus.Escalated;

                    if (_now >= resolutionDue.AddMinutes(window.TotalMinutes * 0.5))
                    {
                        t.EscalationLevel = 2;
                        t.Escalations.Add(new Escalation
                        {
                            EscalatedToId = people.Admin.Id, Level = 2, Reason = "Still unresolved long after the SLA deadline",
                            EscalatedAt = resolutionDue.AddMinutes(window.TotalMinutes * 0.5)
                        });
                    }
                }
                else if (started && _rng.NextDouble() < 0.08)
                {
                    var holdAt = Max(firstResponse.AddMinutes(1), _now.AddHours(-Next(1, 20)));
                    t.Status = TicketStatus.OnHold;
                    t.HoldStartedAt = holdAt;
                    History(t, TicketStatus.InProgress, TicketStatus.OnHold, staff.Id, "Waiting for the reporter to provide access to the room.", holdAt);
                }

                t.ReminderSent = t.IsSlaBreached || t.SlaPercentConsumed(_now) >= config.ReminderThresholdPercent;
                load[staff.Id] += 3;
            }

            AddComments(t, staff, student, firstResponse);
            result.Add(t);
        }

        // Ticket numbers follow creation order, restarting each year.
        foreach (var yearGroup in result.OrderBy(t => t.CreatedAt).GroupBy(t => t.CreatedAt.Year))
        {
            var seq = 1;
            foreach (var t in yearGroup) t.TicketNumber = $"CC-{yearGroup.Key}-{seq++:D5}";
        }

        return result;
    }

    private void AddComments(Ticket t, AppUser staff, AppUser student, DateTime firstResponse)
    {
        if (_rng.NextDouble() > 0.55) return;

        var end = t.ResolvedAt ?? _now;
        DateTime Clamp(DateTime d) => d < t.CreatedAt ? t.CreatedAt.AddMinutes(2) : d > end ? end : d;

        t.Comments.Add(new TicketComment
        {
            UserId = staff.Id, Message = Pick(StaffComments), IsInternal = false, CreatedAt = Clamp(firstResponse.AddMinutes(3))
        });
        if (_rng.NextDouble() < 0.5)
            t.Comments.Add(new TicketComment
            {
                UserId = student.Id, Message = Pick(StudentReplies), IsInternal = false, CreatedAt = Clamp(firstResponse.AddMinutes(Next(20, 120)))
            });
        if (_rng.NextDouble() < 0.3)
            t.Comments.Add(new TicketComment
            {
                UserId = staff.Id, Message = Pick(InternalNotes), IsInternal = true, CreatedAt = Clamp(firstResponse.AddMinutes(Next(10, 60)))
            });
    }

    private void LinkDuplicates(List<Ticket> tickets)
    {
        var ordered = tickets.Where(t => t.Status != TicketStatus.Rejected).OrderBy(t => t.CreatedAt).ToList();
        var locationById = db.Locations.Local.ToDictionary(l => l.Id);
        var linked = 0;

        for (var j = 1; j < ordered.Count && linked < 12; j++)
        {
            var later = ordered[j];
            var earlier = ordered.Take(j).LastOrDefault(e =>
                e.CategoryId == later.CategoryId
                && later.CreatedAt - e.CreatedAt < TimeSpan.FromHours(48)
                && locationById[e.LocationId].Building == locationById[later.LocationId].Building
                && (e.ResolvedAt is null || e.ResolvedAt > later.CreatedAt));

            if (earlier is not null && _rng.NextDouble() < 0.6)
            {
                later.DuplicateOfTicketId = earlier.Id;
                linked++;
            }
        }
    }

    private void SeedWorkOrders(List<Ticket> tickets)
    {
        var maintenanceDepts = new[] { "ELEC", "CIVIL" };
        var departmentCodes = db.Departments.Local.ToDictionary(d => d.Id, d => d.Code);
        var number = 1;

        foreach (var t in tickets.Where(t => t.AssignedToId != null && maintenanceDepts.Contains(departmentCodes[t.DepartmentId])).OrderBy(t => t.CreatedAt))
        {
            if (_rng.NextDouble() > 0.45) continue;

            var completed = t.ResolvedAt is not null;
            var scheduled = t.CreatedAt.AddHours(Next(1, 12));
            db.WorkOrders.Add(new WorkOrder
            {
                WorkOrderNumber = $"WO-{t.CreatedAt.Year}-{number++:D5}",
                TicketId = t.Id,
                AssignedToId = t.AssignedToId,
                Description = Pick(WorkOrderDescriptions),
                Status = completed ? WorkOrderStatus.Completed : scheduled > _now ? WorkOrderStatus.Planned : WorkOrderStatus.InProgress,
                ScheduledFor = scheduled,
                CompletedAt = t.ResolvedAt,
                MaterialsCost = completed ? Math.Round((decimal)Next(150, 4500), 2) : 0,
                LabourHours = completed ? Math.Round(Next(0.5, 6), 1) : 0,
                CreatedAt = t.CreatedAt.AddMinutes(30)
            });
        }
    }

    private void SeedNotifications(List<Ticket> tickets, People people, Dictionary<string, Department> departments)
    {
        var headByDeptId = departments.ToDictionary(d => d.Value.Id, d => people.Heads[d.Key]);

        foreach (var t in tickets)
        {
            if (t.AssignedToId is int assignee)
                db.Notifications.Add(new Notification
                {
                    UserId = assignee, TicketId = t.Id, Title = "New ticket assigned", Type = NotificationType.Assignment,
                    Message = $"{t.Priority} priority: \"{t.Title}\"", CreatedAt = t.CreatedAt.AddMinutes(2), IsRead = t.CreatedAt < _now.AddDays(-3)
                });

            if (t.ResolvedAt is DateTime resolved)
                db.Notifications.Add(new Notification
                {
                    UserId = t.CreatedById, TicketId = t.Id, Title = "Your complaint was resolved", Type = NotificationType.Resolution,
                    Message = $"{t.TicketNumber} \"{t.Title}\" is marked resolved. Please confirm or reopen it.",
                    CreatedAt = resolved, IsRead = resolved < _now.AddDays(-2)
                });

            foreach (var e in t.Escalations)
                db.Notifications.Add(new Notification
                {
                    UserId = e.EscalatedToId, TicketId = t.Id, Title = $"Escalation level {e.Level}", Type = NotificationType.Escalation,
                    Message = $"{t.TicketNumber} ({t.Priority}): {e.Reason}.", CreatedAt = e.EscalatedAt, IsRead = e.EscalatedAt < _now.AddDays(-4)
                });
        }
    }

    // ------------------------------------------------------------------ network quality

    private void SeedNetworkMeasurements(List<Location> locations)
    {
        var sources = new[] { MeasurementSource.Automated, MeasurementSource.Automated, MeasurementSource.Manual, MeasurementSource.Reported };

        foreach (var l in locations.Where(l => l.Building is not ("Main Gate" or "Sports Complex")))
        {
            var weak = WeakZones.Contains((l.Building, l.Floor));
            var fair = FairZones.Contains((l.Building, l.Floor));
            var samples = _rng.Next(8, 17);

            for (var i = 0; i < samples; i++)
            {
                var m = new NetworkMeasurement
                {
                    LocationId = l.Id,
                    Source = Pick(sources),
                    MeasuredAt = _now.AddDays(-Next(0, 30)).AddHours(-Next(0, 12))
                };

                if (weak)
                {
                    m.DownloadMbps = Math.Round(Next(2, 10), 1);
                    m.UploadMbps = Math.Round(Next(1, 4), 1);
                    m.LatencyMs = Math.Round(Next(130, 320), 0);
                    m.PacketLossPercent = Math.Round(Next(3, 11), 1);
                    m.SignalStrengthDbm = _rng.Next(-82, -74);
                }
                else if (fair)
                {
                    m.DownloadMbps = Math.Round(Next(15, 35), 1);
                    m.UploadMbps = Math.Round(Next(8, 18), 1);
                    m.LatencyMs = Math.Round(Next(50, 110), 0);
                    m.PacketLossPercent = Math.Round(Next(1, 3), 1);
                    m.SignalStrengthDbm = _rng.Next(-72, -64);
                }
                else
                {
                    m.DownloadMbps = Math.Round(Next(45, 150), 1);
                    m.UploadMbps = Math.Round(Next(20, 80), 1);
                    m.LatencyMs = Math.Round(Next(8, 40), 0);
                    m.PacketLossPercent = Math.Round(Next(0, 0.8), 1);
                    m.SignalStrengthDbm = _rng.Next(-60, -44);
                }

                db.NetworkMeasurements.Add(m);
            }
        }
    }

    // ------------------------------------------------------------------ helpers

    private T Pick<T>(IList<T> items) => items[_rng.Next(items.Count)];
    private double Next(double min, double max) => min + _rng.NextDouble() * (max - min);
    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    private Priority Vary(Priority p)
    {
        var roll = _rng.NextDouble();
        var value = (int)p + (roll < 0.15 ? 1 : roll < 0.30 ? -1 : 0);
        return (Priority)Math.Clamp(value, (int)Priority.Low, (int)Priority.Critical);
    }

    private static void History(Ticket t, TicketStatus? from, TicketStatus to, int? by, string? note, DateTime at) =>
        t.History.Add(new TicketHistory { OldStatus = from, NewStatus = to, ChangedById = by, Note = note, ChangedAt = at });

    private (string Title, string Description) Compose(string category, Location location)
    {
        var (title, description) = Pick(Templates[category]);
        var place = $"{location.Building} {location.Room}";
        return (title.Replace("{loc}", place), description.Replace("{loc}", place));
    }

    private Location PickLocation(string category, List<Location> all)
    {
        switch (category)
        {
            case "Network & Wi-Fi":
                return _rng.NextDouble() < 0.55
                    ? Pick(all.Where(l => WeakZones.Contains((l.Building, l.Floor))).ToList())
                    : Pick(all.Where(l => l.Building is not ("Main Gate" or "Sports Complex")).ToList());
            case "Hostel & Mess":
                return Pick(all.Where(l => l.Building.Contains("Hostel") || l.Building.Contains("Cafeteria")).ToList());
            case "Parking & Gate":
                return Pick(all.Where(l => l.Building is "Main Gate" or "Sports Complex").ToList());
            case "Lift & Elevator":
                return Pick(all.Where(l => l.Building is "Academic Block B" or "Administration Block").ToList());
            default:
                return Pick(all.Where(l => l.Building != "Main Gate").ToList());
        }
    }

    // ------------------------------------------------------------------ text pools

    private static readonly Dictionary<string, (string Title, string Description)[]> Templates = new()
    {
        ["Network & Wi-Fi"] =
        [
            ("Wi-Fi not working in {loc}", "The campus Wi-Fi keeps disconnecting in {loc}. I cannot join online classes or open the portal."),
            ("Very slow internet at {loc}", "Internet speed at {loc} is extremely slow since morning. Pages take minutes to load and video calls drop."),
            ("No LAN connectivity at {loc}", "The wired network port at {loc} has no connectivity. The router light is blinking red and nothing loads.")
        ],
        ["Computers & Projectors"] =
        [
            ("Projector not working in {loc}", "The projector in {loc} shows no display and the lecture could not start."),
            ("Lab computers not booting at {loc}", "Several lab computers at {loc} do not boot and show a black screen."),
            ("Printer jammed near {loc}", "The printer near {loc} is jammed and the keyboard and monitor on the connected PC are unresponsive.")
        ],
        ["Accounts & Software"] =
        [
            ("Cannot log in to student portal", "My ERP login fails with an invalid password error even after reset. Reported from {loc}."),
            ("Email id not created", "My campus email id has not been created and I cannot access the software license for the lab. Seen at {loc}."),
            ("Software license expired in lab", "The software license in the computing lab at {loc} has expired and the application keeps asking for activation.")
        ],
        ["Electrical Fault"] =
        [
            ("Tubelight not working in {loc}", "Two tubelights at {loc} have stopped working and the area is very dark."),
            ("Power socket sparking at {loc}", "A socket at {loc} is sparking and tripping the mcb. This looks like a short circuit risk."),
            ("Fan not working in {loc}", "The ceiling fan at {loc} has stopped working and the switch feels hot.")
        ],
        ["Air Conditioning"] =
        [
            ("AC not cooling in {loc}", "The AC at {loc} is running but not cooling. The room is unbearably hot."),
            ("Air conditioner leaking at {loc}", "The air conditioner at {loc} is dripping onto the desks."),
            ("AC making loud noise at {loc}", "The AC unit at {loc} makes a loud rattling noise and the compressor trips off every few minutes.")
        ],
        ["Lift & Elevator"] =
        [
            ("Lift stuck between floors at {loc}", "The elevator at {loc} stopped between floors with people inside. Urgent."),
            ("Lift door not closing at {loc}", "The lift door at {loc} does not close properly and the elevator keeps beeping."),
            ("Lift not working at {loc}", "The lift is out of order at {loc}; students with injuries cannot reach their classes.")
        ],
        ["Plumbing & Water"] =
        [
            ("Tap leaking in washroom at {loc}", "A tap in the washroom at {loc} is leaking continuously and wasting water."),
            ("Blocked drain at {loc}", "The drain near {loc} is blocked and the pipe is overflowing."),
            ("No drinking water at {loc}", "The water cooler at {loc} has had no water supply since yesterday.")
        ],
        ["Civil & Furniture"] =
        [
            ("Broken bench in {loc}", "Two benches and a desk at {loc} are broken and unsafe to sit on."),
            ("Door lock jammed at {loc}", "The door at {loc} will not lock and the hinge is damaged."),
            ("Ceiling crack at {loc}", "There is a crack in the ceiling at {loc} and plaster is falling.")
        ],
        ["Cleanliness"] =
        [
            ("Garbage not cleared at {loc}", "The dustbin at {loc} is overflowing with garbage and there is a bad smell."),
            ("Washroom is dirty at {loc}", "The washroom near {loc} has not been cleaned for days. Needs cleaning urgently."),
            ("Floor needs cleaning at {loc}", "The floor at {loc} is dirty after the event and needs cleaning.")
        ],
        ["Pest Control"] =
        [
            ("Cockroaches in {loc}", "There are cockroaches near {loc}. Please arrange pest control."),
            ("Mosquito breeding at {loc}", "Stagnant conditions are causing mosquito breeding near {loc}."),
            ("Rats spotted at {loc}", "Rats were spotted in {loc} and they damaged some files.")
        ],
        ["Hostel & Mess"] =
        [
            ("Mess food quality is poor", "The food served in the mess near {loc} was stale and the hostel warden has not responded."),
            ("Hostel laundry machine broken", "The laundry machine at {loc} hostel is out of order for a week."),
            ("Hostel room key issue", "My hostel room key is stuck and the warden asked me to raise a complaint. Room at {loc}.")
        ],
        ["Safety & Security"] =
        [
            ("CCTV camera not working near {loc}", "The CCTV camera near {loc} is not working and security cannot monitor the area."),
            ("Suspicious stranger near {loc}", "A stranger was loitering near {loc} late in the evening. A security patrol is needed."),
            ("Lost laptop bag near {loc}", "I lost my bag near {loc}. Please check the CCTV and inform security.")
        ],
        ["Parking & Gate"] =
        [
            ("Vehicle blocking parking at {loc}", "A vehicle is parked wrongly and blocking the gate and traffic at {loc}."),
            ("Parking area lights off at {loc}", "The parking area near {loc} is dark after sunset."),
            ("Gate pass not working at {loc}", "The gate pass scanner at {loc} is not scanning ID cards, causing a traffic queue.")
        ]
    };

    private static readonly Dictionary<string, string[]> ResolutionNotes = new()
    {
        ["IT"] = ["Restarted the access point and replaced a faulty patch cable; connectivity restored.", "Reinstalled the software and renewed the license.", "Replaced the faulty cable and re-imaged the machine."],
        ["ELEC"] = ["Replaced the faulty tubelight and tightened the connections.", "Replaced the damaged socket and reset the MCB.", "Serviced the unit and replaced the capacitor."],
        ["CIVIL"] = ["Replaced the washer and sealed the leak.", "Cleared the blockage and flushed the line.", "Repaired the hinge and re-fixed the fitting."],
        ["HK"] = ["Area cleaned and the cleaning schedule updated.", "Pest-control treatment completed.", "Garbage cleared and bins replaced."],
        ["HOSTEL"] = ["Warden visited and resolved the issue with the mess contractor.", "Repaired the machine and checked it with the residents.", "Replaced the key and lock."],
        ["SEC"] = ["Camera restarted and recording verified.", "Patrol schedule increased for the area.", "Vehicle removed and a notice issued to the owner."]
    };

    private static readonly string[] StaffComments =
    [
        "Thanks for reporting this. We have inspected the issue and will fix it today.",
        "Our team is on the way to the location now.",
        "We need a spare part for this; it has been requested from the store.",
        "Can you confirm the exact spot where you noticed the problem?"
    ];

    private static readonly string[] StudentReplies =
    [
        "Thank you. It is near the main entrance of the room.",
        "It is still not working, please look at it soon.",
        "I will be available in the room until 4 pm."
    ];

    private static readonly string[] InternalNotes =
    [
        "Parts requested from store, expected tomorrow morning.",
        "Needs ladder and a second person; scheduling with the maintenance team.",
        "Similar issue seen in the neighbouring room last week."
    ];

    private static readonly string[] PositiveFeedback = ["Quick response, thank you!", "Fixed properly.", "Very helpful staff.", "Resolved on the same day."];
    private static readonly string[] NegativeFeedback = ["Took far too long.", "The problem came back.", "Had to follow up several times.", "Not satisfied with the repair."];

    private static readonly string[] WorkOrderDescriptions =
    [
        "Inspect and replace the faulty component on site.",
        "Scheduled repair visit with tools and spare parts.",
        "Replace worn fittings and test after repair.",
        "Full inspection of the affected area and corrective repair."
    ];
}
