using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using HemoIQ.Data;
using HemoIQ.Models;
using Microsoft.Data.Sqlite;

namespace HemoIQ.Services
{
    /// <summary>The outcome of one backup and its test restore.</summary>
    public sealed record BackupResult(
        bool Success,
        string? FilePath,
        long FileBytes,
        long LiveBytes,
        IReadOnlyDictionary<string, long> Counts,
        IReadOnlyList<string> DeletedOldBackups,
        string Message);

    /// <summary>The last backup as recorded in the audit log, for Preferences, the Tools menu and the Worklist.</summary>
    public sealed record BackupStatus(DateTime? LastAttemptUtc, bool LastSucceeded, DateTime? LastSuccessUtc, string Text, bool IsProblem);

    /// <summary>
    /// Scheduled and manual backups (#18). A backup is a consistent copy made with SQLite's online
    /// backup (<see cref="DatabaseService.BackupTo"/>) to <c>&lt;database&gt;_yyyy-MM-dd_HHmmss.db</c>
    /// in the backup folder, followed by a test restore: the copy is opened read-only, PRAGMA
    /// integrity_check must say ok, and the row counts of the main tables must equal the live
    /// database's at the moment of the copy. The outcome is audited (<c>backup_completed</c> with
    /// sizes and counts, or <c>backup_failed</c> with the reason). Only after a verified backup are
    /// backups beyond the retention count deleted, and only files in the backup folder whose names
    /// match this database's backup pattern. Stateless; the last outcome is read back from the audit log.
    /// </summary>
    public static class BackupService
    {
        public const string CompletedAction = "backup_completed";
        public const string FailedAction = "backup_failed";

        /// <summary>A failed automatic backup is retried after this long, not only after the full interval.</summary>
        public static readonly TimeSpan RetryAfterFailure = TimeSpan.FromHours(1);

        /// <summary>Grace beyond the interval before a backup counts as overdue.</summary>
        public static readonly TimeSpan OverdueGrace = TimeSpan.FromHours(2);

        public static string DefaultFolder => Path.Combine(AppDataPaths.Root, "backups");

        public static string ResolveFolder(LabSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            return string.IsNullOrWhiteSpace(settings.BackupFolder) ? DefaultFolder : settings.BackupFolder.Trim();
        }

        /// <summary>
        /// The backup status on SQL Server (#44). HemoIQ makes no backups of a server database: backups,
        /// log backups, point-in-time restore and restore tests are the database administrator's job,
        /// and an extra BACKUP DATABASE from a workstation would need server-side paths and backup
        /// permissions and could disturb the server's backup chain.
        /// </summary>
        public static string SqlServerBackupText(DatabaseService db) =>
            $"The database is on {db.DatabaseDisplayName}. HemoIQ makes no scheduled backups of a SQL Server database: " +
            "scheduled backups and restore tests are the database administrator's job (see SQL Server setup in Help). " +
            "Tools > Back Up Now makes an extra copy-only backup on the server and verifies it.";

        /// <summary>Backup file names start with the database file's name, so two databases can share a folder.</summary>
        public static string FilePrefix(DatabaseService db) => Path.GetFileNameWithoutExtension(db.DbPath);

        public static string FileName(string prefix, DateTime localTime) =>
            $"{prefix}_{localTime.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture)}.db";

        /// <summary>Matches only this database's backup files: prefix, timestamp, optional -n, ".db".</summary>
        public static Regex NamePattern(string prefix) =>
            new("^" + Regex.Escape(prefix) + @"_\d{4}-\d{2}-\d{2}_\d{6}(?:-\d+)?\.db$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// Backs up, verifies, applies retention and records the outcome. Never throws for an I/O
        /// or database problem: the failure is returned and audited.
        /// </summary>
        /// <param name="scheduled">False for Tools > Back Up Now, which needs Record results once users are registered.</param>
        public static BackupResult RunBackup(DatabaseService db, LabSettings settings, DateTime nowLocal, bool scheduled)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(settings);
            if (!scheduled) AccessControl.Demand(db, Permission.RecordResults);
            if (db.IsSqlServer)
                return scheduled
                    ? new BackupResult(false, null, 0, 0, new Dictionary<string, long>(), [], SqlServerBackupText(db))
                    : RunSqlServerBackup(db, nowLocal);
            // A training workspace holds known-answer cases only and is deleted afterwards: never back it up
            // (its copies would sit beside, and count against, the laboratory database's backups).
            if (db.IsTrainingDatabase)
                return new BackupResult(false, null, 0, 0, new Dictionary<string, long>(), [],
                    "Training mode: the training workspace is not backed up.");
            string? path = null;
            try
            {
                var folder = ResolveFolder(settings);
                Directory.CreateDirectory(folder);
                var prefix = FilePrefix(db);
                path = Path.Combine(folder, FileName(prefix, nowLocal));
                for (var n = 1; File.Exists(path); n++)
                    path = Path.Combine(folder, Path.GetFileNameWithoutExtension(FileName(prefix, nowLocal)) + $"-{n}.db");

                var live = db.BackupTo(path);
                var liveBytes = SafeLength(db.DbPath);
                if (Verify(path, live) is string problem)
                    return Fail(db, path, "The test restore failed: " + problem, scheduled);

                var deleted = ApplyRetention(folder, prefix, settings.BackupKeepCount, path);
                var bytes = SafeLength(path);
                var message = $"Backup verified: {Path.GetFileName(path)} ({DatabaseCapacityStatus.FormatBytes(bytes)}); " +
                              $"integrity ok, row counts match ({live.Where(kv => kv.Value >= 0).Sum(kv => kv.Value).ToString("N0", CultureInfo.InvariantCulture)} rows in {live.Count} tables)" +
                              (deleted.Count > 0 ? $"; {deleted.Count} older backup(s) removed." : ".");
                db.AppendAudit(CompletedAction, "database", Path.GetFileName(path), null, afterJson: JsonSerializer.Serialize(new
                {
                    file = path,
                    bytes,
                    liveBytes,
                    integrity = "ok",
                    counts = live,
                    deletedOld = deleted,
                    keep = settings.BackupKeepCount,
                    scheduled,
                }));
                AppLog.Info(message);
                return new BackupResult(true, path, bytes, liveBytes, live, deleted, message);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Data.Common.DbException
                                           or ArgumentException or NotSupportedException or System.Security.SecurityException)
            {
                return Fail(db, path, ex.Message, scheduled);
            }
        }

        /// <summary>
        /// Tools &gt; Back Up Now on SQL Server (#30): a copy-only backup on the server, verified with RESTORE
        /// VERIFYONLY, audited like a SQLite backup. Scheduled backups of a server database stay the database
        /// administrator's (they own the backup chain); a copy-only backup never disturbs it.
        /// </summary>
        public static BackupResult RunSqlServerBackup(DatabaseService db, DateTime nowLocal)
        {
            ArgumentNullException.ThrowIfNull(db);
            try
            {
                var path = db.BackUpSqlServer(db.Connection?.ServerBackupFolder, nowLocal);
                var message = $"SQL Server backup verified: {path} on the database server (copy-only, checksummed; RESTORE VERIFYONLY ok). " +
                              "It does not replace the administrator's scheduled backups.";
                db.AppendAudit(CompletedAction, "database", path, null, afterJson: JsonSerializer.Serialize(new
                {
                    file = path,
                    server = db.DatabaseDisplayName,
                    copyOnly = true,
                    checksum = true,
                    verified = "RESTORE VERIFYONLY",
                    scheduled = false,
                }));
                AppLog.Info(message);
                return new BackupResult(true, path, 0, 0, new Dictionary<string, long>(), [], message);
            }
            catch (Exception ex) when (ex is SqlServerBackupException or System.Data.Common.DbException)
            {
                return Fail(db, null, ex.Message, scheduled: false);
            }
        }

        private static BackupResult Fail(DatabaseService db, string? path, string reason, bool scheduled)
        {
            var message = "Backup FAILED: " + reason;
            AppLog.Info(message + (path == null ? "" : $" ({path})"));
            try
            {
                db.AppendAudit(FailedAction, "database", path == null ? null : Path.GetFileName(path), null,
                    afterJson: JsonSerializer.Serialize(new { file = path, error = reason, scheduled }));
            }
            catch (System.Data.Common.DbException ex)
            {
                AppLog.Error("Could not record the failed backup in the audit log", ex);
            }
            return new BackupResult(false, path, 0, SafeLength(db.DbPath),
                new Dictionary<string, long>(), Array.Empty<string>(), message);
        }

        /// <summary>
        /// The test restore: opens <paramref name="copyPath"/> read-only, runs PRAGMA integrity_check
        /// and compares row counts with <paramref name="live"/>. Returns the problem, or null when the copy is good.
        /// </summary>
        public static string? Verify(string copyPath, IReadOnlyDictionary<string, long> live)
        {
            ArgumentNullException.ThrowIfNull(live);
            if (!File.Exists(copyPath)) return "the backup file was not written.";
            using var conn = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = copyPath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ToString());
            conn.Open();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "PRAGMA integrity_check";
                var result = cmd.ExecuteScalar() as string;
                if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                    return $"integrity_check reported \"{result}\".";
            }
            var copy = DatabaseService.CountRows(conn);
            var differences = live
                .Where(kv => !copy.TryGetValue(kv.Key, out var n) || n != kv.Value)
                .Select(kv => $"{kv.Key} {kv.Value.ToString(CultureInfo.InvariantCulture)} live vs " +
                              $"{(copy.TryGetValue(kv.Key, out var n) ? n.ToString(CultureInfo.InvariantCulture) : "missing")} in the copy")
                .ToList();
            return differences.Count == 0 ? null : "row counts differ: " + string.Join("; ", differences) + ".";
        }

        /// <summary>
        /// Deletes this database's backups in <paramref name="folder"/> beyond the newest
        /// <paramref name="keep"/>, never <paramref name="keepFile"/> and never a file whose name does
        /// not match <see cref="NamePattern"/>. Returns the deleted file names.
        /// </summary>
        public static List<string> ApplyRetention(string folder, string prefix, int keep, string? keepFile = null)
        {
            var pattern = NamePattern(prefix);
            var keepName = keepFile == null ? null : Path.GetFileName(keepFile);
            var backups = Directory.EnumerateFiles(folder)
                .Select(Path.GetFileName)
                .OfType<string>()
                .Where(n => pattern.IsMatch(n))
                .OrderByDescending(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var deleted = new List<string>();
            var kept = 0;
            foreach (var name in backups)
            {
                if (string.Equals(name, keepName, StringComparison.OrdinalIgnoreCase) || kept < Math.Max(1, keep))
                {
                    kept++;
                    continue;
                }
                try
                {
                    File.Delete(Path.Combine(folder, name));
                    deleted.Add(name);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    AppLog.Info($"Old backup {name} not removed: {ex.Message}");
                }
            }
            return deleted;
        }

        private static long SafeLength(string path)
        {
            try { return File.Exists(path) ? new FileInfo(path).Length : 0; }
            catch (IOException) { return 0; }
        }

        private static DateTime? ParseUtc(string? text) =>
            DateTime.TryParse(text, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at) ? at : null;

        /// <summary>The last backup outcome from the audit log.</summary>
        public static BackupStatus Status(DatabaseService db, LabSettings settings, DateTime nowUtc)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(settings);
            if (db.IsSqlServer)
            {
                var lastCopy = db.GetAuditEventsByAction(CompletedAction).LastOrDefault();
                var copyAt = ParseUtc(lastCopy?.OccurredAtUtc);
                return new BackupStatus(copyAt, true, copyAt, SqlServerBackupText(db) +
                    (copyAt is DateTime at ? $" Last copy-only backup: {at.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} ({lastCopy!.EntityId})." : ""),
                    IsProblem: false);
            }
            var events = db.GetAuditEventsByAction(CompletedAction, FailedAction);
            var last = events.LastOrDefault();
            var lastSuccess = events.LastOrDefault(e => e.Action == CompletedAction);
            var lastAt = ParseUtc(last?.OccurredAtUtc);
            var successAt = ParseUtc(lastSuccess?.OccurredAtUtc);
            var interval = settings.BackupIntervalHours;
            static string Local(DateTime? utc) =>
                utc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "";

            if (last == null)
                return new BackupStatus(null, false, null,
                    interval == 0 ? "No backup yet. Automatic backups are off." : "No backup yet; the first automatic backup runs shortly.",
                    IsProblem: false);

            var failed = last.Action == FailedAction;
            var overdue = interval > 0 && successAt != null &&
                          nowUtc - successAt.Value > TimeSpan.FromHours(interval) + OverdueGrace;
            string text;
            if (failed)
            {
                var error = "";
                try
                {
                    using var doc = JsonDocument.Parse(last.AfterJson ?? "{}");
                    if (doc.RootElement.TryGetProperty("error", out var e)) error = e.GetString() ?? "";
                }
                catch (JsonException) { }
                text = $"Last backup FAILED at {Local(lastAt)}: {error}" +
                       (successAt == null ? " No verified backup exists." : $" Last verified backup: {Local(successAt)}.");
            }
            else
            {
                text = $"Last backup: {Local(lastAt)}, verified ({last.EntityId})." +
                       (interval == 0 ? " Automatic backups are off." : "") +
                       (overdue ? " OVERDUE: no verified backup within the interval." : "");
            }
            return new BackupStatus(lastAt, !failed, successAt, text, IsProblem: failed || overdue);
        }

        /// <summary>Whether an automatic backup is due: interval set, and the last attempt older than it (or a failure older than an hour).</summary>
        public static bool IsDue(BackupStatus status, DateTime nowUtc, int intervalHours)
        {
            ArgumentNullException.ThrowIfNull(status);
            if (intervalHours <= 0) return false;
            if (status.LastAttemptUtc == null) return true;
            var since = nowUtc - status.LastAttemptUtc.Value;
            return since >= TimeSpan.FromHours(intervalHours) || (!status.LastSucceeded && since >= RetryAfterFailure);
        }

        /// <summary>Runs an automatic backup when one is due; otherwise null.</summary>
        public static BackupResult? RunIfDue(DatabaseService db, LabSettings settings, DateTime nowUtc)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(settings);
            if (db.IsTrainingDatabase || db.IsSqlServer) return null;
            if (!IsDue(Status(db, settings, nowUtc), nowUtc, settings.BackupIntervalHours)) return null;
            return RunBackup(db, settings, nowUtc.ToLocalTime(), scheduled: true);
        }
    }
}
