using System.Text;
using HemoIQ.Data;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using Microsoft.Data.SqlClient;

namespace HemoIQ.Tests.SqlServer;

/// <summary>
/// Round-2 items on a throwaway LocalDB database: live refresh (#21), optimistic concurrency on every
/// edit (#22), the keyed audit hash with a key file (#23), in-app accounts (#24), electronic signatures
/// (#25), copy-only backup (#30), inventory in archives (#31) and the reporting views (#34).
/// Skipped when LocalDB is not installed.
/// </summary>
[Trait("Category", LocalDbServer.Category)]
public class SqlServerRound2Tests
{
    private static List<Dictionary<string, object?>> Query(IsolatedDatabase t, string sql)
    {
        using var conn = new SqlConnection(t.SqlServer!.Connection.BuildSqlServerConnectionString());
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var rows = new List<Dictionary<string, object?>>();
        while (r.Read())
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal);
            for (var i = 0; i < r.FieldCount; i++) row[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }

    private static void Exec(IsolatedDatabase t, string sql)
    {
        using var conn = new SqlConnection(t.SqlServer!.Connection.BuildSqlServerConnectionString());
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    [SqlServerFact]
    public void AdsorbingPhenotype_RoundTripsAndIsAudited()
    {
        // Round 3 #27 (migration 17) on SQL Server.
        using var t = new IsolatedDatabase(sqlServer: true);
        InterferenceTests.AdsorptionPhenotypeRoundTrip(t.Db);
    }

    [SqlServerFact]
    public void EveryEdit_RefusesAStaleSave()
    {
        using var t = new IsolatedDatabase(sqlServer: true);
        using var other = new DatabaseService(t.SqlServer!.Connection, new SessionContext());
        Round2Scenarios.EveryEdit_RefusesAStaleSave(t.Db, other);
    }

    [SqlServerFact]
    public void UsersAndRolePermissions_RefuseAStaleSave()
    {
        using var t = new IsolatedDatabase(sqlServer: true);
        using var other = new DatabaseService(t.SqlServer!.Connection, new SessionContext());
        Round2Scenarios.UsersAndRolePermissions_RefuseAStaleSave(t.Db, other);
    }

    [SqlServerFact]
    public void LiveRefresh_SeesOtherWorkstationsChanges_NotItsOwn()
    {
        using var t = new IsolatedDatabase(sqlServer: true);
        using var other = new DatabaseService(t.SqlServer!.Connection, new SessionContext("other-tech"));
        t.Db.AddSpecimen("LIVE-1", "serum", null);
        Assert.Empty(t.Db.PollExternalChanges()); // first poll: the starting point
        t.Db.UpdateSpecimenHemolysis("LIVE-1", "none"); // own change
        other.UpdateSpecimenEncounter("LIVE-1", "ENC-9");
        var changes = t.Db.PollExternalChanges();
        var change = Assert.Single(changes);
        Assert.Equal("specimen", change.EntityType);
        Assert.Equal("LIVE-1", change.EntityId);
        Assert.Equal("other-tech", change.Operator);
        Assert.Empty(t.Db.PollExternalChanges());
        var plan = LiveRefresh.Plan(changes, "LIVE-1", null);
        Assert.Contains("LIVE-1", plan.Specimens);
        Assert.NotNull(plan.OpenRecordWarning);
    }

    [SqlServerFact]
    public void KeyedHash_WithAKeyFile_VerifiesOnEveryWorkstation_AndDetectsARebuild()
    {
        var keyFile = Path.Combine(Path.GetTempPath(), $"hemoiq_auditkey_{Guid.NewGuid():N}.key");
        try
        {
            using var t = new IsolatedDatabase(sqlServer: true);
            // No key file configured: the unkeyed chain only, reported as such.
            Assert.Empty(t.Db.GetAuditKeyEpochs());
            t.Db.AddSpecimen("KEYS-0", "serum", null);
            Assert.Contains("not in use", AuditChain.Verify(t.Db).Summary);

            var settings = t.SqlServer!.Connection.Clone();
            settings.AuditKeyFile = keyFile;
            using var me = new DatabaseService(settings, new SessionContext());
            using var other = new DatabaseService(settings, new SessionContext("other"));
            Assert.True(File.Exists(keyFile));
            var epoch = Assert.Single(me.GetAuditKeyEpochs());
            Assert.Equal(AuditKeyStorage.KeyFile, epoch.Storage);
            me.AddSpecimen("KEYS-1", "serum", null);
            other.UpdateSpecimenHemolysis("KEYS-1", "none");
            var result = AuditChain.Verify(other);
            Assert.True(result.FullyVerified, result.Summary);
            Assert.True(result.Keyed!.Checked >= 2);
            // The database holds no key material for a key file.
            Assert.All(Query(t, "SELECT protected_key FROM audit_keys"), r => Assert.Null(r["protected_key"]));

            // A new key period renews the file; the previous key is kept beside it, so old entries still verify.
            me.StartNewAuditKey("Key file exposed");
            me.AddSpecimen("KEYS-2", "serum", null);
            Assert.True(AuditChain.Verify(me).FullyVerified, AuditChain.Verify(me).Summary);

            // Forge: edit an entry and rebuild the unkeyed chain from it on.
            var chain = me.GetAuditChain();
            var target = chain[^2];
            Exec(t, $"UPDATE audit_events SET reason = N'forged' WHERE id = {target.Id}");
            var prev = chain[^3].RowHash!;
            foreach (var e in me.GetAuditChain().Where(e => e.Id >= target.Id))
            {
                var hash = AuditChain.Hash(e, prev);
                Exec(t, $"UPDATE audit_events SET prev_hash = N'{prev}', row_hash = N'{hash}' WHERE id = {e.Id}");
                prev = hash;
            }
            var forged = AuditChain.Verify(me);
            Assert.True(forged.Intact, forged.Summary);
            Assert.False(forged.FullyVerified);
            Assert.Equal(target.Id, forged.Keyed!.FirstBadId);
        }
        finally
        {
            foreach (var f in Directory.EnumerateFiles(Path.GetTempPath(), Path.GetFileName(keyFile) + "*"))
                try { File.Delete(f); } catch (IOException) { }
        }
    }

    [SqlServerFact]
    public void Accounts_SignIn_Lockout_ForcedChange()
    {
        using var t = new IsolatedDatabase(sqlServer: true);
        Round2Scenarios.Accounts_SignIn_Lockout_ForcedChange(t.Db, () =>
        {
            var sb = new StringBuilder();
            foreach (var row in Query(t, "SELECT * FROM users").Concat(Query(t, "SELECT * FROM audit_events")))
                foreach (var v in row.Values) sb.Append(v).Append('|');
            return sb.ToString();
        });
    }

    [SqlServerFact]
    public void Signatures_AreRecorded_Shown_AndWithdrawn()
    {
        using var t = new IsolatedDatabase(sqlServer: true);
        Round2Scenarios.Signatures_AreRecorded_Shown_AndWithdrawn(t);
    }

    [SqlServerFact]
    public void CopyOnlyBackup_IsWrittenOnTheServer_AndVerified()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"hemoiq_sqlbak_{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            using var t = new IsolatedDatabase(sqlServer: true);
            t.Db.AddSpecimen("BAK-1", "serum", null);
            var path = t.Db.BackUpSqlServer(folder, new DateTime(2026, 12, 28, 9, 30, 0));
            Assert.True(File.Exists(path), path);
            Assert.EndsWith("_HemoIQ_copyonly_2026-12-28_093000.bak", path);
            Assert.True(new FileInfo(path).Length > 0);

            // A folder the server cannot write: a plain message, nothing recorded as done.
            var ex = Assert.Throws<SqlServerBackupException>(() =>
                t.Db.BackUpSqlServer(Path.Combine(folder, "does-not-exist"), DateTime.Now));
            Assert.Contains("on the database server", ex.Message);

            // Back Up Now on SQL Server: audited like a SQLite backup.
            var settings = t.SqlServer!.Connection.Clone();
            settings.ServerBackupFolder = folder;
            using var configured = new DatabaseService(settings, new SessionContext());
            var result = BackupService.RunBackup(configured, Models.LabSettings.CreateDefault(), DateTime.Now, scheduled: false);
            Assert.True(result.Success, result.Message);
            Assert.Contains("RESTORE VERIFYONLY ok", result.Message);
            Assert.Single(configured.GetAuditEventsByAction(BackupService.CompletedAction));
            // A scheduled run still leaves server backups to the administrator.
            Assert.False(BackupService.RunBackup(configured, Models.LabSettings.CreateDefault(), DateTime.Now, scheduled: true).Success);
            Assert.Contains("Last copy-only backup", BackupService.Status(configured, Models.LabSettings.CreateDefault(), DateTime.UtcNow).Text);
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    [SqlServerFact]
    public void CopyOnlyBackup_WithoutPermission_SaysSoPlainly()
    {
        using var t = new IsolatedDatabase(sqlServer: true);
        var name = "nobackup_" + Guid.NewGuid().ToString("N")[..8];
        Exec(t, $"CREATE USER [{name}] WITHOUT LOGIN");
        try
        {
            using var conn = new SqlConnection(t.SqlServer!.Connection.BuildSqlServerConnectionString());
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"EXECUTE AS USER = '{name}'; BACKUP DATABASE [{t.SqlServer.Name}] TO DISK = N'{Path.Combine(Path.GetTempPath(), name + ".bak")}' WITH COPY_ONLY";
            var ex = Assert.Throws<SqlException>(() => cmd.ExecuteNonQuery());
            Assert.Contains("not allowed to back up", SqlServerBackupException.Explain(ex, "x"));
        }
        finally
        {
            Exec(t, $"DROP USER [{name}]");
        }
    }

    [SqlServerFact]
    public void Archive_CarriesInventory_AndRestoresIt()
    {
        using var t = new IsolatedDatabase(sqlServer: true);
        var others = new List<IsolatedDatabase>();
        try
        {
            Round2Scenarios.Archive_CarriesInventory_AndRestoresIt(t.Db, () =>
            {
                var o = new IsolatedDatabase(sqlServer: true);
                others.Add(o);
                return new DatabaseService(o.SqlServer!.Connection, o.Session);
            });
        }
        finally
        {
            foreach (var o in others) o.Dispose();
        }
    }

    [SqlServerFact]
    public void ReportingViews_ExistAndAnswer()
    {
        using var t = new IsolatedDatabase(sqlServer: true);
        Round2Scenarios.SeedForViews(t.Db);
        var views = Query(t, "SELECT name FROM sys.views").Select(r => (string)r["name"]!).ToList();
        Assert.Equal(DatabaseService.ReportingViews.OrderBy(v => v, StringComparer.Ordinal), views.OrderBy(v => v, StringComparer.Ordinal));
        Assert.Equal(2, Query(t, "SELECT * FROM v_identifications").Count);
        var tat = Query(t, "SELECT * FROM v_turnaround WHERE accession_number = 'VW-1'").Single();
        Assert.Equal(6.5, Convert.ToDouble(tat["hours_to_identification"], System.Globalization.CultureInfo.InvariantCulture), 2);
        var antibodies = Query(t, "SELECT antibody FROM v_identified_antibodies ORDER BY antibody").Select(r => (string)r["antibody"]!).ToList();
        Assert.Equal(new[] { "anti-E", "anti-K", "anti-K" }, antibodies);
        var prevalence = Query(t, "SELECT * FROM v_antibody_prevalence WHERE antibody = 'anti-K'").Single();
        Assert.Equal(2L, Convert.ToInt64(prevalence["specimens"], System.Globalization.CultureInfo.InvariantCulture));
        Assert.NotEmpty(Query(t, "SELECT * FROM v_audit_summary WHERE action = 'confirm_final_call'"));
    }
}
