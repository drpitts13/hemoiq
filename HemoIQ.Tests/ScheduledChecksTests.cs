using System.Text.Json;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using Microsoft.Data.Sqlite;

namespace HemoIQ.Tests;

/// <summary>Scheduled data-consistency report (#48) and the status-bar expiry alert (#35).</summary>
[Collection("PersistentDatabase")]
public class ScheduledChecksTests
{
    private static void Raw(IsolatedDatabase iso, string sql)
    {
        using var conn = new SqliteConnection($"Data Source={iso.DbPath};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static void DetachedPanelWithGrades(IsolatedDatabase iso)
    {
        var panel = iso.Db.AddPanel("SC Panel", "SC-L", "V", 3, null, false);
        iso.Db.AddSpecimen("SC-1", "serum", null);
        iso.Db.LinkSpecimenPanel("SC-1", panel);
        iso.Db.SaveReaction("SC-1", panel, "1", "0", "0", "2+", "NT");
        Raw(iso, "DELETE FROM specimen_panels WHERE specimen_id = 'SC-1'");
    }

    [Fact]
    public void ScheduledRun_IsRecordedOncePerInterval_WithItsFindingCount()
    {
        using var iso = new IsolatedDatabase();
        DetachedPanelWithGrades(iso);
        var now = DateTime.UtcNow;

        var first = ConsistencyReport.RunIfDue(iso.Db, now);
        Assert.NotNull(first);
        Assert.Single(first!.Findings);
        Assert.Contains("1 finding(s):", first.Text);
        Assert.Contains("SC-1: reactions on detached panel", first.Text);

        // Within the day: not run again.
        Assert.Null(ConsistencyReport.RunIfDue(iso.Db, now.AddHours(23)));
        var entry = Assert.Single(iso.Db.GetAuditEventsByAction(ConsistencyReport.AuditAction));
        using var json = JsonDocument.Parse(entry.AfterJson!);
        Assert.Equal(1, json.RootElement.GetProperty("findings").GetInt32());
        Assert.True(json.RootElement.GetProperty("scheduled").GetBoolean());

        // A day after the recorded run (the audit time is "now", not the simulated time).
        var last = ConsistencyReport.LastRunUtc(iso.Db)!.Value;
        Assert.NotNull(ConsistencyReport.RunIfDue(iso.Db, last.AddHours(24)));
        Assert.Equal(2, iso.Db.GetAuditEventsByAction(ConsistencyReport.AuditAction).Count);
    }

    [Fact]
    public void CleanDatabase_ReportSaysSo_AndTheRunIsStillRecorded()
    {
        using var iso = new IsolatedDatabase();
        var result = ConsistencyReport.RunIfDue(iso.Db, DateTime.UtcNow);
        Assert.NotNull(result);
        Assert.Empty(result!.Findings);
        Assert.Contains("No inconsistencies found.", result.Text);
        Assert.Single(iso.Db.GetAuditEventsByAction(ConsistencyReport.AuditAction));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(-25, true)]
    [InlineData(-23, false)]
    public void IsDue_AfterTheInterval(int? hoursAgo, bool due)
    {
        var now = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
        DateTime? last = hoursAgo is int h ? now.AddHours(h) : null;
        Assert.Equal(due, ConsistencyReport.IsDue(last, now));
    }

    [Fact]
    public void ExpiryAlert_SummarizesLotsReagentsAndDataIssues_FromWorklistItems()
    {
        var items = new List<WorklistItem>
        {
            new() { Kind = WorklistKind.ExpiredPanel, KindLabel = "Expired panel", Title = "Panel A", Detail = "Lot 1 expired", SortOrder = 0 },
            new() { Kind = WorklistKind.ExpiringPanel, KindLabel = "Expiring panel", Title = "Panel B", Detail = "Lot 2", SortOrder = 4 },
            new() { Kind = WorklistKind.ExpiringPanel, KindLabel = "Expiring panel", Title = "Panel C", Detail = "Lot 3", SortOrder = 4 },
            new() { Kind = WorklistKind.DataInconsistency, KindLabel = "Data inconsistency", Title = "X", Detail = "d", SortOrder = 1 },
            new() { Kind = WorklistKind.StaleAnalysis, KindLabel = "Stale", Title = "ignored", Detail = "", SortOrder = 5 },
        };
        var alert = ExpiryAlerts.Summarize(items, 14);
        Assert.Equal("⚠ 1 expired lot · 2 lots expiring ≤14d · 1 data issue", alert.Text);
        Assert.True(alert.Urgent);
        Assert.StartsWith("Expired panel: Panel A", alert.Detail);
        Assert.DoesNotContain("ignored", alert.Detail);
    }

    [Fact]
    public void ExpiryAlert_IsEmpty_WhenNothingIsExpiring()
    {
        var alert = ExpiryAlerts.Summarize(new[] { new WorklistItem { Kind = WorklistKind.IncompleteReactions } }, 14);
        Assert.False(alert.Any);
        Assert.Equal("", alert.Detail);
    }

    [Fact]
    public void ExpiryAlert_ReadsRealWorklistItems_ForAnExpiringLot()
    {
        using var iso = new IsolatedDatabase();
        var soon = DateTime.Today.AddDays(5).ToString("yyyy-MM-dd");
        iso.Db.AddPanel("Soon Panel", "SOON-1", "V", 3, soon, false, isActive: true);
        var alert = ExpiryAlerts.Summarize(iso.Db.GetWorklistItems(14), 14);
        Assert.Equal(1, alert.ExpiringPanels);
        Assert.Contains("1 lot expiring ≤14d", alert.Text);
        Assert.False(alert.Urgent);
    }
}
