using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests.SqlServer;

/// <summary>
/// The shared SQL Server database (#44) on a throwaway LocalDB database: the main repository
/// paths, the audit chain under concurrent writers, optimistic concurrency, archives and the
/// one-time copy from SQLite. Skipped when LocalDB is not installed.
/// </summary>
[Trait("Category", LocalDbServer.Category)]
public class SqlServerProviderTests
{
    private static void Seed(DatabaseService db, string accession, string created = "2026-06-01")
    {
        db.AddSpecimen(accession, "serum", null, createdDate: created);
    }

    [SqlServerFact]
    public void Specimen_panel_reactions_and_analysis_round_trip()
    {
        using var t = new IsolatedDatabase(sqlServer: true);
        var panelId = t.Db.AddPanel("Panel A", "LOT-1", "Vendor", 3, null, false);
        Seed(t.Db, "SQL-1");
        t.Db.LinkSpecimenPanel("SQL-1", panelId);
        var cells = t.Db.GetPanelCells(panelId);
        Assert.Equal(3, cells.Count);
        t.Db.UpdatePanelCellAntigen(cells[0].Id, "K", "+");
        t.Db.UpdatePanelCellAntigen(cells[1].Id, "k", "+");
        Assert.Equal("+", t.Db.GetPanelCells(panelId)[0].Antigens["K"]);
        Assert.NotEqual("+", t.Db.GetPanelCells(panelId)[0].Antigens["k"]);   // K and k are different antigens
        t.Db.SaveReaction("SQL-1", panelId, cells[0].CellNumber, "0", "0", "2+", "2+");
        t.Db.SaveReaction("SQL-1", panelId, cells[1].CellNumber, "0", "0", "0", "2+");
        Assert.Equal(2, t.Db.GetReactions("SQL-1", panelId).Count);
        var result = t.Analyzer.AnalyzeSpecimen("SQL-1");
        Assert.NotNull(result);
        Assert.NotNull(t.Db.GetLatestAnalysisSnapshot("SQL-1"));
        Assert.True(AuditChain.Verify(t.Db).Intact);
    }

    [SqlServerFact]
    public void Unique_and_check_constraints_hold()
    {
        using var t = new IsolatedDatabase(sqlServer: true);
        Seed(t.Db, "DUP-1");
        Assert.ThrowsAny<System.Data.Common.DbException>(() => Seed(t.Db, "DUP-1"));
        // Accessions are case-sensitive, as in SQLite.
        Seed(t.Db, "dup-1");
        Assert.NotNull(t.Db.GetSpecimen("dup-1"));
    }

    [SqlServerFact]
    public void Concurrent_writers_from_two_workstations_never_fork_the_audit_chain()
    {
        using var t = new IsolatedDatabase(sqlServer: true);
        using var second = new DatabaseService(t.SqlServer!.Connection, new SessionContext());
        Seed(t.Db, "CC-1");
        var dbs = new[] { t.Db, second };
        Parallel.For(0, 8, i =>
        {
            var db = dbs[i % 2];
            for (var n = 0; n < 15; n++)
                db.AppendAudit("concurrency_test", "specimen", "CC-1", null, afterJson: $"{{\"i\":{i},\"n\":{n}}}");
        });
        var check = AuditChain.Verify(second);
        Assert.True(check.Intact, check.Problem);
        Assert.True(check.Entries >= 120);
        Assert.Equal(t.Db.GetAuditChain().Max(e => e.Id), t.Db.GetAuditSequence());
    }

    [SqlServerFact]
    public void A_failed_transaction_rolls_back_its_audit_entry_and_keeps_the_chain_intact()
    {
        using var t = new IsolatedDatabase(sqlServer: true);
        Seed(t.Db, "RB-1");
        var before = t.Db.GetAuditChain().Count;
        Assert.Throws<InvalidOperationException>(() => t.Db.RunInTransaction(() =>
        {
            t.Db.AppendAudit("will_roll_back", "specimen", "RB-1", null);
            throw new InvalidOperationException("boom");
        }));
        Assert.Equal(before, t.Db.GetAuditChain().Count);
        t.Db.AppendAudit("after_rollback", "specimen", "RB-1", null);
        Assert.True(AuditChain.Verify(t.Db).Intact);
    }

    [SqlServerFact]
    public void Confirming_a_specimen_changed_at_another_workstation_is_refused()
    {
        using var t = new IsolatedDatabase(sqlServer: true);
        using var other = new DatabaseService(t.SqlServer!.Connection, new SessionContext());
        Seed(t.Db, "OC-1");
        var seen = t.Db.GetSpecimen("OC-1")!.RowVersion;
        Assert.NotNull(seen);

        other.SetSpecimenFinalCall("OC-1", "anti-K", null, "OT");
        var ex = Assert.Throws<ConcurrencyConflictException>(() =>
            t.Db.SetSpecimenFinalCall("OC-1", "anti-E", null, "ME", expectedRowVersion: seen));
        Assert.Contains("another workstation", ex.Message);
        Assert.Contains("anti-K", ex.Message);
        Assert.Equal("anti-K", t.Db.GetSpecimen("OC-1")!.FinalAntibodies);

        // With the current version the confirmation goes through.
        t.Db.SetSpecimenFinalCall("OC-1", "anti-E", null, "ME", expectedRowVersion: t.Db.GetSpecimen("OC-1")!.RowVersion);
        Assert.Equal("anti-E", t.Db.GetSpecimen("OC-1")!.FinalAntibodies);
    }

    [SqlServerFact]
    public void Panel_typing_changed_at_another_workstation_is_not_overwritten()
    {
        using var t = new IsolatedDatabase(sqlServer: true);
        using var other = new DatabaseService(t.SqlServer!.Connection, new SessionContext());
        var panelId = t.Db.AddPanel("Panel B", "LOT-2", "Vendor", 2, null, false);
        var mine = t.Db.GetPanelCells(panelId);
        other.UpdatePanelCellAntigen(other.GetPanelCells(panelId)[0].Id, "E", "+");

        mine[0].Antigens["C"] = "+";
        Assert.Throws<ConcurrencyConflictException>(() => t.Db.SavePanelCellEdits(panelId, mine));
        Assert.Equal("+", t.Db.GetPanelCells(panelId)[0].Antigens["E"]);
        Assert.NotEqual("+", t.Db.GetPanelCells(panelId)[0].Antigens["C"]);

        var fresh = t.Db.GetPanelCells(panelId);
        fresh[0].Antigens["C"] = "+";
        t.Db.SavePanelCellEdits(panelId, fresh);
        fresh[1].Antigens["c"] = "+";
        t.Db.SavePanelCellEdits(panelId, fresh);   // the first save refreshed the versions
        Assert.Equal("+", t.Db.GetPanelCells(panelId)[1].Antigens["c"]);
    }

    [SqlServerFact]
    public void Purge_writes_a_sqlite_archive_and_restore_brings_everything_back()
    {
        using var t = new IsolatedDatabase(sqlServer: true);
        var panelId = t.Db.AddPanel("Archive Panel", "LOT-A", "V", 1, null, false);
        t.Db.AddSpecimen("ARC-OLD", "serum", null, createdDate: "2020-01-15");
        t.Db.AddSpecimen("ARC-NEW", "serum", null, createdDate: "2026-06-01");
        t.Db.UpdateSpecimenMrn("ARC-OLD", "MRN-ARC");
        t.Db.SavePatient(new Patient { Mrn = "MRN-ARC", Name = "Archive Patient" });
        t.Db.LinkSpecimenPanel("ARC-OLD", panelId);
        t.Db.SaveReaction("ARC-OLD", panelId, "1", "0", "0", "2+", "2+");
        t.Db.AddTiterResult(new TiterResult { SpecimenId = "ARC-OLD", Antibody = "anti-D", Titer = 16, Method = "Tube IAT (saline)", TestedOn = "2020-01-16" });
        t.Db.SavePrenatalRecord(new PrenatalRecord { SpecimenId = "ARC-OLD", GestationalWeeks = 20 });

        var archive = Path.Combine(Path.GetTempPath(), $"hemoiq_sqlarchive_{Guid.NewGuid():N}.db");
        try
        {
            var purge = t.Db.PurgeSpecimensCreatedBefore("2024-01-01", archive);
            Assert.Equal(1, purge.SpecimensDeleted);
            Assert.Null(t.Db.GetSpecimen("ARC-OLD"));
            Assert.Empty(t.Db.GetTiterResults("ARC-OLD"));
            Assert.Null(t.Db.GetPrenatalRecord("ARC-OLD"));

            using (var file = new DatabaseService(archive))
            {
                Assert.NotNull(file.GetSpecimen("ARC-OLD"));
                Assert.Single(file.GetTiterResults("ARC-OLD"));
                Assert.NotNull(file.GetPrenatalRecord("ARC-OLD"));
                Assert.Equal("Archive Patient", file.GetPatient("MRN-ARC")?.Name);
                Assert.NotEmpty(file.GetReactions("ARC-OLD", panelId));
            }

            var restored = t.Db.RestoreArchive(archive);
            Assert.Equal(1, restored.SpecimensRestored);
            Assert.NotNull(t.Db.GetSpecimen("ARC-OLD"));
            Assert.NotEmpty(t.Db.GetReactions("ARC-OLD", panelId));
            Assert.Single(t.Db.GetTiterResults("ARC-OLD"));
            Assert.Equal(20, t.Db.GetPrenatalRecord("ARC-OLD")?.GestationalWeeks);
            Assert.True(AuditChain.Verify(t.Db).Intact);

            var again = t.Db.RestoreArchive(archive);   // everything is live now: nothing doubles
            Assert.Equal(0, again.SpecimensRestored);
            Assert.Single(t.Db.GetTiterResults("ARC-OLD"));
        }
        finally
        {
            try { File.Delete(archive); } catch (IOException) { }
        }
    }

    [SqlServerFact]
    public void Deleting_a_specimen_cascades_to_titers_and_prenatal_records()
    {
        using var t = new IsolatedDatabase(sqlServer: true);
        DatabaseCascadeTests.AssertCascade(t.Db);
    }

    [SqlServerFact]
    public void Backups_are_left_to_the_database_administrator()
    {
        using var t = new IsolatedDatabase(sqlServer: true);
        var settings = LabSettings.CreateDefault();
        var status = BackupService.Status(t.Db, settings, DateTime.UtcNow);
        Assert.False(status.IsProblem);
        Assert.Contains("database administrator", status.Text);
        // Scheduled backups stay the administrator's; Back Up Now's copy-only backup is in SqlServerRound2Tests (#30).
        var run = BackupService.RunBackup(t.Db, settings, DateTime.Now, scheduled: true);
        Assert.False(run.Success);
        Assert.Contains("database administrator", run.Message);
        Assert.Null(BackupService.RunIfDue(t.Db, settings, DateTime.UtcNow));
        Assert.Throws<NotSupportedException>(() => t.Db.BackupTo(Path.Combine(Path.GetTempPath(), "never.db")));
    }

    [SqlServerFact]
    public void Copy_from_sqlite_moves_every_row_and_keeps_the_audit_chain()
    {
        using var lite = new IsolatedDatabase(sqlServer: false);
        var panelId = lite.Db.AddPanel("Copy Panel", "LOT-C", "V", 2, null, false);
        lite.Db.AddSpecimen("CP-1", "serum", null, createdDate: "2026-05-01");
        lite.Db.UpdateSpecimenMrn("CP-1", "MRN-CP");
        lite.Db.SavePatient(new Patient { Mrn = "MRN-CP", Name = "Copy Patient" });
        lite.Db.LinkSpecimenPanel("CP-1", panelId);
        lite.Db.SaveReaction("CP-1", panelId, "1", "0", "0", "2+", "2+");
        lite.Analyzer.AnalyzeSpecimen("CP-1");
        lite.Db.SetSpecimenFinalCall("CP-1", "anti-K", "copied", "AB");
        lite.Db.AddRule("Copy rule", "d", "anti-K", null, false, 3);
        // A deleted row: the copy must not reuse its id.
        lite.Db.AddSpecimen("CP-GONE", "serum", null, createdDate: "2026-05-02");
        lite.Db.DeleteSpecimen("CP-GONE");

        using var target = new SqlServerTestDatabase(pooled: false);
        var result = DatabaseCopyService.Copy(lite.Db, target.Connection);
        Assert.True(result.AuditEntries > 0);

        using var server = new DatabaseService(target.Connection, new SessionContext());
        Assert.Equal("anti-K", server.GetSpecimen("CP-1")?.FinalAntibodies);
        Assert.Equal("Copy Patient", server.GetPatient("MRN-CP")?.Name);
        Assert.Single(server.GetReactions("CP-1", panelId));
        Assert.Contains(server.GetAllRules(), r => r.Name == "Copy rule");
        Assert.True(server.GetRolePermissions().Grants(UserRole.Technologist, Permission.RecordResults));
        var chain = AuditChain.Verify(server);
        Assert.True(chain.Intact, chain.Problem);
        Assert.Contains(server.GetAuditEventsByAction(DatabaseService.CopyFromSqliteAction), e => e.Action == DatabaseService.CopyFromSqliteAction);
        Assert.Contains(lite.Db.GetAuditEventsByAction(DatabaseCopyService.CopiedAction), e => e.Action == DatabaseCopyService.CopiedAction);

        // New rows continue after the copied ids.
        server.AddSpecimen("CP-2", "serum", null, createdDate: "2026-05-03");
        Assert.True(AuditChain.Verify(server).Intact);

        // A second copy into the now non-empty database is refused and changes nothing.
        var refused = Assert.Throws<InvalidOperationException>(() => DatabaseCopyService.Copy(lite.Db, target.Connection));
        Assert.Contains("already holds data", refused.Message);
    }
}
