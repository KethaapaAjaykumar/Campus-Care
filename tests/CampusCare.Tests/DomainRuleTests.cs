using CampusCare.Application.Common;
using CampusCare.Domain;
using CampusCare.Domain.Entities;
using CampusCare.Domain.Enums;
using Xunit;

namespace CampusCare.Tests;

public class TicketWorkflowTests
{
    [Theory]
    [InlineData(TicketStatus.Submitted, TicketStatus.Closed)]
    [InlineData(TicketStatus.Submitted, TicketStatus.Resolved)]
    [InlineData(TicketStatus.Assigned, TicketStatus.Closed)]
    [InlineData(TicketStatus.Closed, TicketStatus.InProgress)]
    [InlineData(TicketStatus.Rejected, TicketStatus.Assigned)]
    public void Arbitrary_jumps_are_rejected(TicketStatus from, TicketStatus to)
        => Assert.False(TicketWorkflow.IsAllowed(from, to));

    [Theory]
    [InlineData(TicketStatus.Submitted, TicketStatus.Assigned)]
    [InlineData(TicketStatus.Assigned, TicketStatus.InProgress)]
    [InlineData(TicketStatus.InProgress, TicketStatus.Resolved)]
    [InlineData(TicketStatus.Resolved, TicketStatus.Closed)]
    [InlineData(TicketStatus.Resolved, TicketStatus.Reopened)]
    public void Normal_lifecycle_is_allowed(TicketStatus from, TicketStatus to)
        => Assert.True(TicketWorkflow.IsAllowed(from, to));

    [Fact]
    public void Student_can_only_close_or_reopen_a_resolved_ticket()
    {
        Assert.True(TicketWorkflow.CanRoleTransition(Roles.Student, TicketStatus.Resolved, TicketStatus.Closed));
        Assert.True(TicketWorkflow.CanRoleTransition(Roles.Student, TicketStatus.Resolved, TicketStatus.Reopened));
        Assert.False(TicketWorkflow.CanRoleTransition(Roles.Student, TicketStatus.Assigned, TicketStatus.InProgress));
        Assert.False(TicketWorkflow.CanRoleTransition(Roles.Student, TicketStatus.Submitted, TicketStatus.Closed));
    }

    [Fact]
    public void Staff_cannot_reject_or_close()
    {
        Assert.True(TicketWorkflow.CanRoleTransition(Roles.Staff, TicketStatus.InProgress, TicketStatus.Resolved));
        Assert.False(TicketWorkflow.CanRoleTransition(Roles.Staff, TicketStatus.Assigned, TicketStatus.Rejected));
        Assert.False(TicketWorkflow.CanRoleTransition(Roles.Staff, TicketStatus.Resolved, TicketStatus.Closed));
    }

    [Fact]
    public void Closed_and_rejected_are_terminal()
    {
        Assert.Empty(TicketWorkflow.NextStatuses(TicketStatus.Closed));
        Assert.Empty(TicketWorkflow.NextStatuses(TicketStatus.Rejected));
    }
}

public class SlaCalculatorTests
{
    private static SlaCalculator Calc() => new(new SlaOptions { WorkStartHour = 9, WorkEndHour = 17, UtcOffsetMinutes = 0 });

    [Fact]
    public void Wall_clock_sla_just_adds_minutes()
    {
        var start = new DateTime(2026, 3, 2, 10, 0, 0, DateTimeKind.Utc);
        Assert.Equal(start.AddHours(8), Calc().AddMinutes(start, 480, businessHours: false));
    }

    [Fact]
    public void Business_hours_within_the_same_day()
    {
        var start = new DateTime(2026, 3, 2, 10, 0, 0, DateTimeKind.Utc); // Monday
        Assert.Equal(new DateTime(2026, 3, 2, 12, 0, 0, DateTimeKind.Utc), Calc().AddMinutes(start, 120, true));
    }

    [Fact]
    public void Business_hours_roll_over_to_the_next_working_day()
    {
        var start = new DateTime(2026, 3, 2, 16, 0, 0, DateTimeKind.Utc); // Monday 16:00, 1h left today
        // 3 working hours: 1h Monday + 2h Tuesday morning -> Tuesday 11:00
        Assert.Equal(new DateTime(2026, 3, 3, 11, 0, 0, DateTimeKind.Utc), Calc().AddMinutes(start, 180, true));
    }

    [Fact]
    public void Business_hours_skip_sunday()
    {
        var start = new DateTime(2026, 3, 7, 16, 0, 0, DateTimeKind.Utc); // Saturday 16:00
        // 1h Saturday + 1h Monday morning -> Monday 10:00
        Assert.Equal(new DateTime(2026, 3, 9, 10, 0, 0, DateTimeKind.Utc), Calc().AddMinutes(start, 120, true));
    }

    [Fact]
    public void Business_hours_skip_configured_holidays()
    {
        var calc = new SlaCalculator(new SlaOptions { UtcOffsetMinutes = 0, Holidays = { "2026-03-03" } });
        var start = new DateTime(2026, 3, 2, 16, 0, 0, DateTimeKind.Utc);
        // 1h Monday, Tuesday is a holiday, 2h Wednesday morning -> Wednesday 11:00
        Assert.Equal(new DateTime(2026, 3, 4, 11, 0, 0, DateTimeKind.Utc), calc.AddMinutes(start, 180, true));
    }
}

public class SimilarityAndNetworkTests
{
    [Fact]
    public void Similar_wifi_complaints_score_high()
    {
        var s = TextSimilarity.Jaccard("Wi-Fi not working in Block A", "Wifi is not working Block A library");
        Assert.True(s >= 0.5, $"similarity was {s}");
    }

    [Fact]
    public void Unrelated_complaints_score_low()
        => Assert.True(TextSimilarity.Jaccard("Wi-Fi not working", "Water leakage in bathroom") < 0.2);

    [Fact]
    public void Fast_low_latency_network_is_good()
    {
        var score = NetworkScore.Compute(80, 15, 0);
        Assert.Equal("Good", NetworkScore.Classify(score));
    }

    [Fact]
    public void Slow_lossy_network_is_weak()
    {
        var score = NetworkScore.Compute(3, 220, 8);
        Assert.Equal("Weak", NetworkScore.Classify(score));
    }
}

public class TicketModelTests
{
    [Fact]
    public void Sla_percent_is_paused_while_on_hold()
    {
        var created = new DateTime(2026, 3, 2, 9, 0, 0, DateTimeKind.Utc);
        var t = new Ticket
        {
            SlaStartedAt = created,
            ResolutionDueAt = created.AddHours(10),
            Status = TicketStatus.OnHold,
            HoldStartedAt = created.AddHours(5)
        };
        Assert.Equal(50, t.SlaPercentConsumed(created.AddHours(9)), 1);
    }
}
