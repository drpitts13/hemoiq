using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using Microsoft.Data.SqlClient;

namespace HemoIQ.Tests.SqlServer;

/// <summary>
/// Round 3 #31 on a throwaway LocalDB database: the per-analysis identification rule override is stored
/// (migration 18), read back, applied to the analysis, audited, cleared, and refused by the table's checks
/// when invalid. Skipped when LocalDB is not installed.
/// </summary>
[Trait("Category", LocalDbServer.Category)]
public class SqlServerRuleOverrideTests
{
    [SqlServerFact]
    public void Override_RoundTrips_IsApplied_Audited_AndCleared()
    {
        using var t = new IsolatedDatabase(sqlServer: true);
        t.Db.AddSpecimen("SQ-OV1", "serum", null);
        var panelId = t.Db.AddPanel("SQL override panel", "L1", "V", 4, null, false);
        t.Db.LinkSpecimenPanel("SQ-OV1", panelId);
        foreach (var (cell, value) in t.Db.GetPanelCells(panelId).Zip(new[] { "+", "+", "-", "-" }))
            t.Db.UpdatePanelCellAntigen(cell.Id, "E", value);
        t.Db.SaveReaction("SQ-OV1", panelId, "1", "0", "0", "3+", "NT");
        t.Db.SaveReaction("SQ-OV1", panelId, "2", "0", "0", "3+", "NT");
        t.Db.SaveReaction("SQ-OV1", panelId, "3", "0", "0", "0", "2+");
        t.Db.SaveReaction("SQ-OV1", panelId, "4", "0", "0", "0", "2+");

        t.Db.SetIdentificationRuleOverride("SQ-OV1", 1, LabSettings.RuleModeCells, "Rare antigen");
        var saved = t.Db.GetIdentificationRuleOverride("SQ-OV1")!;
        Assert.Equal(1, saved.CellCount);
        Assert.Equal("3+3", saved.RuleMode);
        Assert.Equal("Rare antigen", saved.Reason);
        Assert.True(t.Db.GetAllIdentificationRuleOverrides().ContainsKey("SQ-OV1"));

        var lab = LabSettings.CreateDefault();
        var result = t.Analyzer.AnalyzeSpecimen("SQ-OV1", updateDb: true, lab);
        Assert.True(result.IdentificationRuleOverridden);
        Assert.Equal("1 + 1", result.IdentificationRuleUsed);
        Assert.True(result.SuspectedStatistics["anti-E"].MeetsIdentificationRule);
        Assert.Contains("IdentificationRuleOverride", t.Db.GetLatestAnalysisSnapshot("SQ-OV1")!.RulesJson);
        Assert.NotNull(t.Db.IdentificationRuleOverrideChangedAt("SQ-OV1"));
        Assert.True(t.Db.GetIdentificationRuleOverrideChangeTimes().ContainsKey("SQ-OV1"));

        t.Db.ClearIdentificationRuleOverride("SQ-OV1", "Back to the lab rule");
        Assert.Null(t.Db.GetIdentificationRuleOverride("SQ-OV1"));
        Assert.Single(t.Db.GetAuditEventsByAction(IdentificationRuleOverrides.SetAction));
        Assert.Single(t.Db.GetAuditEventsByAction(IdentificationRuleOverrides.ClearAction));

        using var conn = new SqlConnection(t.SqlServer!.Connection.BuildSqlServerConnectionString());
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO identification_rule_overrides (specimen_id, cell_count, rule_mode, reason, set_by, set_at) " +
                          "VALUES ('SQ-OV1', 4, NULL, 'r', 'u', 't')";
        Assert.Throws<SqlException>(() => cmd.ExecuteNonQuery());
    }
}
