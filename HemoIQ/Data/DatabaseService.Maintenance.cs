using System;
using System.Collections.Generic;
using System.Globalization;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using HemoIQ.Data.Providers;

namespace HemoIQ.Data
{
    /// <summary>Database maintenance: consistent backup copies and row counts for verifying them (#18).</summary>
    public partial class DatabaseService
    {
        /// <summary>The tables whose row counts a backup's test restore compares with the live database.</summary>
        public static readonly IReadOnlyList<string> BackupVerifiedTables = new[]
        {
            "specimens", "patients", "panels", "panel_cells", "panel_runs", "reactions",
            "analysis_snapshots", "rules", "users", "audit_events",
        };

        /// <summary>
        /// Writes a consistent copy of the database to <paramref name="path"/> with SQLite's online
        /// backup, holding the connection gate so no other thread writes meanwhile, and returns the
        /// live row counts of <see cref="BackupVerifiedTables"/> taken under the same gate.
        /// </summary>
        public Dictionary<string, long> BackupTo(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            if (IsSqlServer)
                throw new NotSupportedException(Services.BackupService.SqlServerBackupText(this));
            return RunExclusive(() =>
            {
                using (var destination = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = path,
                    Pooling = false,
                    Mode = SqliteOpenMode.ReadWriteCreate,
                }.ToString()))
                {
                    destination.Open();
                    ((SqliteConnection)_conn).BackupDatabase(destination);
                }
                return CountRows((SqliteConnection)_conn);
            });
        }

        /// <summary>Row counts of <see cref="BackupVerifiedTables"/> on any open connection (a missing table counts -1).</summary>
        public static Dictionary<string, long> CountRows(SqliteConnection connection)
        {
            ArgumentNullException.ThrowIfNull(connection);
            var counts = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var table in BackupVerifiedTables)
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $t";
                cmd.Parameters.AddWithValue("$t", table);
                if (Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) == 0)
                {
                    counts[table] = -1;
                    continue;
                }
                cmd.Parameters.Clear();
                cmd.CommandText = $"SELECT COUNT(*) FROM \"{table}\"";
                counts[table] = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
            return counts;
        }
    }
}
