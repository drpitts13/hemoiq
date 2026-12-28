using System.Text;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using Microsoft.Data.Sqlite;

namespace HemoIQ.Tests;

/// <summary>
/// Round-2 items on the SQLite backend: optimistic concurrency (#22), keyed audit hash (#23), live
/// refresh planning (#21), in-app accounts (#24), electronic signatures (#25), inventory in archives
/// (#31) and the reporting views (#34). The SQL Server run is in SqlServerRound2Tests.
/// </summary>
public class Round2SharedDatabaseTests
{
    private static void Raw(string path, string sql)
    {
        using var conn = new SqliteConnection($"Data Source={path};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static List<Dictionary<string, object?>> Query(string path, string sql)
    {
        using var conn = new SqliteConnection($"Data Source={path};Pooling=False");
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

    // ── #22 ──────────────────────────────────────────────────────────────

    [Fact]
    public void EveryEdit_RefusesAStaleSave()
    {
        using var iso = new IsolatedDatabase(sqlServer: false);
        using var other = new DatabaseService(iso.DbPath, new SessionContext());
        Round2Scenarios.EveryEdit_RefusesAStaleSave(iso.Db, other);
    }

    [Fact]
    public void UsersAndRolePermissions_RefuseAStaleSave()
    {
        using var iso = new IsolatedDatabase(sqlServer: false);
        using var other = new DatabaseService(iso.DbPath, new SessionContext());
        Round2Scenarios.UsersAndRolePermissions_RefuseAStaleSave(iso.Db, other);
    }

    [Fact]
    public void SettingsFileStamp_ChangesWhenTheFileChanges()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hemoiq_stamp_{Guid.NewGuid():N}.json");
        try
        {
            Assert.Equal("missing", SettingsFileStamp.Of(path));
            File.WriteAllText(path, "{\"a\":1}");
            var opened = SettingsFileStamp.Of(path);
            Assert.Equal(opened, SettingsFileStamp.Of(path));
            File.WriteAllText(path, "{\"a\":2}");
            Assert.NotEqual(opened, SettingsFileStamp.Of(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ── #23 ──────────────────────────────────────────────────────────────

    private static IsolatedDatabase WithHistory()
    {
        var iso = new IsolatedDatabase(sqlServer: false);
        iso.Db.AddSpecimen("KEY-1", "serum", null);
        iso.Db.UpdateSpecimenHemolysis("KEY-1", "none");
        iso.Db.SetSpecimenFinalCall("KEY-1", "anti-E", null, "TE");
        return iso;
    }

    [Fact]
    public void KeyedHash_StartsAtTheMigration_AndVerifies()
    {
        using var iso = WithHistory();
        var epoch = Assert.Single(iso.Db.GetAuditKeyEpochs());
        Assert.Equal(AuditKeyStorage.DpapiMachine, epoch.Storage);
        var chain = iso.Db.GetAuditChain();
        // Entries before the key period (the earlier migrations) have no keyed hash; all later ones do.
        Assert.All(chain.Where(e => e.Id < epoch.FromAuditId), e => Assert.Null(e.RowHmac));
        Assert.All(chain.Where(e => e.Id >= epoch.FromAuditId), e => Assert.False(string.IsNullOrEmpty(e.RowHmac)));
        var result = AuditChain.Verify(iso.Db);
        Assert.True(result.FullyVerified, result.Summary);
        Assert.NotNull(result.Keyed);
        Assert.True(result.Keyed!.Configured);
        Assert.Equal(epoch.FromAuditId, result.Keyed.KeyedFromId);
        Assert.Equal(chain.Count(e => e.Id >= epoch.FromAuditId), result.Keyed.Checked);
        Assert.Contains("Keyed audit hash verified", result.Summary);
        Assert.StartsWith("Audit log verified: all", result.Summary);
        // No key material in the database for anyone to read: the stored key is DPAPI-protected.
        var stored = Query(iso.DbPath, "SELECT protected_key FROM audit_keys").Single()["protected_key"] as string;
        Assert.False(string.IsNullOrEmpty(stored));
    }

    [Fact]
    public void RebuildingTheChainWithoutTheKey_IsDetectedByTheKeyedHash()
    {
        using var iso = WithHistory();
        var chain = iso.Db.GetAuditChain();
        var target = chain[^2];
        // Edit an entry and recompute every unkeyed hash from it on, as a forger with database access could.
        Raw(iso.DbPath, $"UPDATE audit_events SET reason = 'forged' WHERE id = {target.Id}");
        var prev = chain[^3].RowHash!;
        foreach (var e in iso.Db.GetAuditChain().Where(e => e.Id >= target.Id))
        {
            var hash = AuditChain.Hash(e, prev);
            Raw(iso.DbPath, $"UPDATE audit_events SET prev_hash = '{prev}', row_hash = '{hash}' WHERE id = {e.Id}");
            prev = hash;
        }
        var result = AuditChain.Verify(iso.Db);
        Assert.True(result.Intact, "the unkeyed chain was rebuilt: " + result.Summary);
        Assert.False(result.FullyVerified);
        Assert.Equal(target.Id, result.Keyed!.FirstBadId);
        Assert.Contains("keyed hash does not match", result.Keyed.Problem);
        Assert.NotNull(AuditChain.Finding(result));
    }

    [Fact]
    public void NewKeyPeriod_IsAnnounced_AndAKeyAddedOutsideHemoIQ_IsDetected()
    {
        using var iso = WithHistory();
        Assert.Throws<ReasonRequiredException>(() => iso.Db.StartNewAuditKey(" "));
        var second = iso.Db.StartNewAuditKey("Workstation replaced");
        iso.Db.AddSpecimen("KEY-2", "serum", null);
        Assert.Equal(2, iso.Db.GetAuditKeyEpochs().Count);
        var announce = Assert.Single(iso.Db.GetAuditEventsByAction(DatabaseService.AuditKeyStartedAction));
        Assert.Contains(second.Fingerprint, announce.AfterJson);
        Assert.True(AuditChain.Verify(iso.Db).FullyVerified);

        // A key period inserted directly into the table has no announcement.
        var fake = AuditKeys.NewKey();
        var next = iso.Db.GetAuditSequence() + 1;
        Raw(iso.DbPath, "INSERT INTO audit_keys (from_audit_id, fingerprint, storage, protected_key, created_at_utc, created_by) VALUES " +
                        $"({next}, '{AuditKeys.Fingerprint(fake)}', 'dpapi_machine', '{AuditKeys.ProtectForThisComputer(fake)}', '2026-01-01T00:00:00Z', 'intruder')");
        var result = AuditChain.Verify(iso.Db);
        Assert.False(result.FullyVerified);
        Assert.Contains("not started by HemoIQ", result.Keyed!.Problem);
    }

    [Fact]
    public void KeyedEntriesWithoutTheKeyHere_AreReportedAsNotCheckable()
    {
        var entries = new List<AuditChainEntry>
        {
            new() { Id = 1, RowHash = "a" },
            new() { Id = 2, RowHash = "b", RowHmac = "00" },
        };
        var epochs = new[] { new AuditKeyEpoch(1, 2, new string('a', 64), AuditKeyStorage.DpapiMachine, "", "") };
        var result = AuditChain.VerifyKeyed(entries, epochs, _ => null);
        Assert.False(result.Intact);
        Assert.Equal(1, result.Unverifiable);
        Assert.Null(result.FirstBadId);
        Assert.Contains("not available on this workstation", result.Problem);
        Assert.True(AuditChain.VerifyKeyed(entries, Array.Empty<AuditKeyEpoch>(), _ => null) is { Configured: false, Intact: true });
    }

    [Fact]
    public void ExportedChainHead_IsSigned_AndDetectsALaterRebuild()
    {
        using var iso = WithHistory();
        var head = AuditChain.ExportHead(iso.Db);
        Assert.Contains(AuditChain.ChainHeadFormat, head);
        Assert.Null(AuditChain.CheckHead(iso.Db, head));
        Assert.Single(iso.Db.GetAuditEventsByAction("export_audit_chain_head"));
        Assert.Equal("The file is not an exported audit chain head.", AuditChain.CheckHead(iso.Db, "{}"));
        // Editing the exported file breaks its signature.
        Assert.Contains("signature is not valid", AuditChain.CheckHead(iso.Db, head.Replace("\"Entries\": ", "\"Entries\": 1", StringComparison.Ordinal)));

        var doc = System.Text.Json.JsonSerializer.Deserialize<AuditChain.ChainHead>(head)!;
        Raw(iso.DbPath, $"UPDATE audit_events SET row_hash = 'rebuilt' WHERE id = {doc.LastId}");
        Assert.Contains("no longer has the chain hash", AuditChain.CheckHead(iso.Db, head));
    }

    // ── #21 ──────────────────────────────────────────────────────────────

    [Fact]
    public void LiveRefresh_IsANoOpOnSqlite_AndPlansRefreshesAndWarnings()
    {
        using var iso = new IsolatedDatabase(sqlServer: false);
        iso.Db.AddSpecimen("LR-1", "serum", null);
        Assert.Empty(iso.Db.PollExternalChanges());

        Assert.Equal(0, LiveRefresh.ClampSeconds(0));
        Assert.Equal(LiveRefresh.MinSeconds, LiveRefresh.ClampSeconds(1));
        Assert.Equal(LiveRefresh.MaxSeconds, LiveRefresh.ClampSeconds(100000));
        Assert.Equal(LiveRefresh.DefaultSeconds, new LabSettings().LiveRefreshSeconds);
        var s = new LabSettings { LiveRefreshSeconds = 2 };
        s.Clamp();
        Assert.Equal(LiveRefresh.MinSeconds, s.LiveRefreshSeconds);

        var changes = new[]
        {
            new DatabaseChange(10, "save_reaction", "specimen", "LR-1", "other-tech", "2026-12-28T10:00:00Z"),
            new DatabaseChange(11, "update_panel", "panel", "7", "other-tech", "2026-12-28T10:00:01Z"),
            new DatabaseChange(12, "update_rule", "rule", "3", "other-sup", "2026-12-28T10:00:02Z"),
            new DatabaseChange(13, "report_output", "specimen", "LR-2", "other-tech", "2026-12-28T10:00:03Z"),
            new DatabaseChange(14, "update_role_permissions", "role_permissions", null, "admin", "2026-12-28T10:00:04Z"),
        };
        var plan = LiveRefresh.Plan(changes, "LR-1", null);
        Assert.True(plan.Any);
        Assert.Equal(new[] { "LR-1" }, plan.Specimens);
        Assert.Contains("7", plan.Panels);
        Assert.True(plan.RulesChanged);
        Assert.True(plan.UsersChanged);
        Assert.Contains("Specimen LR-1 was changed at another workstation", plan.OpenRecordWarning);
        Assert.Contains("other-tech", plan.OpenRecordWarning);

        var panelPlan = LiveRefresh.Plan(changes, null, 7);
        Assert.Contains("Panel #7", panelPlan.OpenRecordWarning);
        // Printing a report changes nothing: no refresh, no warning.
        Assert.False(LiveRefresh.Plan(new[] { changes[3] }, "LR-2", null).Any);
    }

    // ── #24 ──────────────────────────────────────────────────────────────

    [Fact]
    public void Accounts_SignIn_Lockout_ForcedChange()
    {
        using var iso = new IsolatedDatabase(sqlServer: false);
        Round2Scenarios.Accounts_SignIn_Lockout_ForcedChange(iso.Db, () =>
        {
            var sb = new StringBuilder();
            foreach (var row in Query(iso.DbPath, "SELECT * FROM users").Concat(Query(iso.DbPath, "SELECT * FROM audit_events")))
                foreach (var v in row.Values) sb.Append(v).Append('|');
            return sb.ToString();
        });
    }

    [Fact]
    public void PasswordHasher_UsesPbkdf2Sha256_WithAPerUserSalt()
    {
        var a = PasswordHasher.Hash(Round2Scenarios.TestPassword);
        var b = PasswordHasher.Hash(Round2Scenarios.TestPassword);
        Assert.True(a.Iterations >= 210_000);
        Assert.NotEqual(a.Salt, b.Salt);
        Assert.NotEqual(a.Hash, b.Hash);
        Assert.True(PasswordHasher.Verify(Round2Scenarios.TestPassword, a.Hash, a.Salt, a.Iterations));
        Assert.False(PasswordHasher.Verify(Round2Scenarios.TestPassword2, a.Hash, a.Salt, a.Iterations));
        Assert.False(PasswordHasher.Verify(Round2Scenarios.TestPassword, "not base64", a.Salt, a.Iterations));
        Assert.NotNull(PasswordPolicy.Problem("short", "x"));
        Assert.NotNull(PasswordPolicy.Problem("my-login-is-here-1", "login"));
        Assert.NotNull(PasswordPolicy.Problem("aaaaaaaaaaaa", "x"));
        Assert.Null(PasswordPolicy.Problem(Round2Scenarios.TestPassword, "acct-tech"));
    }

    private sealed class FakeInAppPrompt(string password) : IInAppPasswordPrompt
    {
        public int Calls { get; private set; }

        public SignInResult? Verify(DatabaseService db, string login, string caption, string message)
        {
            Calls++;
            return db.VerifyUserPassword(login, password);
        }
    }

    private sealed class NoWindowsPrompt : IReauthenticator
    {
        public ReauthResult Prompt(string expectedLogin, string caption, string message) =>
            throw new InvalidOperationException("The Windows prompt must not be used with HemoIQ accounts.");
    }

    [Fact]
    public void Reauthentication_UsesTheHemoIQPassword_WhenAccountsAreOn()
    {
        using var iso = new IsolatedDatabase(sqlServer: false);
        iso.As("ra-admin", () =>
        {
            iso.Db.SaveUser(new AppUser { Login = "ra-admin", Initials = "RA", Name = "Re Auth", Role = UserRole.Administrator, Active = true });
            iso.Db.SetUserPassword("ra-admin", Round2Scenarios.TestPassword, mustChange: false);
            iso.Db.SetSignInMode(SignInMode.InApp, "Shared PCs");
        });
        var settings = new SettingsProvider();
        settings.Current.RequireReauthentication = true;
        iso.Session.CurrentLogin = "ra-admin";

        var good = new FakeInAppPrompt(Round2Scenarios.TestPassword);
        Assert.True(new ReauthenticationGate(new NoWindowsPrompt(), settings, good).Confirm(iso.Db, "confirm", "specimen", "X").Allowed);
        Assert.Equal(1, good.Calls);
        Assert.NotNull(iso.Session.LastReauthenticatedUtc);

        var bad = new ReauthenticationGate(new NoWindowsPrompt(), settings, new FakeInAppPrompt("wrong-password-1"));
        var decision = bad.Confirm(iso.Db, "confirm", "specimen", "X");
        Assert.False(decision.Allowed);
        Assert.Contains("Nothing was changed", decision.Message);
        Assert.NotEmpty(iso.Db.GetAuditEventsByAction("sign_in_failed"));
    }

    // ── #25 ──────────────────────────────────────────────────────────────

    [Fact]
    public void Signatures_AreRecorded_Shown_AndWithdrawn()
    {
        using var iso = new IsolatedDatabase(sqlServer: false);
        Round2Scenarios.Signatures_AreRecorded_Shown_AndWithdrawn(iso);
    }

    // ── #31 ──────────────────────────────────────────────────────────────

    [Fact]
    public void Archive_CarriesInventory_AndRestoresIt()
    {
        using var iso = new IsolatedDatabase(sqlServer: false);
        var others = new List<IsolatedDatabase>();
        try
        {
            Round2Scenarios.Archive_CarriesInventory_AndRestoresIt(iso.Db, () =>
            {
                var o = new IsolatedDatabase(sqlServer: false);
                others.Add(o);
                return new DatabaseService(o.DbPath, o.Session);
            });
        }
        finally
        {
            foreach (var o in others) o.Dispose();
        }
    }

    // ── #34 ──────────────────────────────────────────────────────────────

    [Fact]
    public void ReportingViews_ExistAndAnswer_WithoutPatientIdentifiers()
    {
        using var iso = new IsolatedDatabase(sqlServer: false);
        Round2Scenarios.SeedForViews(iso.Db);
        var views = Query(iso.DbPath, "SELECT name, sql FROM sqlite_master WHERE type = 'view'");
        Assert.Equal(DatabaseService.ReportingViews.OrderBy(v => v, StringComparer.Ordinal),
            views.Select(v => (string)v["name"]!).OrderBy(v => v, StringComparer.Ordinal));
        foreach (var v in views)
        {
            var sql = ((string)v["sql"]!).ToLowerInvariant();
            foreach (var secret in new[] { "mrn", "name", "date_of_birth", "password", "protected_key", "before_json", "after_json" })
                Assert.DoesNotContain(secret, sql.Replace("_name", "", StringComparison.Ordinal));
        }

        Assert.Equal(2, Query(iso.DbPath, "SELECT * FROM v_identifications").Count);
        var tat = Query(iso.DbPath, "SELECT * FROM v_turnaround WHERE accession_number = 'VW-1'").Single();
        Assert.Equal(6.5, Convert.ToDouble(tat["hours_to_identification"], System.Globalization.CultureInfo.InvariantCulture), 2);
        var antibodies = Query(iso.DbPath, "SELECT antibody FROM v_identified_antibodies ORDER BY antibody").Select(r => (string)r["antibody"]!).ToList();
        Assert.Equal(new[] { "anti-E", "anti-K", "anti-K" }, antibodies);
        var prevalence = Query(iso.DbPath, "SELECT * FROM v_antibody_prevalence WHERE antibody = 'anti-K'").Single();
        Assert.Equal(2L, Convert.ToInt64(prevalence["specimens"], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("2026-12", prevalence["identified_month"]);
        Assert.NotEmpty(Query(iso.DbPath, "SELECT * FROM v_audit_summary WHERE action = 'confirm_final_call'"));
    }
}
