using System.Text.RegularExpressions;
using HemoIQ.Data;
using HemoIQ.Models;
using Microsoft.Data.Sqlite;

namespace HemoIQ.Tests;

/// <summary>
/// Numbered schema migrations tracked by PRAGMA user_version. A new database and an old one
/// opened by this build must end with the same schema, at the highest migration number.
/// </summary>
public class SchemaMigrationTests
{
    private static string TempPath(string tag) => Path.Combine(Path.GetTempPath(), $"hemoiq-schema-{tag}-{Guid.NewGuid():N}.db");

    private static void TryDelete(string path)
    {
        SqliteConnection.ClearAllPools();
        try { File.Delete(path); } catch (IOException) { }
        try { Directory.Delete(Path.ChangeExtension(path, null) + "-artifacts", recursive: true); } catch (IOException) { }
    }

    private static void Exec(string path, string sql)
    {
        using var conn = new SqliteConnection($"Data Source={path};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static long UserVersion(string path)
    {
        using var conn = new SqliteConnection($"Data Source={path};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA user_version";
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    /// <summary>
    /// A comparable description of the schema: each table, index and trigger with its CREATE
    /// text (whitespace, quotes and IF NOT EXISTS normalized, because a rebuilt table's text
    /// differs only in those), each table's columns in order, and its foreign keys.
    /// </summary>
    private static List<string> DescribeSchema(string path)
    {
        var lines = new List<string>();
        using var conn = new SqliteConnection($"Data Source={path};Pooling=False");
        conn.Open();
        var objects = new List<(string Type, string Name, string? Sql)>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT type, name, sql FROM sqlite_master WHERE name NOT LIKE 'sqlite_%' ORDER BY type, name";
            using var r = cmd.ExecuteReader();
            while (r.Read()) objects.Add((r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2)));
        }
        foreach (var (type, name, sql) in objects)
        {
            lines.Add($"{type} {name}: {Normalize(sql)}");
            if (type != "table") continue;
            foreach (var pragma in new[] { "table_info", "foreign_key_list", "index_list" })
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = $"PRAGMA {pragma}(\"{name}\")";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var values = Enumerable.Range(0, r.FieldCount).Select(i => r.IsDBNull(i) ? "null" : Convert.ToString(r.GetValue(i)));
                    // index_list's first column is a sequence number that depends on creation order.
                    if (pragma == "index_list") values = values.Skip(1);
                    lines.Add($"  {pragma} {name}: {string.Join("|", values)}");
                }
            }
        }
        return lines;
    }

    private static string Normalize(string? sql)
    {
        if (sql == null) return "(auto)";
        var s = sql.Replace("\"", "").Replace("IF NOT EXISTS ", "");
        s = Regex.Replace(s, @"\s+", " ");
        s = Regex.Replace(s, @"\s*([(),])\s*", "$1");
        return s.Trim();
    }

    private static List<string> FreshSchema()
    {
        var path = TempPath("fresh");
        try
        {
            using (new DatabaseService(path)) { }
            return DescribeSchema(path);
        }
        finally { TryDelete(path); }
    }

    private static void AssertSameSchema(List<string> expected, List<string> actual)
    {
        var missing = expected.Except(actual).ToList();
        var extra = actual.Except(expected).ToList();
        Assert.True(missing.Count == 0 && extra.Count == 0 && expected.SequenceEqual(actual),
            "Schema differs from a new database." + Environment.NewLine +
            "Missing: " + string.Join(Environment.NewLine + "  ", missing) + Environment.NewLine +
            "Extra: " + string.Join(Environment.NewLine + "  ", extra));
    }

    [Fact]
    public void Migrations_AreNumberedFromOne_WithoutGaps()
    {
        var numbers = DatabaseService.Migrations.Select(m => m.Number).ToList();
        Assert.Equal(Enumerable.Range(1, numbers.Count), numbers);
        Assert.All(DatabaseService.Migrations, m => Assert.False(string.IsNullOrWhiteSpace(m.Description)));
        Assert.Equal(numbers.Max(), DatabaseService.LatestSchemaVersion);
    }

    [Fact]
    public void NewDatabase_IsAtTheHighestMigrationNumber_WithoutAMigrationAuditEntry()
    {
        var path = TempPath("new");
        try
        {
            using (var db = new DatabaseService(path))
            {
                Assert.Equal(DatabaseService.Migrations.Max(m => m.Number), db.SchemaVersion);
                Assert.Empty(db.GetAuditEventsByAction("schema_migration"));
            }
            Assert.Equal(DatabaseService.LatestSchemaVersion, UserVersion(path));
        }
        finally { TryDelete(path); }
    }

    [Fact]
    public void OriginalShapeDatabase_IsUpgraded_ToTheSameSchemaAsANewOne_KeepingItsData()
    {
        var antigenCols = string.Join(", ", AntigenConstants.Antigens.Select(a => $"{AntigenMapper.GetColumn(a)} TEXT DEFAULT '-'"));
        var path = TempPath("original");
        try
        {
            // The first schema: no patients, audit or snapshot tables, reactions keyed on
            // (specimen, panel, cell) instead of a run, and a users role CHECK without 'readonly'.
            Exec(path, $@"
                CREATE TABLE specimens (accession_number TEXT PRIMARY KEY, type TEXT NOT NULL DEFAULT 'serum',
                    expiration_date TEXT, created_date TEXT NOT NULL);
                CREATE TABLE specimen_antibodies (id INTEGER PRIMARY KEY AUTOINCREMENT, specimen_id TEXT NOT NULL,
                    antibody TEXT NOT NULL, probability REAL NOT NULL,
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE);
                CREATE TABLE specimen_ruleouts (id INTEGER PRIMARY KEY AUTOINCREMENT, specimen_id TEXT NOT NULL,
                    antibody TEXT NOT NULL, ruleout_count INTEGER NOT NULL DEFAULT 0,
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE);
                CREATE TABLE panels (panel_id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL, lot_number TEXT,
                    vendor TEXT, num_cells INTEGER NOT NULL, expiration_date TEXT, include_ac INTEGER DEFAULT 0);
                CREATE TABLE panel_cells (id INTEGER PRIMARY KEY AUTOINCREMENT, panel_id INTEGER NOT NULL,
                    cell_number TEXT NOT NULL, {antigenCols},
                    FOREIGN KEY (panel_id) REFERENCES panels(panel_id) ON DELETE CASCADE);
                CREATE TABLE specimen_panels (id INTEGER PRIMARY KEY AUTOINCREMENT, specimen_id TEXT NOT NULL,
                    panel_id INTEGER NOT NULL,
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE,
                    FOREIGN KEY (panel_id) REFERENCES panels(panel_id) ON DELETE CASCADE,
                    UNIQUE(specimen_id, panel_id));
                CREATE TABLE reactions (reaction_id INTEGER PRIMARY KEY AUTOINCREMENT, specimen_id TEXT NOT NULL,
                    panel_id INTEGER NOT NULL, cell_number TEXT NOT NULL,
                    ""IS"" TEXT DEFAULT 'NT', C37 TEXT DEFAULT 'NT', AHG TEXT DEFAULT 'NT', CC TEXT DEFAULT 'NT',
                    UNIQUE(specimen_id, panel_id, cell_number));
                CREATE TABLE rules (rule_id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL, description TEXT,
                    antibody TEXT NOT NULL, exception_antigen TEXT, heterozygous_ok INTEGER DEFAULT 0,
                    min_ruleout_count INTEGER DEFAULT 3);
                CREATE TABLE users (
                    login TEXT PRIMARY KEY COLLATE NOCASE CHECK (length(login) BETWEEN 1 AND 128),
                    initials TEXT NOT NULL CHECK (length(initials) BETWEEN 1 AND 12),
                    name TEXT,
                    role TEXT NOT NULL CHECK (role IN ('technologist','supervisor','administrator')),
                    active INTEGER NOT NULL DEFAULT 1);
                INSERT INTO specimens (accession_number, type, created_date) VALUES ('OLD-1', 'serum', '2020-01-02');
                INSERT INTO panels (name, lot_number, vendor, num_cells) VALUES ('Old panel', 'L1', 'V', 1);
                INSERT INTO panel_cells (panel_id, cell_number) VALUES (1, '1');
                INSERT INTO specimen_panels (specimen_id, panel_id) VALUES ('OLD-1', 1);
                INSERT INTO reactions (specimen_id, panel_id, cell_number, ""IS"", C37, AHG, CC) VALUES ('OLD-1', 1, '1', '0', '0', '2+', '');
                INSERT INTO users (login, initials, name, role, active) VALUES ('adm', 'AD', 'Admin', 'administrator', 1);");
            Assert.Equal(0, UserVersion(path));

            using (var db = new DatabaseService(path))
            {
                Assert.Equal(DatabaseService.LatestSchemaVersion, db.SchemaVersion);
                var reaction = Assert.Single(db.GetReactions("OLD-1", 1));
                Assert.Equal("2+", reaction.AHG);
                Assert.Equal("adm", Assert.Single(db.GetUsers()).Login);
                Assert.Equal("2020-01-02", db.GetSpecimen("OLD-1")!.CreatedDate);
                // One audit entry per migration applied, in order.
                var audits = db.GetAuditEventsByAction("schema_migration");
                Assert.Equal(
                    DatabaseService.Migrations.Select(m => m.Number.ToString(System.Globalization.CultureInfo.InvariantCulture)).OrderBy(n => n, StringComparer.Ordinal),
                    audits.Select(a => a.EntityId!).OrderBy(n => n, StringComparer.Ordinal));
            }
            AssertSameSchema(FreshSchema(), DescribeSchema(path));
        }
        finally { TryDelete(path); }
    }

    [Fact]
    public void RecentDatabase_MissingColumnsThatMigrationsAdd_IsUpgraded_ToTheSameSchemaAsANewOne()
    {
        var path = TempPath("recent");
        try
        {
            using (new DatabaseService(path)) { }
            // An earlier release: no user_version, and the columns added last to three tables are missing.
            Exec(path, @"
                PRAGMA foreign_keys = OFF;
                PRAGMA user_version = 0;
                ALTER TABLE reactions DROP COLUMN extra_phases;
                ALTER TABLE analysis_snapshots DROP COLUMN additional_testing_json;
                DROP TRIGGER trg_patients_row_version;
                ALTER TABLE patients DROP COLUMN row_version;
                ALTER TABLE patients DROP COLUMN sex;");
            Assert.DoesNotContain(DescribeSchema(path), l => l.Contains("extra_phases", StringComparison.Ordinal));

            using (var db = new DatabaseService(path))
            {
                Assert.Equal(DatabaseService.LatestSchemaVersion, db.SchemaVersion);
                Assert.Equal(DatabaseService.Migrations.Count, db.GetAuditEventsByAction("schema_migration").Count);
            }
            AssertSameSchema(FreshSchema(), DescribeSchema(path));
        }
        finally { TryDelete(path); }
    }

    [Fact]
    public void BaselineDatabase_GainsTheSelectedCellInventoryTable()
    {
        var path = TempPath("baseline");
        try
        {
            using (new DatabaseService(path)) { }
            Exec(path, "DROP TABLE selected_cells; PRAGMA user_version = 1");
            Assert.DoesNotContain(DescribeSchema(path), l => l.Contains("selected_cells", StringComparison.Ordinal));

            using (var db = new DatabaseService(path))
            {
                Assert.Equal(DatabaseService.LatestSchemaVersion, db.SchemaVersion);
                Assert.Empty(db.GetSelectedCells());
                Assert.Contains(db.GetAuditEventsByAction("schema_migration"), a => a.EntityId != "1");
            }
            AssertSameSchema(FreshSchema(), DescribeSchema(path));
        }
        finally { TryDelete(path); }
    }

    [Fact]
    public void CurrentSchemaWithoutAVersion_GetsVersioned_Once()
    {
        var path = TempPath("unversioned");
        try
        {
            using (new DatabaseService(path)) { }
            Exec(path, "PRAGMA user_version = 0");
            var before = DescribeSchema(path);

            using (var db = new DatabaseService(path))
                Assert.Equal(DatabaseService.LatestSchemaVersion, db.SchemaVersion);
            using (var db = new DatabaseService(path))
                Assert.Equal(DatabaseService.Migrations.Count, db.GetAuditEventsByAction("schema_migration").Count);

            AssertSameSchema(before, DescribeSchema(path));
        }
        finally { TryDelete(path); }
    }
}
