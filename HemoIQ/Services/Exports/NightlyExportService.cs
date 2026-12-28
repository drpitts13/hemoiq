using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HemoIQ.Data;

namespace HemoIQ.Services.Exports
{
    /// <summary>What one nightly run wrote (or why it wrote nothing).</summary>
    public sealed record NightlyExportResult(DateTime Day, IReadOnlyList<string> Files, string? Skipped, string? Error)
    {
        public bool Written => Files.Count > 0 && Error == null;
    }

    /// <summary>
    /// The in-app nightly export (#33): once the hour set in Preferences has passed, writes the previous
    /// day's identifications, turnaround and prevalence as CSV files to the nightly export folder.
    /// A day is exported once: when its identifications file is already there (from this or another
    /// workstation) nothing is written. Each run is audited as <see cref="AuditAction"/>. Never in the
    /// training workspace. For exports while HemoIQ is closed, schedule <c>HemoIQ.exe --export</c> in
    /// Windows Task Scheduler instead.
    /// </summary>
    public sealed class NightlyExportService
    {
        public const string AuditAction = "scheduled_export";
        public const string FilePrefix = "HemoIQ-";

        private readonly DatabaseService _db;
        private readonly ISettingsProvider _settings;
        private readonly Func<DateTime> _clock;

        public NightlyExportService(DatabaseService db, ISettingsProvider settings, Func<DateTime>? clock = null)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _clock = clock ?? (() => DateTime.Now);
        }

        public bool IsEnabled => !_db.IsTrainingDatabase && !string.IsNullOrWhiteSpace(_settings.Current.NightlyExportFolder);

        /// <summary>The file name for one kind and day, such as HemoIQ-identifications-2026-12-27.csv.</summary>
        public static string FileName(DataExportKind kind, DateTime day) =>
            FilePrefix + DataExportService.KindName(kind) + "-" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".csv";

        /// <summary>Runs the export of yesterday when it is due and not yet written; otherwise returns why not.</summary>
        public NightlyExportResult RunIfDue()
        {
            var now = _clock();
            var day = now.Date.AddDays(-1);
            if (!IsEnabled) return new NightlyExportResult(day, Array.Empty<string>(), "Nightly export is off.", null);
            if (now.Hour < _settings.Current.NightlyExportHour)
                return new NightlyExportResult(day, Array.Empty<string>(), "Not yet time.", null);
            var folder = _settings.Current.NightlyExportFolder.Trim();
            if (File.Exists(Path.Combine(folder, FileName(DataExportKind.Identifications, day))))
                return new NightlyExportResult(day, Array.Empty<string>(), "Already exported.", null);
            return Run(day);
        }

        /// <summary>Writes the three files for <paramref name="day"/> (replacing them) and audits the run.</summary>
        public NightlyExportResult Run(DateTime day)
        {
            DataExportService.EnsureExportable(_db);
            var folder = _settings.Current.NightlyExportFolder.Trim();
            var written = new List<string>();
            var rows = new Dictionary<string, int>(StringComparer.Ordinal);
            try
            {
                if (folder.Length == 0 || !Directory.Exists(folder))
                    throw new DirectoryNotFoundException($"The nightly export folder {folder} does not exist or cannot be reached.");
                // Identifications last: its file marks the day as done.
                foreach (var kind in new[] { DataExportKind.Turnaround, DataExportKind.Prevalence, DataExportKind.Identifications })
                {
                    var name = FileName(kind, day);
                    rows[DataExportService.KindName(kind)] = DataExportService.Write(_db, kind, day, day, Path.Combine(folder, name), _clock());
                    written.Add(name);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                AppLog.Error($"Nightly export of {day:yyyy-MM-dd} failed", ex);
                _db.AppendAudit(AuditAction, "export", null, "Failed: " + Truncate(ex.Message, 250),
                    afterJson: System.Text.Json.JsonSerializer.Serialize(new { day = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), files = written }));
                return new NightlyExportResult(day, written, null, ex.Message);
            }
            _db.AppendAudit(AuditAction, "export", null, null,
                afterJson: System.Text.Json.JsonSerializer.Serialize(new { day = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), files = written, rows }));
            AppLog.Info($"Nightly export of {day:yyyy-MM-dd} written to {folder}");
            return new NightlyExportResult(day, written, null, null);
        }

        private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
    }
}
