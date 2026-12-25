using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using HemoIQ.Data.Providers;
using HemoIQ.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Data.SqlClient;

namespace HemoIQ.Data
{
    /// <summary>The outcome of Tools &gt; Copy SQLite Data to SQL Server (#44).</summary>
    public sealed record DatabaseCopyResult(IReadOnlyDictionary<string, long> Counts, int AuditEntries, string Message);

    /// <summary>
    /// The one-time move of a laboratory's SQLite database into a new, empty SQL Server database
    /// (#44). Runs on the SQL Server side: every table is copied in one transaction (ids kept, so
    /// links and the audit hash chain stay valid), then, before commit, the row count of every table
    /// is compared with the source and the copied audit chain is verified; any difference rolls the
    /// whole copy back. The copy is recorded in the new database's audit log.
    /// </summary>
    public partial class DatabaseService
    {
        public const string CopyFromSqliteAction = "copy_from_sqlite";

        /// <summary>Tables a new SQL Server database already fills (replaced by the source's rows).</summary>
        private static readonly string[] SeededTables = { "role_permissions" };

        /// <summary>
        /// Copies every row of the SQLite database at <paramref name="sqlitePath"/> into this SQL
        /// Server database, which must hold no laboratory data yet. Administrator only.
        /// </summary>
        public DatabaseCopyResult ImportFromSqlite(string sqlitePath, IProgress<string>? progress = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sqlitePath);
            if (!IsSqlServer)
                throw new InvalidOperationException("Copy into a SQL Server database: this database is a SQLite file.");
            AccessControl.DemandAdministrator(this, "copy a SQLite database into SQL Server");
            if (!File.Exists(sqlitePath))
                throw new FileNotFoundException("The SQLite database was not found.", sqlitePath);

            using var source = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = sqlitePath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ToString());
            source.Open();
            var sourceVersion = SqliteScalarLong(source, "PRAGMA user_version");
            if (sourceVersion != LatestSchemaVersion)
                throw new InvalidOperationException(
                    $"The SQLite database is at schema version {sourceVersion.ToString(CultureInfo.InvariantCulture)}, not " +
                    $"{LatestSchemaVersion.ToString(CultureInfo.InvariantCulture)}. Open it once with this version of HemoIQ, then copy.");

            var tables = SqliteTablesInForeignKeyOrder(source);
            var counts = new Dictionary<string, long>(StringComparer.Ordinal);
            var auditEntries = 0;
            RunInTransaction(() =>
            {
                var notEmpty = GetTableNames()
                    .Where(t => !SqlServerOnlyTables.Contains(t) && !SeededTables.Contains(t, StringComparer.Ordinal))
                    .Where(t => CountRows(t) > 0)
                    .ToList();
                if (notEmpty.Count > 0)
                    throw new InvalidOperationException(
                        $"The SQL Server database already holds data ({string.Join(", ", notEmpty)}). " +
                        "Copy only into a new, empty database.");
                foreach (var seeded in SeededTables) ExecNonQuery($"DELETE FROM {seeded}");

                foreach (var table in tables)
                {
                    progress?.Report($"Copying {table}…");
                    counts[table] = BulkCopyTable(source, table);
                }

                // Ids issued by SQLite but no longer present (deleted rows) are never reused.
                foreach (var (table, seq) in SqliteSequences(source))
                {
                    if (table == "audit_events")
                    {
                        using var head = CreateCommand();
                        head.CommandText = $"UPDATE {SqlServerAuditHeadTable} SET last_id = $s WHERE id = 1";
                        head.Parameters.AddWithValue("$s", seq);
                        head.ExecuteNonQuery();
                    }
                    if (SqlServerHasIdentity(table))
                        ExecNonQuery($"IF (SELECT COALESCE(MAX(IDENT_CURRENT(N'{table}')), 0)) < {seq.ToString(CultureInfo.InvariantCulture)} " +
                                     $"DBCC CHECKIDENT (N'{table}', RESEED, {seq.ToString(CultureInfo.InvariantCulture)}) WITH NO_INFOMSGS");
                }

                progress?.Report("Verifying row counts and the audit chain…");
                var differences = new List<string>();
                foreach (var table in tables)
                {
                    var expected = SqliteScalarLong(source, $"SELECT COUNT(*) FROM \"{table}\"");
                    var copied = CountRows(table);
                    if (expected != copied)
                        differences.Add($"{table}: {expected.ToString(CultureInfo.InvariantCulture)} in SQLite, {copied.ToString(CultureInfo.InvariantCulture)} copied");
                }
                if (differences.Count > 0)
                    throw new InvalidOperationException("The copy was rolled back: row counts differ (" + string.Join("; ", differences) + ").");
                var chain = AuditChain.Verify(this);
                if (!chain.Intact)
                    throw new InvalidOperationException("The copy was rolled back: the copied audit log does not verify. " + chain.Problem);
                auditEntries = chain.Entries;

                AppendAudit(CopyFromSqliteAction, "database", DatabaseDisplayName, null, afterJson: JsonSerializer.Serialize(new
                {
                    source = Path.GetFullPath(sqlitePath),
                    counts,
                    auditEntries,
                    auditChain = "intact",
                }));
            });
            var total = counts.Values.Sum();
            return new DatabaseCopyResult(counts, auditEntries,
                $"Copied {total.ToString("N0", CultureInfo.InvariantCulture)} rows in {counts.Count} tables to {DatabaseDisplayName}. " +
                $"Row counts match and the audit log ({auditEntries.ToString("N0", CultureInfo.InvariantCulture)} entries) verifies.");
        }

        private long BulkCopyTable(SqliteConnection source, string table)
        {
            var targetCols = new HashSet<string>(SqlServerColumnNames(table), StringComparer.OrdinalIgnoreCase);
            if (targetCols.Count == 0)
                throw new InvalidOperationException($"The SQL Server database has no table {table}.");
            var cols = SqliteColumns(source, table).Where(targetCols.Contains).ToList();
            using var select = source.CreateCommand();
            select.CommandText = $"SELECT {string.Join(", ", cols.Select(QuoteIdent))} FROM \"{table}\"";
            using var reader = select.ExecuteReader();
            using var bulk = new SqlBulkCopy((SqlConnection)_conn,
                SqlBulkCopyOptions.KeepIdentity | SqlBulkCopyOptions.KeepNulls | SqlBulkCopyOptions.CheckConstraints,
                _sqlTransaction)
            {
                DestinationTableName = SqlServerSql.QuoteIdentifier(table),
                BulkCopyTimeout = 0,
                BatchSize = 5000,
            };
            foreach (var c in cols) bulk.ColumnMappings.Add(c, c);
            bulk.WriteToServer(reader);
            return bulk.RowsCopied;
        }

        private static long SqliteScalarLong(SqliteConnection conn, string sql)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            var v = cmd.ExecuteScalar();
            return v == null || v is DBNull ? 0 : Convert.ToInt64(v, CultureInfo.InvariantCulture);
        }

        private static List<(string Table, long Seq)> SqliteSequences(SqliteConnection conn)
        {
            var list = new List<(string, long)>();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT name, seq FROM sqlite_sequence";
            try
            {
                using var r = cmd.ExecuteReader();
                while (r.Read()) list.Add((r.GetString(0), r.GetInt64(1)));
            }
            catch (SqliteException)
            {
                // No AUTOINCREMENT table has had a row yet.
            }
            return list;
        }

        /// <summary>The source's tables, parents before children (by its foreign keys).</summary>
        private static List<string> SqliteTablesInForeignKeyOrder(SqliteConnection conn)
        {
            var tables = new List<string>();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name";
                using var r = cmd.ExecuteReader();
                while (r.Read()) tables.Add(r.GetString(0));
            }
            var parents = tables.ToDictionary(t => t, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
            foreach (var t in tables)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = $"PRAGMA foreign_key_list(\"{t}\")";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var parent = r.GetString(2);
                    if (parent != t && parents.ContainsKey(parent)) parents[t].Add(parent);
                }
            }
            var ordered = new List<string>();
            var done = new HashSet<string>(StringComparer.Ordinal);
            void Visit(string t, int depth)
            {
                if (done.Contains(t) || depth > tables.Count) return;
                foreach (var p in parents[t].OrderBy(p => p, StringComparer.Ordinal)) Visit(p, depth + 1);
                if (done.Add(t)) ordered.Add(t);
            }
            foreach (var t in tables) Visit(t, 0);
            return ordered;
        }
    }
}
