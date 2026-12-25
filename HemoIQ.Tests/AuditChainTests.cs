using HemoIQ.Data;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using Microsoft.Data.Sqlite;

namespace HemoIQ.Tests;

/// <summary>Tamper-evident audit log (#15): the hash chain, its verification and the migration that chains old rows.</summary>
public class AuditChainTests
{
    private static void Raw(string path, string sql)
    {
        using var conn = new SqliteConnection($"Data Source={path};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    /// <summary>A database with a handful of audited changes.</summary>
    private static IsolatedDatabase WithHistory()
    {
        var iso = new IsolatedDatabase();
        iso.Db.AddSpecimen("AU-1", "serum", null);
        iso.Db.AddSpecimen("AU-2", "serum", null);
        iso.Db.SetSpecimenFinalCall("AU-1", "anti-E", "pattern fits", "DP");
        iso.Db.AppendAudit("note", "specimen", "AU-2", "a reason with ünïcode and \"quotes\"", "{\"a\":1}", "{\"a\":2}");
        iso.Db.AddSpecimen("AU-3", "plasma", null);
        Assert.True(iso.Db.GetAuditChain().Count >= 5);
        return iso;
    }

    private static long IdOf(IsolatedDatabase iso, int index) => iso.Db.GetAuditChain()[index].Id;

    [Fact]
    public void IntactChain_Verifies_AndEveryRowIsHashed()
    {
        using var iso = WithHistory();
        var chain = iso.Db.GetAuditChain();
        Assert.All(chain, e => Assert.Matches("^[0-9a-f]{64}$", e.RowHash));
        Assert.Equal("", chain[0].PrevHash);
        for (var i = 1; i < chain.Count; i++) Assert.Equal(chain[i - 1].RowHash, chain[i].PrevHash);

        var result = AuditChain.Verify(iso.Db);
        Assert.True(result.Intact, result.Summary);
        Assert.Equal(chain.Count, result.Entries);
        Assert.Equal(chain.Count, result.VerifiedEntries);
        Assert.Contains("all", result.Summary);
    }

    [Fact]
    public void EditingARowsText_IsDetected_AtThatRow()
    {
        using var iso = WithHistory();
        var target = IdOf(iso, 2);
        Raw(iso.DbPath, $"UPDATE audit_events SET reason = 'nothing to see' WHERE id = {target}");
        var result = AuditChain.Verify(iso.Db);
        Assert.False(result.Intact);
        Assert.Equal(target, result.FirstBadId);
        Assert.Equal(2, result.VerifiedEntries);
        Assert.Contains("changed after it was written", result.Problem);
    }

    [Fact]
    public void EditingTheOperatorOrJson_IsDetected()
    {
        using var iso = WithHistory();
        var target = IdOf(iso, 3);
        Raw(iso.DbPath, $"UPDATE audit_events SET after_json = '{{\"a\":3}}' WHERE id = {target}");
        Assert.Equal(target, AuditChain.Verify(iso.Db).FirstBadId);
    }

    [Fact]
    public void DeletingAMiddleRow_IsDetected_AtTheNextRow()
    {
        using var iso = WithHistory();
        var deleted = IdOf(iso, 2);
        var next = IdOf(iso, 3);
        Raw(iso.DbPath, $"DELETE FROM audit_events WHERE id = {deleted}");
        var result = AuditChain.Verify(iso.Db);
        Assert.False(result.Intact);
        Assert.Equal(next, result.FirstBadId);
        Assert.Contains("deleted or inserted", result.Problem);
    }

    [Fact]
    public void DeletingTheFirstOrTheNewestRows_IsDetected()
    {
        using (var iso = WithHistory())
        {
            Raw(iso.DbPath, $"DELETE FROM audit_events WHERE id = {IdOf(iso, 0)}");
            var result = AuditChain.Verify(iso.Db);
            Assert.False(result.Intact);
            Assert.Contains("earlier entries were deleted", result.Problem);
        }
        using (var iso = WithHistory())
        {
            var chain = iso.Db.GetAuditChain();
            Raw(iso.DbPath, $"DELETE FROM audit_events WHERE id = {chain[^1].Id}");
            var result = AuditChain.Verify(iso.Db);
            Assert.False(result.Intact);
            Assert.Null(result.FirstBadId);
            Assert.Contains("newest entries were deleted", result.Problem);
        }
    }

    [Fact]
    public void InsertingARowWithSql_IsDetected()
    {
        using var iso = WithHistory();
        Raw(iso.DbPath, "INSERT INTO audit_events (occurred_at_utc, operator, action) VALUES ('2026-01-01T00:00:00Z', 'intruder', 'confirm_final_call')");
        var result = AuditChain.Verify(iso.Db);
        Assert.False(result.Intact);
        Assert.Contains("added outside HemoIQ", result.Problem);
        Assert.Equal(iso.Db.GetAuditChain()[^1].Id, result.FirstBadId);
    }

    [Fact]
    public void InsertingARowWithAForgedHash_IsDetected()
    {
        using var iso = WithHistory();
        var chain = iso.Db.GetAuditChain();
        // Copy a row's hashes onto a new row between existing ones: its prev is right, its own hash is not.
        Raw(iso.DbPath, $"INSERT INTO audit_events (occurred_at_utc, operator, action, prev_hash, row_hash) " +
                        $"VALUES ('2026-01-01T00:00:00Z', 'intruder', 'x', '{chain[^1].RowHash}', '{new string('a', 64)}')");
        var result = AuditChain.Verify(iso.Db);
        Assert.False(result.Intact);
        Assert.Contains("changed after it was written", result.Problem);
    }

    [Fact]
    public void Verification_IsRecorded_WithCountsButNoContent()
    {
        using var iso = WithHistory();
        var result = AuditChain.Verify(iso.Db);
        AuditChain.Record(iso.Db, result);
        var entry = Assert.Single(iso.Db.GetAuditEventsByAction(AuditChain.VerifyAuditAction));
        Assert.Contains("\"intact\":true", entry.AfterJson);
        Assert.Contains($"\"entries\":{result.Entries}", entry.AfterJson);
        // The record of the check is itself chained.
        Assert.True(AuditChain.Verify(iso.Db).Intact);
    }

    [Fact]
    public void ConsistencyReport_ListsABrokenChain_AsOneFinding()
    {
        using var iso = WithHistory();
        Assert.DoesNotContain(ConsistencyReport.Run(iso.Db, DateTime.Now).Findings, f => f.Title.StartsWith("Audit log", StringComparison.Ordinal));
        Raw(iso.DbPath, $"UPDATE audit_events SET operator = 'someone else' WHERE id = {IdOf(iso, 1)}");
        var report = ConsistencyReport.Run(iso.Db, DateTime.Now);
        var finding = Assert.Single(report.Findings, f => f.Title.StartsWith("Audit log", StringComparison.Ordinal));
        Assert.Contains("hash chain broken", finding.Title);
        Assert.Contains("FAILED", report.Text);
    }

    [Fact]
    public void Migration_ChainsPreExistingRows_OfAnOldDatabase()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hemoiq-auditchain-{Guid.NewGuid():N}.db");
        try
        {
            // An old database (no user_version): the original audit table with three rows.
            Raw(path, @"
                CREATE TABLE audit_events (
                    id INTEGER PRIMARY KEY AUTOINCREMENT, occurred_at_utc TEXT NOT NULL, operator TEXT NOT NULL,
                    action TEXT NOT NULL, entity_type TEXT, entity_id TEXT, reason TEXT, before_json TEXT, after_json TEXT);
                INSERT INTO audit_events (occurred_at_utc, operator, action, entity_type, entity_id, reason)
                    VALUES ('2025-01-01T08:00:00Z', 'tech', 'add_specimen', 'specimen', 'OLD-1', NULL),
                           ('2025-01-02T08:00:00Z', 'tech', 'confirm_final_call', 'specimen', 'OLD-1', NULL),
                           ('2025-01-03T08:00:00Z', 'sup', 'supervisor_review', 'specimen', 'OLD-1', 'checked');");
            using var db = new DatabaseService(path);
            Assert.Equal(DatabaseService.LatestSchemaVersion, db.SchemaVersion);
            var chain = db.GetAuditChain();
            Assert.Equal("add_specimen", chain[0].Action);
            Assert.Equal("", chain[0].PrevHash);
            Assert.All(chain, e => Assert.False(string.IsNullOrEmpty(e.RowHash)));
            // The old rows, then the schema_migration entries the upgrade wrote, all in one chain.
            Assert.Contains(chain, e => e.Action == "schema_migration");
            var result = AuditChain.Verify(db);
            Assert.True(result.Intact, result.Summary);
            Assert.Equal(chain.Count, result.Entries);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try { File.Delete(path); } catch (IOException) { }
        }
    }

    [Fact]
    public void Hash_DependsOnEveryField_AndThePreviousHash()
    {
        var e = new HemoIQ.Models.AuditChainEntry
        {
            Id = 7, OccurredAtUtc = "t", Operator = "op", Action = "a", EntityType = "s", EntityId = "1",
            Reason = "r", BeforeJson = "{}", AfterJson = "{}",
        };
        var h = AuditChain.Hash(e, "prev");
        Assert.NotEqual(h, AuditChain.Hash(e, "other"));
        Assert.NotEqual(h, AuditChain.Hash(new HemoIQ.Models.AuditChainEntry
        {
            Id = 7, OccurredAtUtc = "t", Operator = "op", Action = "a", EntityType = "s", EntityId = "1",
            Reason = "r", BeforeJson = "{}", AfterJson = null,
        }, "prev"));
        // Field boundaries are unambiguous: moving text between fields changes the hash.
        Assert.NotEqual(
            AuditChain.Hash(new HemoIQ.Models.AuditChainEntry { Id = 1, Operator = "ab", Action = "c" }, ""),
            AuditChain.Hash(new HemoIQ.Models.AuditChainEntry { Id = 1, Operator = "a", Action = "bc" }, ""));
    }
}
