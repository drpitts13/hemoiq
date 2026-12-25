using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Services.Analysis;
using HemoIQ.Tests.Infrastructure;
using Microsoft.Data.Sqlite;

namespace HemoIQ.Tests;

/// <summary>Item 30: the rule sandbox runs proposed rules against past cases without saving anything.</summary>
public class RuleSandboxTests
{
    /// <summary>Three Fy(a+b+) cells, all nonreactive: anti-Fya can be ruled out only if heterozygous cells count.</summary>
    private static void SeedHeterozygousFya(IsolatedDatabase iso, string acc, string? finalId = null)
    {
        iso.Db.AddSpecimen(acc, "serum", null);
        var panel = iso.Db.AddPanel("SB " + acc, "SB-" + acc, "V", 3, null, false, startTypedNegative: true);
        foreach (var cell in iso.Db.GetPanelCells(panel))
        {
            iso.Db.UpdatePanelCellAntigen(cell.Id, "Fya", "+");
            iso.Db.UpdatePanelCellAntigen(cell.Id, "Fyb", "+");
            iso.Db.UpdatePanelCellAntigen(cell.Id, "k", "+");
        }
        iso.Db.LinkSpecimenPanel(acc, panel);
        foreach (var n in new[] { "1", "2", "3" })
            iso.Db.SaveReaction(acc, panel, n, "0", "0", "0", "0");
        if (finalId != null)
            iso.Db.SetSpecimenFinalCall(acc, finalId, null, "TE");
    }

    private static readonly string[] Tables =
        { "specimen_antibodies", "specimen_ruleouts", "analysis_snapshots", "rules", "specimens", "audit_events" };

    private static Dictionary<string, long> Counts(string dbPath)
    {
        using var conn = new SqliteConnection($"Data Source={dbPath};Pooling=False");
        conn.Open();
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var t in Tables)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM {t}";
            counts[t] = (long)cmd.ExecuteScalar()!;
        }
        return counts;
    }

    private static List<Rule> HeterozygousFyaAllowed() => new()
    {
        new Rule { Name = "Fya heterozygous", Antibody = "anti-Fya", HeterozygousOk = true, MinRuleoutCount = 1 },
    };

    [Fact]
    public void ChangedRule_GivesTheExpectedDifference()
    {
        using var iso = new IsolatedDatabase();
        SeedHeterozygousFya(iso, "SB-1", finalId: "anti-Fya");

        var run = RuleSandbox.Run(iso.Db, new[] { "SB-1" }, HeterozygousFyaAllowed(), "1 listed specimen(s)");

        var c = Assert.Single(run.Cases);
        Assert.DoesNotContain("anti-Fya", c.CurrentRuledOut);
        Assert.Contains("anti-Fya", c.ProposedRuledOut);
        Assert.Equal(new[] { "anti-Fya" }, c.NewlyRuledOut);
        Assert.Empty(c.NoLongerRuledOut);
        // Fyb stays excluded from heterozygous rule-out: the proposed rule names anti-Fya only.
        Assert.DoesNotContain("anti-Fyb", c.ProposedRuledOut);
        Assert.True(c.Changed);
        Assert.True(c.RulesOutFinalId);
        Assert.Contains("newly ruled out anti-Fya", c.ChangeSummary);
        Assert.Equal(1, run.CasesChanged);
        Assert.Equal(1, run.NewlyRuledOutCount);
        Assert.Equal(1, run.FinalIdRuledOut);
        Assert.Contains("nothing was saved", run.Summary);
    }

    [Fact]
    public void SameRules_ChangeNothing()
    {
        using var iso = new IsolatedDatabase();
        SeedHeterozygousFya(iso, "SB-2");
        var run = RuleSandbox.Run(iso.Db, new[] { "SB-2" }, iso.Db.GetAllRules(), "same");
        Assert.False(Assert.Single(run.Cases).Changed);
        Assert.Null(run.Cases[0].CurrentAgreesWithFinal);
    }

    [Fact]
    public void Sandbox_WritesNothingButOneAuditEntry()
    {
        using var iso = new IsolatedDatabase();
        SeedHeterozygousFya(iso, "SB-3");
        SeedHeterozygousFya(iso, "SB-4");
        iso.Analyzer.AnalyzeSpecimen("SB-3", updateDb: true);
        var rulesBefore = iso.Db.GetAllRules().Count;
        var before = Counts(iso.DbPath);
        var snapshotsBefore = iso.Db.GetAnalysisSnapshots("SB-3").Count;

        var run = RuleSandbox.Run(iso.Db, new[] { "SB-3", "SB-4" }, HeterozygousFyaAllowed(), "2 listed specimen(s)");
        Assert.Equal(2, run.Cases.Count);

        var after = Counts(iso.DbPath);
        foreach (var t in Tables.Where(t => t != "audit_events"))
            Assert.Equal(before[t], after[t]);
        Assert.Equal(before["audit_events"] + 1, after["audit_events"]);
        Assert.Equal(rulesBefore, iso.Db.GetAllRules().Count);
        Assert.Equal(snapshotsBefore, iso.Db.GetAnalysisSnapshots("SB-3").Count);
        Assert.Empty(iso.Db.GetAnalysisSnapshots("SB-4"));
        var audit = Assert.Single(iso.Db.GetAuditEventsByAction("rule_sandbox_run"));
        Assert.Contains("\"cases\":2", audit.AfterJson);
        Assert.Contains("\"newlyRuledOut\":2", audit.AfterJson);
        Assert.Contains("2 listed specimen(s)", audit.AfterJson);
        // The stored analysis still reflects the current rules.
        Assert.DoesNotContain("anti-Fya", iso.Analyzer.AnalyzeSpecimen("SB-3", updateDb: false).RuledOut.Keys);
    }

    [Fact]
    public void Sandbox_RequiresConfigureRules()
    {
        using var iso = new IsolatedDatabase();
        SeedHeterozygousFya(iso, "SB-5");
        iso.As("adm", () =>
        {
            iso.Db.SaveUser(new AppUser { Login = "adm", Initials = "AD", Name = "Admin", Role = UserRole.Administrator });
            iso.Db.SaveUser(new AppUser { Login = "tech", Initials = "TE", Name = "Tech", Role = UserRole.Technologist });
        });
        Assert.Throws<UnauthorizedAccessException>(() =>
            iso.As("tech", () => RuleSandbox.Run(iso.Db, new[] { "SB-5" }, HeterozygousFyaAllowed(), "x")));
        Assert.Empty(iso.Db.GetAuditEventsByAction("rule_sandbox_run"));
    }

    [Fact]
    public void InvalidProposedRules_AreRefused()
    {
        using var iso = new IsolatedDatabase();
        SeedHeterozygousFya(iso, "SB-6");
        var bad = new List<Rule> { new() { Name = "bad", Antibody = "anti-Xyz", MinRuleoutCount = 1 } };
        Assert.Throws<ArgumentException>(() => RuleSandbox.Run(iso.Db, new[] { "SB-6" }, bad, "x"));
        Assert.Throws<ArgumentException>(() => RuleSandbox.Run(iso.Db, Array.Empty<string>(), HeterozygousFyaAllowed(), "x"));
    }

    [Fact]
    public void DateRange_SelectsSpecimensCreatedInRange()
    {
        using var iso = new IsolatedDatabase();
        SeedHeterozygousFya(iso, "SB-7");
        Assert.Equal(new[] { "SB-7" }, RuleSandbox.SpecimensInRange(iso.Db, DateTime.Today.AddDays(-1), DateTime.Today.AddDays(1)));
        Assert.Empty(RuleSandbox.SpecimensInRange(iso.Db, DateTime.Today.AddDays(-30), DateTime.Today.AddDays(-10)));
    }
}
