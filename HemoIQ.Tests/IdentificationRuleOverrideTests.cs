using System.Text.Json;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>
/// Round 3 #31: the identification rule can be overridden for one analysis (N, the method or both), with a
/// reason, audited, saved with the specimen, applied to the run's copy of the settings, recorded on the
/// result, the report and the rule trace, and never written back to the lab-wide Preferences.
/// </summary>
public class IdentificationRuleOverrideTests
{
    /// <summary>
    /// Four cells: E+ on 1 and 2 (reactive), E- on 3 and 4 (nonreactive). Anti-E has 2 + 2 cells, so it meets
    /// a 1 + 1 or 2 + 2 rule but not 3 + 3, and Fisher p (1/6) is above 0.05.
    /// </summary>
    private static void Seed(IsolatedDatabase iso, string accession)
    {
        iso.Db.AddSpecimen(accession, "serum", null);
        var panelId = iso.Db.AddPanel("Override panel " + accession, "L1", "V", 4, null, false);
        iso.Db.LinkSpecimenPanel(accession, panelId);
        var cells = iso.Db.GetPanelCells(panelId);
        foreach (var (cell, value) in cells.Zip(new[] { "+", "+", "-", "-" }))
        {
            iso.Db.UpdatePanelCellAntigen(cell.Id, "E", value);
            iso.Db.UpdatePanelCellAntigen(cell.Id, "K", "+");
            iso.Db.UpdatePanelCellAntigen(cell.Id, "k", "-");
        }
        iso.Db.SaveReaction(accession, panelId, "1", "0", "0", "3+", "NT");
        iso.Db.SaveReaction(accession, panelId, "2", "0", "0", "3+", "NT");
        iso.Db.SaveReaction(accession, panelId, "3", "0", "0", "0", "2+");
        iso.Db.SaveReaction(accession, panelId, "4", "0", "0", "0", "2+");
    }

    private static LabSettings Lab(int n = 3, string mode = LabSettings.RuleModeEither)
    {
        var s = LabSettings.CreateDefault();
        s.IdentificationCellCount = n;
        s.IdentificationRuleMode = mode;
        return s;
    }

    private static bool AntiEMeetsRule(AnalysisResult r) =>
        r.SuspectedStatistics.TryGetValue("anti-E", out var st) && st.MeetsIdentificationRule;

    [Fact]
    public void Validate_NeedsAReason_AValidCountOrMethod_AndAtLeastOne()
    {
        Assert.Throws<ReasonRequiredException>(() => IdentificationRuleOverrides.Validate(1, null, "  "));
        Assert.Throws<ReasonRequiredException>(() => IdentificationRuleOverrides.Validate(1, null, null));
        Assert.Throws<InvalidOperationException>(() => IdentificationRuleOverrides.Validate(0, null, "why"));
        Assert.Throws<InvalidOperationException>(() => IdentificationRuleOverrides.Validate(4, null, "why"));
        Assert.Throws<InvalidOperationException>(() => IdentificationRuleOverrides.Validate(null, "bogus", "why"));
        Assert.Throws<InvalidOperationException>(() => IdentificationRuleOverrides.Validate(null, null, "why"));
        Assert.Throws<InvalidOperationException>(() => IdentificationRuleOverrides.Validate(1, null, new string('x', 501)));
        Assert.Equal((1, (string?)null, "why"), IdentificationRuleOverrides.Validate(1, " ", " why "));
        Assert.Equal(((int?)null, "Fisher", "r"), IdentificationRuleOverrides.Validate(null, "Fisher", "r"));
    }

    [Theory]
    [InlineData(1, null, 1, "Either", "1 + 1 or Fisher p ≤ 0.05")]
    [InlineData(null, "3+3", 3, "3+3", "3 + 3")]
    [InlineData(2, "Fisher", 2, "Fisher", "Fisher p ≤ 0.05")]
    [InlineData(3, "3+3", 3, "3+3", "3 + 3")]
    public void Apply_ChangesOnlyACopy_AndOnlyTheTwoValues(int? n, string? mode, int expectedN, string expectedMode, string text)
    {
        var lab = Lab();
        lab.ProbabilityThreshold = 0.42;
        var used = IdentificationRuleOverrides.Apply(lab, new IdentificationRuleOverride { CellCount = n, RuleMode = mode, Reason = "r" });
        Assert.NotSame(lab, used);
        Assert.Equal(3, lab.IdentificationCellCount);
        Assert.Equal(LabSettings.RuleModeEither, lab.IdentificationRuleMode);
        Assert.Equal(expectedN, used.IdentificationCellCount);
        Assert.Equal(expectedMode, used.IdentificationRuleMode);
        Assert.Equal(0.42, used.ProbabilityThreshold);
        Assert.Equal(text, IdentificationRuleOverrides.RuleText(used));
    }

    [Fact]
    public void SetAndClear_AreSaved_Audited_AndNeedReasons()
    {
        using var iso = new IsolatedDatabase();
        Seed(iso, "OV-1");
        Assert.Null(iso.Db.GetIdentificationRuleOverride("OV-1"));
        Assert.Throws<ReasonRequiredException>(() => iso.Db.SetIdentificationRuleOverride("OV-1", 1, null, ""));
        Assert.Null(iso.Db.GetIdentificationRuleOverride("OV-1"));

        iso.Db.SetIdentificationRuleOverride("OV-1", 1, null, "Rare antigen, only one antigen-negative cell available");
        var saved = iso.Db.GetIdentificationRuleOverride("OV-1")!;
        Assert.Equal(1, saved.CellCount);
        Assert.Null(saved.RuleMode);
        Assert.Equal("Rare antigen, only one antigen-negative cell available", saved.Reason);
        Assert.Equal(iso.Session.CurrentLogin, saved.SetBy);
        Assert.False(string.IsNullOrEmpty(saved.SetAt));
        Assert.Single(iso.Db.GetAllIdentificationRuleOverrides());
        var set = Assert.Single(iso.Db.GetAuditEventsByAction(IdentificationRuleOverrides.SetAction));
        Assert.Equal("OV-1", set.EntityId);
        Assert.Equal("Rare antigen, only one antigen-negative cell available", set.Reason);
        Assert.Contains("\"cellCount\":1", set.AfterJson);

        // The same values and reason again write nothing.
        iso.Db.SetIdentificationRuleOverride("OV-1", 1, null, "Rare antigen, only one antigen-negative cell available");
        Assert.Single(iso.Db.GetAuditEventsByAction(IdentificationRuleOverrides.SetAction));

        Assert.Throws<ReasonRequiredException>(() => iso.Db.ClearIdentificationRuleOverride("OV-1", " "));
        iso.Db.ClearIdentificationRuleOverride("OV-1", "More cells tested");
        Assert.Null(iso.Db.GetIdentificationRuleOverride("OV-1"));
        var clear = Assert.Single(iso.Db.GetAuditEventsByAction(IdentificationRuleOverrides.ClearAction));
        Assert.Equal("More cells tested", clear.Reason);
        Assert.Contains("Rare antigen", clear.BeforeJson);
        Assert.NotNull(iso.Db.IdentificationRuleOverrideChangedAt("OV-1"));
        Assert.True(iso.Db.GetIdentificationRuleOverrideChangeTimes().ContainsKey("OV-1"));
    }

    [Fact]
    public void Analysis_UsesTheOverride_RecordsIt_AndLeavesTheLabSettingsAlone()
    {
        using var iso = new IsolatedDatabase();
        Seed(iso, "OV-2");
        var lab = Lab(n: 3);

        var before = iso.Analyzer.AnalyzeSpecimen("OV-2", updateDb: false, lab);
        Assert.False(AntiEMeetsRule(before));
        Assert.False(before.IdentificationRuleOverridden);
        Assert.Equal("3 + 3 or Fisher p ≤ 0.05", before.IdentificationRuleUsed);
        Assert.Equal("Identification rule: 3 + 3 or Fisher p ≤ 0.05 (lab default).", IdentificationRuleOverrides.Banner(before));

        iso.Db.SetIdentificationRuleOverride("OV-2", 1, LabSettings.RuleModeCells, "Only one E- cell in stock");
        var after = iso.Analyzer.AnalyzeSpecimen("OV-2", updateDb: false, lab);
        Assert.True(AntiEMeetsRule(after));
        Assert.Equal("Meets 1 + 1", after.SuspectedStatistics["anti-E"].IdentificationStatus);
        Assert.True(after.IdentificationRuleOverridden);
        Assert.Equal("1 + 1", after.IdentificationRuleUsed);
        Assert.Equal(1, after.IdentificationRuleCellCount);
        Assert.Equal(LabSettings.RuleModeCells, after.IdentificationRuleMethod);
        Assert.Equal("3 + 3 or Fisher p ≤ 0.05", after.LabIdentificationRule);
        Assert.Equal("Only one E- cell in stock", after.IdentificationRuleOverride!.Reason);
        Assert.Equal(1, after.SettingsUsed!.IdentificationCellCount);
        Assert.StartsWith("Identification rule for this analysis: 1 + 1, overridden by ", IdentificationRuleOverrides.Banner(after));
        Assert.EndsWith(": Only one E- cell in stock. Lab default: 3 + 3 or Fisher p ≤ 0.05.", IdentificationRuleOverrides.Banner(after));
        Assert.Contains("identification rule is 1 + 1", after.RuleConfigurationNote);
        Assert.Contains("was set for this analysis only by", after.RuleConfigurationNote);

        // The lab-wide settings object passed in is untouched.
        Assert.Equal(3, lab.IdentificationCellCount);
        Assert.Equal(LabSettings.RuleModeEither, lab.IdentificationRuleMode);

        iso.Db.ClearIdentificationRuleOverride("OV-2", "Back to the lab rule");
        var cleared = iso.Analyzer.AnalyzeSpecimen("OV-2", updateDb: false, lab);
        Assert.False(AntiEMeetsRule(cleared));
        Assert.False(cleared.IdentificationRuleOverridden);
    }

    [Fact]
    public void LabRuleOfOnePlusOne_IsReported_AsTheRuleInForce()
    {
        using var iso = new IsolatedDatabase();
        Seed(iso, "OV-N1");
        var r = iso.Analyzer.AnalyzeSpecimen("OV-N1", updateDb: false, Lab(n: 1, mode: LabSettings.RuleModeCells));
        Assert.True(AntiEMeetsRule(r));
        Assert.Equal("1 + 1", r.IdentificationRuleUsed);
        Assert.False(r.IdentificationRuleOverridden);
        // An override back to the stricter 3 + 3 takes the identification away for this analysis.
        iso.Db.SetIdentificationRuleOverride("OV-N1", 3, null, "Supervisor wants the full rule");
        var strict = iso.Analyzer.AnalyzeSpecimen("OV-N1", updateDb: false, Lab(n: 1, mode: LabSettings.RuleModeCells));
        Assert.False(AntiEMeetsRule(strict));
        Assert.Equal("3 + 3", strict.IdentificationRuleUsed);
        Assert.Equal("1 + 1", strict.LabIdentificationRule);
    }

    [Fact]
    public void StoredSnapshot_AndRuleTrace_RecordTheOverride_AndChangesMakeTheAnalysisStale()
    {
        using var iso = new IsolatedDatabase();
        Seed(iso, "OV-3");
        iso.Analyzer.AnalyzeSpecimen("OV-3");
        Assert.Null(iso.Db.AnalysisStaleText("OV-3"));

        iso.Db.SetIdentificationRuleOverride("OV-3", 2, null, "Two cells only");
        var stale = iso.Db.AnalysisStaleText("OV-3");
        Assert.NotNull(stale);
        Assert.DoesNotContain("Reactions changed", stale);
        Assert.True(iso.Db.IsSpecimenAnalysisStale("OV-3"));

        var result = iso.Analyzer.AnalyzeSpecimen("OV-3");
        Assert.True(AntiEMeetsRule(result));
        Assert.Null(iso.Db.AnalysisStaleText("OV-3"));
        Assert.False(iso.Db.IsSpecimenAnalysisStale("OV-3"));
        var snap = iso.Db.GetLatestAnalysisSnapshot("OV-3")!;
        Assert.Contains("\"IdentificationCellCount\":2", snap.SettingsJson);
        using (var trace = JsonDocument.Parse(snap.RulesJson!))
        {
            var o = trace.RootElement.GetProperty("IdentificationRuleOverride");
            Assert.Equal(2, o.GetProperty("CellCount").GetInt32());
            Assert.Equal("Two cells only", o.GetProperty("Reason").GetString());
            Assert.Equal(2, trace.RootElement.GetProperty("IdentificationCellCount").GetInt32());
        }
        // The Worklist does not list the analysis as stale: it was run with its own rule.
        Assert.DoesNotContain(iso.Db.GetWorklistItems(), i => i.AccessionNumber == "OV-3" && i.Kind == WorklistKind.StaleAnalysis);

        iso.Db.ClearIdentificationRuleOverride("OV-3", "Back to the lab rule");
        Assert.NotNull(iso.Db.AnalysisStaleText("OV-3"));
        Assert.Contains(iso.Db.GetWorklistItems(), i => i.AccessionNumber == "OV-3" && i.Kind == WorklistKind.StaleAnalysis);
    }

    [Fact]
    public void Report_StatesTheRuleInForce_WhoOverrodeIt_AndWhy()
    {
        using var iso = new IsolatedDatabase();
        Seed(iso, "OV-4");
        iso.Db.SetIdentificationRuleOverride("OV-4", 1, null, "Neonatal sample, limited volume");
        iso.Analyzer.AnalyzeSpecimen("OV-4");
        var text = iso.Reports.GeneratePreviewText(ReportType.ClinicalIdentification, "OV-4");
        Assert.Contains("Identification rule for this analysis: 1 + 1", text);
        Assert.Contains("Neonatal sample, limited volume", text);
        Assert.Contains("Meets 1 + 1", text);
    }

    [Fact]
    public void ConfirmedIdentification_LocksTheRule_UntilTheConfirmationIsCleared()
    {
        using var iso = new IsolatedDatabase();
        Seed(iso, "OV-5");
        iso.Analyzer.AnalyzeSpecimen("OV-5");
        iso.Db.SetSpecimenFinalCall("OV-5", "anti-E", null, "TE");
        Assert.Throws<RecordLockedException>(() => iso.Db.SetIdentificationRuleOverride("OV-5", 1, null, "late change"));
        Assert.Null(iso.Db.GetIdentificationRuleOverride("OV-5"));
        iso.Db.ClearSpecimenFinalCall("OV-5", "Amend: rule to be reviewed");
        iso.Db.SetIdentificationRuleOverride("OV-5", 1, null, "late change");
        Assert.NotNull(iso.Db.GetIdentificationRuleOverride("OV-5"));
        iso.Db.SetSpecimenFinalCall("OV-5", "anti-E", null, "TE");
        Assert.Throws<RecordLockedException>(() => iso.Db.ClearIdentificationRuleOverride("OV-5", "undo"));
    }

    [Fact]
    public void ViewOnlyUser_CannotChangeTheRule()
    {
        using var iso = new IsolatedDatabase();
        Seed(iso, "OV-6");
        iso.As("adm", () =>
        {
            iso.Db.SaveUser(new AppUser { Login = "adm", Initials = "AD", Name = "Ada Admin", Role = UserRole.Administrator });
            iso.Db.SaveUser(new AppUser { Login = "view", Initials = "VW", Name = "Vic View", Role = UserRole.ReadOnly });
        });
        Assert.Throws<UnauthorizedAccessException>(() =>
            iso.As("view", () => iso.Db.SetIdentificationRuleOverride("OV-6", 1, null, "why")));
        Assert.Null(iso.Db.GetIdentificationRuleOverride("OV-6"));
    }

    [Fact]
    public void Database_RefusesAnInvalidRow()
    {
        using var iso = new IsolatedDatabase(sqlServer: false);
        Seed(iso, "OV-7");
        using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={iso.DbPath};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO identification_rule_overrides (specimen_id, cell_count, rule_mode, reason, set_by, set_at) " +
                          "VALUES ('OV-7', 5, NULL, 'r', 'u', 't')";
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => cmd.ExecuteNonQuery());
        cmd.CommandText = "INSERT INTO identification_rule_overrides (specimen_id, cell_count, rule_mode, reason, set_by, set_at) " +
                          "VALUES ('OV-7', NULL, NULL, 'r', 'u', 't')";
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => cmd.ExecuteNonQuery());
    }

    [Fact]
    public void StaleReason_NamesAnOverrideChangedAfterTheAnalysis_AndIgnoresAnEarlierOne()
    {
        var s = new Specimen { AccessionNumber = "X", LastAnalyzedAt = "2026-11-01T10:00:00" };
        Assert.Null(AnalysisCurrency.StaleReason(s, null, false, "2026-11-01T09:00:00"));
        var reason = AnalysisCurrency.StaleReason(s, null, settingsDrifted: true, "2026-11-01T11:00:00");
        Assert.Equal("The identification rule for this analysis changed 2026-11-01 11:00:00, after the last analysis.", reason);
        s.FinalAntibodies = "anti-E";
        Assert.Null(AnalysisCurrency.StaleReason(s, null, false, "2026-11-01T11:00:00"));
    }

    [Fact]
    public void ResultWithoutTheNewFields_StillLoads()
    {
        var old = JsonSerializer.Deserialize<AnalysisResult>("{\"SpecimenId\":\"OLD-1\",\"RuleMode\":\"3+3\"}")!;
        Assert.Equal("", old.IdentificationRuleUsed);
        Assert.False(old.IdentificationRuleOverridden);
        Assert.Null(old.IdentificationRuleOverride);
        Assert.Equal("", IdentificationRuleOverrides.Banner(old));
    }
}
