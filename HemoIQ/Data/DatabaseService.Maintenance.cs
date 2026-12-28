using System;
using System.Collections.Generic;
using System.Globalization;
using System.Data.Common;
using System.Linq;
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

        /// <summary>
        /// SQL Server (#30): a copy-only full backup (<c>BACKUP DATABASE ... TO DISK WITH COPY_ONLY, CHECKSUM</c>)
        /// to <paramref name="serverFolder"/> on the database server (the instance's default backup directory
        /// when empty), followed by <c>RESTORE VERIFYONLY ... WITH CHECKSUM</c>. COPY_ONLY leaves the
        /// administrator's backup chain (differential base, log chain) untouched. The path is a path on the
        /// server, not on this workstation. Throws <see cref="SqlServerBackupException"/> with a plain message
        /// when the login lacks BACKUP DATABASE permission or the server cannot write the folder.
        /// Returns the backup file path on the server.
        /// </summary>
        public string BackUpSqlServer(string? serverFolder, DateTime nowLocal)
        {
            if (!IsSqlServer) throw new NotSupportedException("BackUpSqlServer is for a SQL Server database; use BackupTo for SQLite.");
            return RunExclusive(() =>
            {
                string folder;
                using (var cmd = CreateCommand())
                {
                    cmd.CommandText = "SELECT CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS NVARCHAR(4000))";
                    folder = string.IsNullOrWhiteSpace(serverFolder)
                        ? cmd.ExecuteScalar() as string ?? ""
                        : serverFolder.Trim();
                }
                if (string.IsNullOrWhiteSpace(folder))
                    throw new SqlServerBackupException(
                        "The SQL Server instance has no default backup folder. Set ServerBackupFolder in database.json " +
                        "to a folder on the database server that the SQL Server service can write.");
                string dbName;
                using (var cmd = CreateCommand())
                {
                    cmd.CommandText = "SELECT DB_NAME()";
                    dbName = (string)cmd.ExecuteScalar()!;
                }
                var safeName = string.Concat(dbName.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
                var separator = folder.Contains('/') && !folder.Contains('\\') ? "/" : "\\";
                var path = folder.TrimEnd('\\', '/') + separator +
                           $"{safeName}_HemoIQ_copyonly_{nowLocal.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture)}.bak";
                try
                {
                    using (var cmd = CreateCommand())
                    {
                        cmd.CommandTimeout = 0;
                        cmd.CommandText = @"
                            DECLARE @sql NVARCHAR(MAX) = N'BACKUP DATABASE ' + QUOTENAME(DB_NAME()) +
                                N' TO DISK = @p WITH COPY_ONLY, CHECKSUM, INIT, NAME = @n';
                            EXEC sp_executesql @sql, N'@p NVARCHAR(4000), @n NVARCHAR(128)', $path, $name;";
                        cmd.Parameters.AddWithValue("$path", path);
                        cmd.Parameters.AddWithValue("$name", "HemoIQ copy-only backup");
                        cmd.ExecuteNonQuery();
                    }
                    using (var cmd = CreateCommand())
                    {
                        cmd.CommandTimeout = 0;
                        cmd.CommandText = "RESTORE VERIFYONLY FROM DISK = $path WITH CHECKSUM";
                        cmd.Parameters.AddWithValue("$path", path);
                        cmd.ExecuteNonQuery();
                    }
                }
                catch (Microsoft.Data.SqlClient.SqlException ex)
                {
                    throw new SqlServerBackupException(SqlServerBackupException.Explain(ex, path), ex);
                }
                return path;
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
