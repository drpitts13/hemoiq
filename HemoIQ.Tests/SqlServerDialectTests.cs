using System.Text.RegularExpressions;
using HemoIQ.Data;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>
/// The SQL Server translation and schema. These run without a server; the same rules are exercised
/// end to end when the whole suite runs with HEMOIQ_TEST_SQLSERVER.
/// </summary>
public class SqlServerDialectTests
{
    [Theory]
    [InlineData("SELECT * FROM specimens WHERE accession_number = $id", "SELECT * FROM specimens WHERE accession_number = @id")]
    [InlineData("SELECT * FROM panels WHERE lot_number = $lot ORDER BY panel_id LIMIT 1", "SELECT TOP 1 * FROM panels WHERE lot_number = $lot ORDER BY panel_id")]
    [InlineData("SELECT id FROM audit_events ORDER BY id DESC LIMIT $limit", "SELECT TOP (@limit) id FROM audit_events ORDER BY id DESC")]
    [InlineData("SELECT * FROM rules ORDER BY name COLLATE NOCASE", "SELECT * FROM rules ORDER BY name COLLATE Latin1_General_100_CI_AS")]
    [InlineData("ORDER BY CASE WHEN cell_number = 'AC' THEN 999 ELSE CAST(cell_number AS INTEGER) END", "ORDER BY CASE WHEN cell_number = 'AC' THEN 999 ELSE TRY_CAST(cell_number AS INTEGER) END")]
    [InlineData("INSERT INTO rules (name) VALUES ($n); SELECT last_insert_rowid();", "INSERT INTO rules (name) VALUES (@n); SELECT CAST(@@IDENTITY AS BIGINT);")]
    public void Translate_RewritesSqliteSpellings(string sqlite, string expected)
    {
        // Parameters in the expected text are translated too.
        Assert.Equal(expected.Replace("$lot", "@lot"), SqlServerDialect.Translate(sqlite));
    }

    [Theory]
    [InlineData("INSERT OR IGNORE INTO t (a) VALUES (1)")]
    [InlineData("INSERT OR REPLACE INTO t (a) VALUES (1)")]
    [InlineData("INSERT INTO t (a) VALUES (1) ON CONFLICT(a) DO UPDATE SET a = 2")]
    [InlineData("PRAGMA table_info(specimens)")]
    [InlineData("SELECT name FROM sqlite_master")]
    public void Translate_RefusesSqliteOnlyStatements(string sqlite)
    {
        // A statement whose meaning differs must be written for each provider, never guessed at.
        Assert.Throws<NotSupportedException>(() => SqlServerDialect.Translate(sqlite));
    }

    [Fact]
    public void Normalize_GivesSqliteTypes()
    {
        Assert.IsType<long>(SqlServerDialect.Normalize(3));
        Assert.IsType<long>(SqlServerDialect.Normalize((short)3));
        Assert.Equal(1L, SqlServerDialect.Normalize(true));
        Assert.IsType<double>(SqlServerDialect.Normalize(1.5m));
        Assert.Equal("x", SqlServerDialect.Normalize("x"));
    }

    [Fact]
    public void ArtifactReference_RoundTrips()
    {
        var reference = ImportArtifactReference.Create("abc123", "BioRad_45161_abc.pdf");
        Assert.True(ImportArtifactReference.TryParse(reference, out var sha, out var name));
        Assert.Equal("abc123", sha);
        Assert.Equal("BioRad_45161_abc.pdf", name);
        Assert.False(ImportArtifactReference.TryParse(@"C:\artifacts\lot.csv", out _, out _));
    }

    [Fact]
    public void SqlServerSchema_UsesExactComparisonForEveryText_ExceptLogins()
    {
        // SQL Server compares text case-insensitively unless told otherwise. That would merge
        // K with k and C with c (different antigens), so every text column states its collation.
        foreach (var statement in SqlServerSchema.CreateStatements().Where(s => s.StartsWith("CREATE TABLE")))
        {
            var isUsers = statement.StartsWith("CREATE TABLE users ");
            foreach (Match col in Regex.Matches(statement, @"^\s+(""?\w+""?)\s+NVARCHAR\([^)]*\)([^\n]*)$", RegexOptions.Multiline))
            {
                var rest = col.Groups[2].Value;
                var expected = isUsers && col.Groups[1].Value == "login"
                    ? SqlServerDialect.CaseInsensitiveCollation
                    : SqlServerDialect.CaseSensitiveCollation;
                Assert.True(rest.Contains("COLLATE " + expected), $"{col.Groups[1].Value} must use {expected}: {col.Value.Trim()}");
            }
        }
    }
}

/// <summary>
/// The two providers must hold the same data. SQLite reaches its shape by migrating old files and
/// SQL Server is created at the current shape, so a column added to one and not the other fails here.
/// </summary>
public class SchemaParityTests
{
    private static Dictionary<string, HashSet<string>> SqlServerColumns()
    {
        var result = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var statement in SqlServerSchema.CreateStatements())
        {
            var table = Regex.Match(statement, @"^CREATE TABLE (\w+)");
            if (!table.Success) continue;
            var cols = new HashSet<string>(StringComparer.Ordinal);
            foreach (var line in statement.Split('\n').Skip(1))
            {
                var m = Regex.Match(line, @"^\s+""?(\w+)""?\s");
                if (!m.Success) continue;
                if (m.Groups[1].Value is "CONSTRAINT" or "PRIMARY") continue;
                cols.Add(m.Groups[1].Value);
            }
            result[table.Groups[1].Value] = cols;
        }
        return result;
    }

    private static Dictionary<string, HashSet<string>> SqliteColumns()
    {
        var path = Path.Combine(Path.GetTempPath(), $"parity_{Guid.NewGuid():N}.db");
        try
        {
            using (new DatabaseService(path)) { }
            var result = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False");
            conn.Open();
            var tables = new List<string>();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'";
                using var r = cmd.ExecuteReader();
                while (r.Read()) tables.Add(r.GetString(0));
            }
            foreach (var t in tables)
            {
                var cols = new HashSet<string>(StringComparer.Ordinal);
                using var cmd = conn.CreateCommand();
                cmd.CommandText = $"PRAGMA table_info({t})";
                using var r = cmd.ExecuteReader();
                while (r.Read()) cols.Add(r.GetString(1));
                result[t] = cols;
            }
            return result;
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { File.Delete(path); } catch { /* best effort */ }
        }
    }

    [Fact]
    public void SqliteAndSqlServer_HaveTheSameTablesAndColumns()
    {
        var sqlite = SqliteColumns();
        var sqlServer = SqlServerColumns();
        foreach (var only in SqlServerSchema.SqlServerOnlyTables) sqlServer.Remove(only);

        Assert.Equal(sqlite.Keys.OrderBy(k => k, StringComparer.Ordinal), sqlServer.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var (table, cols) in sqlite)
        {
            var missing = cols.Except(sqlServer[table]).ToList();
            var extra = sqlServer[table].Except(cols).ToList();
            Assert.True(missing.Count == 0 && extra.Count == 0,
                $"{table}: add to SqlServerSchema (and raise CurrentVersion with an upgrade step): [{string.Join(", ", missing)}]; " +
                $"only on SQL Server: [{string.Join(", ", extra)}]");
        }
    }
}
