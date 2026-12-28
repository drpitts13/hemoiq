using System.Text.RegularExpressions;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>
/// Guards "never silently overwrite clinically important information": every DatabaseService
/// method that runs UPDATE, DELETE or INSERT must call AppendAudit, or be on the reviewed list
/// below with the reason it needs no entry of its own (derived analysis output, timestamps,
/// helpers whose callers audit, restore and migration plumbing). A new unaudited writer fails.
/// </summary>
public class AuditCoverageGuardTests
{
    private static readonly (string Method, string Reason)[] Reviewed =
    {
        ("TouchSpecimenReactionsUpdated", "timestamp only; the grade save that calls it is audited"),
        ("SetSpecimenLastAnalyzed", "timestamp only; the analysis snapshot is the record"),
        ("AddSpecimenAntibody", "derived analysis output, rebuilt on each analysis"),
        ("ClearSpecimenAntibodies", "derived analysis output, rebuilt on each analysis"),
        ("AddSpecimenRuleout", "derived analysis output, rebuilt on each analysis"),
        ("ClearSpecimenRuleouts", "derived analysis output, rebuilt on each analysis"),
        ("SaveAnalysisSnapshot", "the snapshot is itself the stored record of the analysis"),
        ("SetPanelVendorMetadata", "called only while importing a panel; the import is audited"),
        ("AddPanelCell", "called only by AddPanel and panel replacement, which are audited"),
        ("UpdatePanelCellAntigenCore", "core of audited panel edits; the public wrapper refuses panels behind a confirmed identification"),
        ("UpdatePanelCellMetadataCore", "core of audited panel edits; the public wrapper refuses panels behind a confirmed identification"),
        ("DeletePanelCellsCore", "core of audited panel replacement; the public wrapper refuses panels behind a confirmed identification"),
        ("ReplacePanelCellsCore", "core of an audited replacement"),
        ("CopyPanelCells", "used when copying a panel; the new panel's add is audited"),
        ("SetPanelAntigenOrderCore", "core of the audited antigen-order change"),
        ("CopyPanelAntigenOrder", "used when copying a panel; the new panel's add is audited"),
        ("UpsertExtraCellAntigen", "called by audited extra-antigen changes"),
        ("FillRestoreSkipTable", "temporary table used during restore"),
        ("FillRestoreSkipPanels", "temporary table used during restore"),
        ("BumpSequence", "SQLite sequence plumbing during restore"),
        ("ChainUnhashedAuditEntries", "writes the hash columns of existing audit entries (migration 2); not a data change"),
        ("SqlServerRowVersions", "SQL Server migration 9: adds row-version columns and triggers; migrations are logged and audited by ApplyMigrations"),
        ("SqlServerEditRowVersions", "SQL Server migration 10: adds row-version columns and triggers; migrations are logged and audited by ApplyMigrations"),
        ("StorePassword", "helper: its callers audit (set_password, change_password; a re-hash on sign-in changes no credential)"),
        ("WithdrawSignatures", "helper inside the confirm/clear transaction, whose confirm_final_call or clear_final_call entry records it"),
        ("InsertAuditKeyEpoch", "helper: its callers audit (migration 11 via ApplyMigrations, StartNewAuditKey with audit_key_started)"),
        ("InsertRolePermissions", "helper: SaveRolePermissions audits the change, and migration 3 seeds the defaults"),
    };

    /// <summary>Every part of the partial class: HemoIQ/Data/DatabaseService*.cs.</summary>
    private static string DatabaseSource() => DatabaseServiceSource.ReadAll();

    private static List<string> UnauditedWriters() => UnauditedWriters(DatabaseSource());

    private static List<string> UnauditedWriters(string src)
    {
        var methods = Regex.Split(src, @"\n(?=        (?:public|private|internal)[^\n]*\()");
        var result = new List<string>();
        foreach (var body in methods)
        {
            var m = Regex.Match(body, @"^\s*(?:public|private|internal)[^\n(]*?(\w+)\s*\(");
            if (!m.Success) continue;
            var name = m.Groups[1].Value;
            if (name.StartsWith("Migrate") || name.Contains("Archive")) continue;
            if (!Regex.IsMatch(body, @"\b(UPDATE \w+\s+SET|DELETE FROM \w+|INSERT (?:OR \w+ )?INTO \w+)")) continue;
            if (body.Contains("AppendAudit(")) continue;
            result.Add(name);
        }
        return result;
    }

    [Fact]
    public void EveryDatabaseWriter_IsAudited_OrReviewed()
    {
        var unreviewed = UnauditedWriters().Where(n => Reviewed.All(r => r.Method != n)).ToList();
        Assert.True(unreviewed.Count == 0,
            "DatabaseService methods that change data without AppendAudit. Audit the change, or if it is truly derived or " +
            "plumbing, add it to AuditCoverageGuardTests.Reviewed with the reason: " + string.Join(", ", unreviewed));
    }

    [Fact]
    public void Guard_ScansEveryPartFile()
    {
        var files = DatabaseServiceSource.Files();
        Assert.True(files.Count > 1, "DatabaseService is a partial class; the guard must read every DatabaseService*.cs part.");
        var src = DatabaseSource();
        foreach (var file in files)
            Assert.Contains(File.ReadAllText(file), src);
        // Writers that live in different part files are all seen as audited writers.
        foreach (var name in new[] { "DeleteSpecimen", "SavePatient", "SaveUser", "AddRule", "DeletePanel", "SaveReactions" })
            Assert.Matches(@"\n        public[^\n]*\b" + name + @"\(", src);
    }

    [Fact]
    public void Guard_DetectsAnUnauditedWriter_InAnyPartFile()
    {
        const string audited = "    public partial class DatabaseService\n    {\n" +
            "        public void RenameThing(string id)\n        {\n" +
            "            ExecNonQuery(\"UPDATE things SET name = 'x'\");\n            AppendAudit(\"rename\", \"thing\", id, null);\n        }\n    }\n";
        const string unaudited = "    public partial class DatabaseService\n    {\n" +
            "        public void SilentlyChangeThing(string id)\n        {\n" +
            "            ExecNonQuery(\"DELETE FROM things WHERE id = 1\");\n        }\n    }\n";
        var found = UnauditedWriters(DatabaseServiceSource.Join(new[] { audited, unaudited }));
        Assert.Equal(new[] { "SilentlyChangeThing" }, found);
        // And on the real source plus one more part file with an unaudited writer.
        var real = UnauditedWriters(DatabaseServiceSource.Join(new[] { DatabaseSource(), unaudited }));
        Assert.Contains("SilentlyChangeThing", real);
    }

    [Fact]
    public void ReviewedList_HasNoStaleEntries()
    {
        var current = UnauditedWriters();
        var stale = Reviewed.Where(r => !current.Contains(r.Method)).Select(r => r.Method).ToList();
        Assert.True(stale.Count == 0, "Remove reviewed entries that are now audited or gone: " + string.Join(", ", stale));
    }
}
