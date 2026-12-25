using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.ViewModels;

namespace HemoIQ.Tests;

/// <summary>The Home dashboard (#34): counts, periods, alerts and the user's recent specimens.</summary>
public class HomeDashboardTests
{
    [Theory]
    [InlineData("2026-12-21", "2026-12-21")] // Monday
    [InlineData("2026-12-24", "2026-12-21")] // Thursday
    [InlineData("2026-12-27", "2026-12-21")] // Sunday
    public void WeekStart_IsMonday(string day, string monday) =>
        Assert.Equal(DateTime.Parse(monday, System.Globalization.CultureInfo.InvariantCulture),
            HomeDashboard.WeekStart(DateTime.Parse(day, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Period_CountsStartedConfirmedAndAwaitingReview_LeavingOutCancelled()
    {
        var specimens = new[]
        {
            new Specimen { AccessionNumber = "H1", ReceivedAt = "2026-12-24", CreatedDate = "2026-12-01" },
            new Specimen { AccessionNumber = "H2", CreatedDate = "2026-12-24 08:00" }, // no received date: created
            new Specimen { AccessionNumber = "H3", CreatedDate = "2026-12-20", FinalAntibodies = "anti-K", IdentifiedAt = "2026-12-24 09:00" },
            new Specimen { AccessionNumber = "H4", CreatedDate = "2026-12-20", FinalAntibodies = "anti-E", IdentifiedAt = "2026-12-23 09:00", ReviewedBy = "SUP" },
            new Specimen { AccessionNumber = "H5", ReceivedAt = "2026-12-24", CreatedDate = "2026-12-24", CancelledAt = "2026-12-24" },
        };
        var today = new DateTime(2026, 12, 24);
        var day = HomeDashboard.Period("Today", specimens, today, today, reviewRequired: true);
        Assert.Equal(("Today", 2, 1, 1), (day.Label, day.Started, day.Confirmed, day.AwaitingReview));

        var week = HomeDashboard.Period("This week", specimens, HomeDashboard.WeekStart(today), today, reviewRequired: true);
        Assert.Equal(2, week.Started); // H3 and H4 were created on the 20th, the Sunday before
        Assert.Equal(2, week.Confirmed);
        Assert.Equal(1, week.AwaitingReview); // H4 is reviewed

        Assert.Equal(0, HomeDashboard.Period("Today", specimens, today, today, reviewRequired: false).AwaitingReview);
    }

    [Fact]
    public void Categories_CountEachWorklistCategory()
    {
        var items = new List<WorklistItem>
        {
            new() { Kind = WorklistKind.IncompleteReactions },
            new() { Kind = WorklistKind.IncompleteReactions },
            new() { Kind = WorklistKind.ExpiredPanel },
            new() { Kind = WorklistKind.DataInconsistency },
        };
        var cards = HomeDashboard.Categories(items);
        Assert.Equal(LabSettings.WorklistCategories, cards.Select(c => c.Category));
        Assert.Equal(2, cards.Single(c => c.Category == "Incomplete").Count);
        Assert.Equal(1, cards.Single(c => c.Category == "Expired").Count);
        Assert.Equal(1, cards.Single(c => c.Category == "Review").Count);
        Assert.Equal(0, cards.Single(c => c.Category == "Stale").Count);
    }

    [Fact]
    public void Alerts_NameExpiredLotsDataIssuesAndTheLastConsistencyCheck()
    {
        var items = new List<WorklistItem>
        {
            new() { Kind = WorklistKind.ExpiredPanel },
            new() { Kind = WorklistKind.ExpiringPanel },
            new() { Kind = WorklistKind.ExpiringPanel },
            new() { Kind = WorklistKind.DataInconsistency },
        };
        var now = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
        var alerts = HomeDashboard.Alerts(items, 14, now.AddHours(-30), now);

        var expired = Assert.Single(alerts, a => a.Text.Contains("expired", StringComparison.Ordinal) && a.Text.Contains("lot", StringComparison.Ordinal));
        Assert.True(expired.Urgent);
        Assert.Equal("Expired", expired.Category);
        var expiring = Assert.Single(alerts, a => a.Text.StartsWith("2 panel lot(s) expire within 14", StringComparison.Ordinal));
        Assert.False(expiring.Urgent);
        Assert.Contains(alerts, a => a.Text.StartsWith("1 data consistency finding", StringComparison.Ordinal) && a.Urgent);
        var check = Assert.Single(alerts, a => a.Text.StartsWith("Data consistency check last ran", StringComparison.Ordinal));
        Assert.Contains("overdue", check.Text);
        Assert.Null(check.Category);

        var never = HomeDashboard.Alerts(Array.Empty<WorklistItem>(), 14, null, now);
        Assert.Contains("has not run yet", Assert.Single(never).Text);
        var recent = HomeDashboard.Alerts(Array.Empty<WorklistItem>(), 14, now.AddHours(-2), now);
        Assert.DoesNotContain("overdue", Assert.Single(recent).Text);
    }

    [Fact]
    public void RecentSpecimens_AreThisLoginsNewestFirst_AndSkipDeletedOnes()
    {
        using var iso = new IsolatedDatabase();
        iso.As("alice", () =>
        {
            iso.Db.AddSpecimen("REC-1", "serum", null);
            iso.Db.AddSpecimen("REC-2", "serum", null);
        });
        iso.As("bob", () => iso.Db.AddSpecimen("REC-3", "serum", null));
        iso.As("alice", () => iso.Db.UpdateSpecimenMrn("REC-1", "M-1")); // REC-1 is now alice's newest

        Assert.Equal(new[] { "REC-1", "REC-2" }, iso.Db.GetRecentSpecimensForOperator("alice"));
        Assert.Equal(new[] { "REC-3" }, iso.Db.GetRecentSpecimensForOperator("bob"));
        Assert.Empty(iso.Db.GetRecentSpecimensForOperator(""));
        Assert.Single(iso.Db.GetRecentSpecimensForOperator("alice", 1));

        var snapshot = HomeDashboard.Compute(iso.Db, Array.Empty<WorklistItem>(), LabSettings.CreateDefault(), DateTime.Now, "alice");
        Assert.Equal(new[] { "REC-1", "REC-2" }, snapshot.RecentSpecimens.Select(r => r.Accession));
        Assert.All(snapshot.RecentSpecimens, r => Assert.False(string.IsNullOrWhiteSpace(r.Status)));
        Assert.Equal(3, snapshot.OpenInvestigations);
        Assert.Equal("alice", snapshot.Login);
    }

    [Fact]
    public void MainTabs_MatchTheMainWindowTabOrder_WithHomeLast()
    {
        Assert.Equal(MainTabs.Count, MainTabs.Headers.Count);
        Assert.Equal("Home", MainTabs.Headers[MainTabs.Home]);
        Assert.Equal(MainTabs.Count - 1, MainTabs.Home);
        Assert.Equal("Worklist", MainTabs.Headers[MainTabs.Worklist]);
        Assert.Equal("Rules", MainTabs.Headers[MainTabs.Rules]);
        Assert.True(LabSettings.CreateDefault().OpenHomeOnStartup);
    }
}
