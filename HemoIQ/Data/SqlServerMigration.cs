using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;

namespace HemoIQ.Data
{
    /// <summary>What the move found and did, table by table.</summary>
    public sealed class MigrationReport
    {
        public bool Committed { get; set; }
        public string SourcePath { get; set; } = "";
        public string? BackupPath { get; set; }
        public string Target { get; set; } = "";
        public List<(string Table, long Rows)> Tables { get; } = new();
        public int ArtifactsStored { get; set; }
        public List<string> ArtifactsMissing { get; } = new();
        public List<string> Notes { get; } = new();
        public bool LabSettingsCopied { get; set; }
        public TimeSpan Duration { get; set; }

        public long TotalRows => Tables.Sum(t => t.Rows);

        public string ToText()
        {
            var sb = new StringBuilder();
            sb.AppendLine(Committed
                ? "The database was moved to SQL Server."
                : "Test move completed without errors. Nothing was saved in SQL Server: the copy was rolled back.");
            sb.AppendLine($"From: {SourcePath}");
            sb.AppendLine($"To:   {Target}");
            if (BackupPath != null) sb.AppendLine($"Backup of the SQLite file: {BackupPath}");
            sb.AppendLine();
            sb.AppendLine("Rows copied and checked against the original:");
            foreach (var (table, rows) in Tables)
                sb.AppendLine($"  {table,-28} {rows,10:N0}");
            sb.AppendLine($"  {"Total",-28} {TotalRows,10:N0}");
            sb.AppendLine();
            sb.AppendLine($"Import source files stored in the database: {ArtifactsStored}");
            if (ArtifactsMissing.Count > 0)
            {
                sb.AppendLine($"Import source files not found or not matching their stored hash ({ArtifactsMissing.Count}); " +
                              "Import artifact will show these as missing:");
                foreach (var m in ArtifactsMissing) sb.AppendLine($"  {m}");
            }
            sb.AppendLine(LabSettingsCopied
                ? "Lab-wide Preferences: copied from this workstation."
                : "Lab-wide Preferences: not copied; the first workstation to connect supplies them.");
            foreach (var n in Notes) sb.AppendLine(n);
            sb.AppendLine($"Time taken: {Duration.TotalSeconds:0.0} s");
            return sb.ToString();
        }
    }

    /// <summary>
    /// Moves a HemoIQ SQLite file into an empty SQL Server database.
    /// <list type="number">
    /// <item>Backs up the SQLite file, brings it to the current layout, and checks its integrity and
    /// foreign keys.</item>
    /// <item>Creates the HemoIQ tables in the SQL Server database if it is empty, and refuses a database
    /// that already holds HemoIQ data.</item>
    /// <item>Copies every table in one transaction, keeping every id, so links between rows, audit
    /// entries and report references stay valid.</item>
    /// <item>Stores each import source file in the database, so every workstation can verify it.</item>
    /// <item>Reads every copied row back and compares it with the original before committing.</item>
    /// </list>
    /// With <c>commit: false</c> it does all of this and then rolls back, as a test of the move.
    /// Nothing in the SQLite file changes apart from the layout upgrade HemoIQ makes whenever it opens it.
    /// </summary>
    public static class SqlServerMigration
    {
        /// <summary>Per-workstation state that is not copied: holds on investigations.</summary>
        private static readonly HashSet<string> NotCopied = new(StringComparer.Ordinal) { "record_leases" };

        public static MigrationReport Run(string sqlitePath, DatabaseTarget target, bool commit,
            string? labSettingsJson = null, string? operatorLogin = null, IProgress<string>? progress = null)
        {
            if (target.Provider != DatabaseProvider.SqlServer)
                throw new ArgumentException("The destination must be a SQL Server database.", nameof(target));
            if (string.IsNullOrWhiteSpace(sqlitePath) || !File.Exists(sqlitePath))
                throw new FileNotFoundException($"The SQLite database {sqlitePath} does not exist.", sqlitePath);

            var watch = Stopwatch.StartNew();
            var report = new MigrationReport { SourcePath = Path.GetFullPath(sqlitePath), Target = target.Describe() };
            void Say(string s) => progress?.Report(s);

            Say("Preparing the SQL Server database...");
            // Creates the schema in an empty database; refuses a newer schema or a database of other tables.
            using (new DatabaseService(target)) { }
            // Refused here before any backup is made; checked again under table locks in the copy transaction.
            using (var probe = new SqlConnection(target.ConnectionString))
            {
                probe.Open();
                using var probeTx = probe.BeginTransaction(IsolationLevel.ReadCommitted);
                RefuseIfNotEmpty(probe, probeTx, DestinationTables(probe, probeTx)
                    .Where(t => t is not "schema_info" and not "record_leases"), lockTables: false);
            }

            if (commit)
            {
                Say("Backing up the SQLite file...");
                report.BackupPath = Backup(report.SourcePath);
            }

            Say("Checking the SQLite file...");
            // Opening it applies HemoIQ's own layout upgrades, so its tables match this version's SQL Server schema.
            using (new DatabaseService(report.SourcePath)) { }
            using var source = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = report.SourcePath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ToString());
            source.Open();
            CheckSource(source);

            using var dest = new SqlConnection(new SqlConnectionStringBuilder(target.ConnectionString)
            {
                ApplicationName = "HemoIQ migration",
            }.ConnectionString);
            dest.Open();
            using var tx = dest.BeginTransaction(IsolationLevel.Serializable);

            var tables = CopyOrder(source);
            var destTables = DestinationTables(dest, tx);
            var unknown = tables.Where(t => !destTables.Contains(t)).ToList();
            if (unknown.Count > 0)
                throw new InvalidOperationException(
                    $"The SQLite file has tables this HemoIQ version does not know: {string.Join(", ", unknown)}. " +
                    "Install the HemoIQ release that created the file and move it from there.");

            RefuseIfNotEmpty(dest, tx, tables.Concat(new[] { "lab_settings", "import_artifacts" }));

            foreach (var table in tables)
            {
                Say($"Copying {table}...");
                var columns = CopyColumns(source, dest, tx, table, report);
                var rows = CopyTable(source, dest, tx, table, columns);
                Say($"Checking {table}...");
                Verify(source, dest, tx, table, columns, rows);
                report.Tables.Add((table, rows));
            }

            Say("Storing import source files...");
            MoveArtifacts(dest, tx, Path.GetDirectoryName(report.SourcePath) ?? ".", report);

            if (!string.IsNullOrWhiteSpace(labSettingsJson))
            {
                Exec(dest, tx, @"INSERT INTO lab_settings (id, version, settings_json, updated_at_utc, updated_by)
                                 VALUES (1, 1, @json, @at, @by)",
                    ("@json", labSettingsJson), ("@at", DateTime.UtcNow.ToString("o")), ("@by", operatorLogin ?? ""));
                report.LabSettingsCopied = true;
            }

            var summary = JsonSerializer.Serialize(new
            {
                source = report.SourcePath,
                backup = report.BackupPath,
                rows = report.Tables.ToDictionary(t => t.Table, t => t.Rows),
                artifacts_stored = report.ArtifactsStored,
                artifacts_missing = report.ArtifactsMissing.Count,
            });
            Exec(dest, tx, @"INSERT INTO audit_events
                                (occurred_at_utc, operator, action, entity_type, entity_id, reason, before_json, after_json)
                             VALUES (@at, @op, 'migrate_database', 'database', @db, @reason, NULL, @after)",
                ("@at", DateTime.UtcNow.ToString("o")), ("@op", operatorLogin ?? ""),
                ("@db", new SqlConnectionStringBuilder(target.ConnectionString).InitialCatalog),
                ("@reason", "Moved from the workstation SQLite database to SQL Server"), ("@after", summary));

            if (commit)
            {
                Say("Saving...");
                tx.Commit();
            }
            else
            {
                tx.Rollback();
            }
            report.Committed = commit;
            report.Duration = watch.Elapsed;
            Say(commit ? "Done." : "Test finished; nothing was saved.");
            return report;
        }

        /// <summary>A consistent copy of the SQLite file beside it, made with SQLite's backup API.</summary>
        private static string Backup(string path)
        {
            var dir = Path.GetDirectoryName(path) ?? ".";
            var backup = Path.Combine(dir,
                $"{Path.GetFileNameWithoutExtension(path)}.before-sqlserver-{DateTime.Now:yyyyMMdd-HHmmss}{Path.GetExtension(path)}");
            using var src = new SqliteConnection($"Data Source={path};Pooling=False");
            using var dst = new SqliteConnection($"Data Source={backup};Pooling=False");
            src.Open();
            dst.Open();
            src.BackupDatabase(dst);
            return backup;
        }

        private static void CheckSource(SqliteConnection source)
        {
            using (var cmd = source.CreateCommand())
            {
                cmd.CommandText = "PRAGMA integrity_check";
                var problems = new List<string>();
                using var r = cmd.ExecuteReader();
                while (r.Read()) problems.Add(r.GetString(0));
                if (problems.Count != 1 || problems[0] != "ok")
                    throw new InvalidOperationException(
                        "The SQLite file failed its integrity check, so it was not moved: " +
                        string.Join("; ", problems.Take(5)));
            }
            using (var cmd = source.CreateCommand())
            {
                cmd.CommandText = "PRAGMA foreign_key_check";
                var orphans = new Dictionary<string, int>(StringComparer.Ordinal);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var t = r.GetString(0) + " (refers to " + r.GetString(2) + ")";
                    orphans[t] = orphans.GetValueOrDefault(t) + 1;
                }
                if (orphans.Count > 0)
                    throw new InvalidOperationException(
                        "The SQLite file has rows that refer to records that no longer exist, which SQL Server " +
                        "would refuse: " + string.Join("; ", orphans.Select(o => $"{o.Value} in {o.Key}")) +
                        ". Restore an earlier backup of the file, or ask support to repair it, and try again.");
            }
        }

        /// <summary>Tables in an order where every referenced table comes first.</summary>
        private static List<string> CopyOrder(SqliteConnection source)
        {
            var tables = new List<string>();
            using (var cmd = source.CreateCommand())
            {
                cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    if (!NotCopied.Contains(r.GetString(0))) tables.Add(r.GetString(0));
            }
            var refs = tables.ToDictionary(t => t, t =>
            {
                var set = new HashSet<string>(StringComparer.Ordinal);
                using var cmd = source.CreateCommand();
                cmd.CommandText = $"PRAGMA foreign_key_list(\"{t}\")";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var parent = r.GetString(2);
                    if (parent != t) set.Add(parent);
                }
                return set;
            }, StringComparer.Ordinal);

            var ordered = new List<string>();
            var done = new HashSet<string>(StringComparer.Ordinal);
            void Visit(string t, HashSet<string> path)
            {
                if (done.Contains(t) || !refs.ContainsKey(t)) return;
                if (!path.Add(t)) throw new InvalidOperationException($"Circular references between tables at {t}.");
                foreach (var parent in refs[t].OrderBy(p => p, StringComparer.Ordinal)) Visit(parent, path);
                path.Remove(t);
                done.Add(t);
                ordered.Add(t);
            }
            foreach (var t in tables) Visit(t, new HashSet<string>(StringComparer.Ordinal));
            return ordered;
        }

        private static HashSet<string> DestinationTables(SqlConnection dest, SqlTransaction tx)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            using var cmd = new SqlCommand("SELECT name FROM sys.tables WHERE is_ms_shipped = 0", dest, tx);
            using var r = cmd.ExecuteReader();
            while (r.Read()) set.Add(r.GetString(0));
            return set;
        }

        private static void RefuseIfNotEmpty(SqlConnection dest, SqlTransaction tx, IEnumerable<string> tables,
            bool lockTables = true)
        {
            var filled = new List<string>();
            foreach (var t in tables)
            {
                // TABLOCKX + HOLDLOCK: no workstation can add rows until the move commits or rolls back.
                var hint = lockTables ? " WITH (TABLOCKX, HOLDLOCK)" : "";
                using var cmd = new SqlCommand($"SELECT COUNT_BIG(*) FROM [{t}]{hint}", dest, tx)
                {
                    CommandTimeout = 120,
                };
                var n = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                if (n > 0) filled.Add($"{t} ({n:N0})");
            }
            if (filled.Count > 0)
                throw new InvalidOperationException(
                    "The SQL Server database already holds HemoIQ data, so nothing was copied: " +
                    string.Join(", ", filled) + ". The move only fills an empty database. " +
                    "Create a new, empty database and move into that.");
        }

        private sealed record Column(string Name, string SqlType, int? MaxLength, bool Nullable);

        /// <summary>The columns to copy: those in both databases. A source column SQL Server lacks must be empty.</summary>
        private static List<Column> CopyColumns(SqliteConnection source, SqlConnection dest, SqlTransaction tx,
            string table, MigrationReport report)
        {
            var src = new List<string>();
            using (var cmd = source.CreateCommand())
            {
                cmd.CommandText = $"PRAGMA table_info(\"{table}\")";
                using var r = cmd.ExecuteReader();
                while (r.Read()) src.Add(r.GetString(1));
            }

            var destCols = new Dictionary<string, Column>(StringComparer.Ordinal);
            using (var cmd = new SqlCommand(@"
                SELECT COLUMN_NAME, DATA_TYPE, CHARACTER_MAXIMUM_LENGTH, IS_NULLABLE
                FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = @t", dest, tx))
            {
                cmd.Parameters.AddWithValue("@t", table);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    int? max = r.IsDBNull(2) ? null : r.GetInt32(2);
                    if (max == -1) max = null;
                    destCols[r.GetString(0)] = new Column(r.GetString(0), r.GetString(1), max, r.GetString(3) == "YES");
                }
            }

            var columns = new List<Column>();
            foreach (var name in src)
            {
                if (destCols.TryGetValue(name, out var col))
                {
                    columns.Add(col);
                    continue;
                }
                using var cmd = source.CreateCommand();
                cmd.CommandText = $"SELECT COUNT(*) FROM \"{table}\" WHERE \"{name}\" IS NOT NULL";
                var used = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                if (used > 0)
                    throw new InvalidOperationException(
                        $"Column {table}.{name} holds data but does not exist in the SQL Server schema of this HemoIQ version.");
                report.Notes.Add($"Skipped unused legacy column {table}.{name} (empty in every row).");
            }
            return columns;
        }

        private static string Quote(string column) => $"\"{column}\"";

        private const int BatchSize = 5000;

        private static long CopyTable(SqliteConnection source, SqlConnection dest, SqlTransaction tx,
            string table, List<Column> columns)
        {
            var data = new DataTable(table);
            foreach (var c in columns) data.Columns.Add(c.Name, ClrType(c));

            using var bulk = new SqlBulkCopy(dest,
                SqlBulkCopyOptions.KeepIdentity | SqlBulkCopyOptions.KeepNulls |
                SqlBulkCopyOptions.CheckConstraints | SqlBulkCopyOptions.TableLock, tx)
            {
                DestinationTableName = $"[{table}]",
                BulkCopyTimeout = 0,
                BatchSize = BatchSize,
            };
            foreach (var c in columns) bulk.ColumnMappings.Add(c.Name, c.Name);

            long rows = 0;
            using var cmd = source.CreateCommand();
            cmd.CommandText = $"SELECT {string.Join(", ", columns.Select(c => Quote(c.Name)))} FROM \"{table}\"";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                rows++;
                var row = data.NewRow();
                for (var i = 0; i < columns.Count; i++)
                    row[i] = ToDestination(r.GetValue(i), columns[i], table, rows) ?? DBNull.Value;
                data.Rows.Add(row);
                if (data.Rows.Count >= BatchSize) Flush();
            }
            Flush();
            return rows;

            void Flush()
            {
                if (data.Rows.Count == 0) return;
                try
                {
                    bulk.WriteToServer(data);
                }
                catch (SqlException ex)
                {
                    throw new InvalidOperationException($"SQL Server refused rows of {table}: {ex.Message}", ex);
                }
                data.Clear();
            }
        }

        private static Type ClrType(Column c) => c.SqlType switch
        {
            "bigint" or "int" or "smallint" or "tinyint" => typeof(long),
            "float" or "real" => typeof(double),
            "varbinary" or "binary" => typeof(byte[]),
            _ => typeof(string),
        };

        /// <summary>
        /// The value as SQL Server will store it. SQLite lets any column hold any type, so a value is
        /// converted to the column's type here, with a message naming the row, rather than by the server.
        /// </summary>
        private static object? ToDestination(object? value, Column c, string table, long rowNumber)
        {
            if (value == null || value is DBNull) return null;
            var type = ClrType(c);
            try
            {
                if (type == typeof(long))
                    return value switch
                    {
                        long l => l,
                        double d when d == Math.Floor(d) => (long)d,
                        string s when long.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) => l,
                        _ => throw new FormatException("not a whole number"),
                    };
                if (type == typeof(double))
                    return value switch
                    {
                        double d => d,
                        long l => (double)l,
                        string s when double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
                        _ => throw new FormatException("not a number"),
                    };
                if (type == typeof(byte[]))
                    return value as byte[] ?? throw new FormatException("not binary data");
                var text = value switch
                {
                    string s => s,
                    long l => l.ToString(CultureInfo.InvariantCulture),
                    double d => d.ToString("R", CultureInfo.InvariantCulture),
                    byte[] b => Encoding.UTF8.GetString(b),
                    _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
                };
                if (c.MaxLength is int max && text.Length > max)
                    throw new FormatException($"{text.Length} characters, more than the {max} allowed");
                return text;
            }
            catch (FormatException ex)
            {
                var shown = value.ToString() ?? "";
                if (shown.Length > 40) shown = shown[..40] + "…";
                throw new InvalidOperationException(
                    $"Row {rowNumber:N0} of {table}, column {c.Name}: the value \"{shown}\" cannot be stored ({ex.Message}).", ex);
            }
        }

        /// <summary>
        /// Reads the table back from SQL Server and compares it, row for row, with the SQLite original.
        /// The comparison is order-independent: each row is fingerprinted and the sorted fingerprints compared.
        /// </summary>
        private static void Verify(SqliteConnection source, SqlConnection dest, SqlTransaction tx,
            string table, List<Column> columns, long expectedRows)
        {
            var src = new List<string>();
            using (var cmd = source.CreateCommand())
            {
                cmd.CommandText = $"SELECT {string.Join(", ", columns.Select(c => Quote(c.Name)))} FROM \"{table}\"";
                using var r = cmd.ExecuteReader();
                long n = 0;
                while (r.Read())
                {
                    n++;
                    src.Add(Fingerprint(columns.Select((c, i) => ToDestination(r.GetValue(i), c, table, n))));
                }
            }
            var dst = new List<string>();
            using (var cmd = new SqlCommand(
                       $"SELECT {string.Join(", ", columns.Select(c => $"[{c.Name}]"))} FROM [{table}]", dest, tx)
                   { CommandTimeout = 0 })
            {
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    dst.Add(Fingerprint(columns.Select((c, i) => r.IsDBNull(i) ? null : Normalize(r.GetValue(i)))));
            }
            if (src.Count != expectedRows || dst.Count != src.Count)
                throw new InvalidOperationException(
                    $"Check failed for {table}: {src.Count:N0} rows in SQLite, {dst.Count:N0} in SQL Server. Nothing was saved.");
            src.Sort(StringComparer.Ordinal);
            dst.Sort(StringComparer.Ordinal);
            for (var i = 0; i < src.Count; i++)
                if (!string.Equals(src[i], dst[i], StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        $"Check failed for {table}: a copied row differs from the original. Nothing was saved.");
        }

        private static object? Normalize(object value) => value switch
        {
            int i => (long)i,
            short s => (long)s,
            byte b => (long)b,
            float f => (double)f,
            _ => value,
        };

        private static string Fingerprint(IEnumerable<object?> values)
        {
            var sb = new StringBuilder();
            foreach (var v in values)
            {
                sb.Append(v switch
                {
                    null => "N",
                    long l => "i" + l.ToString(CultureInfo.InvariantCulture),
                    double d => "r" + d.ToString("R", CultureInfo.InvariantCulture),
                    byte[] b => "b" + Convert.ToBase64String(b),
                    string s => "s" + s.Length.ToString(CultureInfo.InvariantCulture) + ":" + s,
                    _ => "o" + Convert.ToString(v, CultureInfo.InvariantCulture),
                });
                sb.Append('\u001f');
            }
            return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))) + sb.Length;
        }

        /// <summary>
        /// Stores each panel's import source file in the database and points the panel at it. A file that is
        /// missing, or whose content no longer matches the hash recorded at import, is left as it was and listed.
        /// </summary>
        private static void MoveArtifacts(SqlConnection dest, SqlTransaction tx, string sourceDirectory, MigrationReport report)
        {
            var panels = new List<(long Id, string Name, string Path, string? Sha)>();
            using (var cmd = new SqlCommand(@"
                SELECT panel_id, name, source_artifact_path, source_sha256 FROM panels
                WHERE source_artifact_path IS NOT NULL AND source_artifact_path <> ''", dest, tx))
            {
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    panels.Add((r.GetInt64(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3)));
            }

            var stored = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in panels)
            {
                if (ImportArtifactReference.TryParse(p.Path, out _, out _)) continue;
                var path = Path.IsPathRooted(p.Path) ? p.Path : Path.Combine(sourceDirectory, p.Path);
                if (!File.Exists(path))
                {
                    report.ArtifactsMissing.Add($"{p.Name} (panel #{p.Id}): {p.Path} not found");
                    continue;
                }
                var bytes = File.ReadAllBytes(path);
                var sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                if (!string.IsNullOrWhiteSpace(p.Sha) && !string.Equals(p.Sha.Trim(), sha, StringComparison.OrdinalIgnoreCase))
                {
                    report.ArtifactsMissing.Add($"{p.Name} (panel #{p.Id}): {p.Path} has changed since import (hash differs)");
                    continue;
                }
                var name = Path.GetFileName(path);
                if (stored.Add(sha))
                    Exec(dest, tx, @"INSERT INTO import_artifacts (sha256, file_name, content, stored_at_utc)
                                     SELECT @sha, @name, @content, @at
                                     WHERE NOT EXISTS (SELECT 1 FROM import_artifacts WHERE sha256 = @sha)",
                        ("@sha", sha), ("@name", name), ("@content", bytes), ("@at", DateTime.UtcNow.ToString("o")));
                Exec(dest, tx, "UPDATE panels SET source_artifact_path = @ref WHERE panel_id = @id",
                    ("@ref", ImportArtifactReference.Create(sha, name)), ("@id", p.Id));
                report.ArtifactsStored++;
            }
        }

        private static void Exec(SqlConnection dest, SqlTransaction tx, string sql, params (string Name, object? Value)[] args)
        {
            using var cmd = new SqlCommand(sql, dest, tx) { CommandTimeout = 0 };
            foreach (var (name, value) in args)
                cmd.Parameters.Add(new SqlParameter(name, value ?? DBNull.Value));
            cmd.ExecuteNonQuery();
        }
    }
}
