using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.Services.Exports
{
    /// <summary>What a command-line or nightly export writes.</summary>
    public enum DataExportKind
    {
        /// <summary>Confirmed identifications whose confirmation date is in the range.</summary>
        Identifications,
        /// <summary>Received-to-confirmed and confirmed-to-reviewed times for investigations received in the range.</summary>
        Turnaround,
        /// <summary>Antibody prevalence by month (patients with each confirmed antibody).</summary>
        Prevalence,
    }

    /// <summary>A table to write: a header row and data rows of strings, numbers or nulls.</summary>
    public sealed record DataExportTable(string Name, IReadOnlyList<string> Header, IReadOnlyList<IReadOnlyList<object?>> Rows);

    /// <summary>
    /// The data behind the command-line and nightly exports (#33): identifications, turnaround and
    /// prevalence as CSV or Excel. Reads only (nothing is changed); the caller decides whether to audit.
    /// Rows carry the accession but no patient name, MRN or date of birth. The training workspace is
    /// never exported. Quality-management data: results are evidence confirmed by staff, not a diagnosis.
    /// </summary>
    public static class DataExportService
    {
        public static readonly IReadOnlyList<string> KindNames = new[] { "identifications", "turnaround", "prevalence" };

        public static bool TryParseKind(string? text, out DataExportKind kind)
        {
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "identifications": case "identification": case "ids": kind = DataExportKind.Identifications; return true;
                case "turnaround": case "tat": kind = DataExportKind.Turnaround; return true;
                case "prevalence": kind = DataExportKind.Prevalence; return true;
                default: kind = default; return false;
            }
        }

        public static string KindName(DataExportKind kind) => KindNames[(int)kind];

        /// <summary>Refuses the training workspace (known-answer cases are never exported).</summary>
        public static void EnsureExportable(DatabaseService db)
        {
            ArgumentNullException.ThrowIfNull(db);
            if (db.IsTrainingDatabase || !db.IsSqlServer && TrainingWorkspace.IsTrainingPath(db.DbPath))
                throw new InvalidOperationException("Training mode: the training workspace is never exported.");
        }

        /// <summary>The tables for one export, from <paramref name="from"/> to <paramref name="to"/> (dates, inclusive).</summary>
        public static IReadOnlyList<DataExportTable> Build(DatabaseService db, DataExportKind kind, DateTime from, DateTime to, DateTime now)
        {
            EnsureExportable(db);
            if (to.Date < from.Date) throw new ArgumentException("The end date is before the start date.");
            var specimens = db.GetAllSpecimens();
            return kind switch
            {
                DataExportKind.Identifications => new[] { Identifications(specimens, from, to) },
                DataExportKind.Turnaround => Turnaround(specimens, from, to, db.Settings.Current.TurnaroundThresholdDays, now),
                _ => Prevalence(specimens, from, to),
            };
        }

        /// <summary>
        /// Writes the export to <paramref name="path"/>: Excel when it ends in .xlsx (one sheet per table),
        /// otherwise CSV (the main table only). Written to a temporary file and renamed. Returns the data rows written.
        /// </summary>
        public static int Write(DatabaseService db, DataExportKind kind, DateTime from, DateTime to, string path, DateTime now)
        {
            var tables = Build(db, kind, from, to, now);
            var bytes = IsXlsx(path) ? XlsxBytes(tables, kind, from, to, now) : Encoding.UTF8.GetBytes(Csv(tables[0]));
            var full = Path.GetFullPath(path);
            var folder = Path.GetDirectoryName(full);
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                throw new DirectoryNotFoundException($"The folder {folder} does not exist.");
            var temp = full + ".tmp";
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, full, overwrite: true);
            return tables[0].Rows.Count;
        }

        public static bool IsXlsx(string path) => path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase);

        private static DataExportTable Identifications(IEnumerable<Specimen> specimens, DateTime from, DateTime to)
        {
            var rows = specimens
                .Where(s => s.HasFinalCall && InRange(s.IdentifiedAt, from, to))
                .OrderBy(s => s.IdentifiedAt, StringComparer.Ordinal)
                .ThenBy(s => s.AccessionNumber, StringComparer.Ordinal)
                .Select(s =>
                {
                    var received = TurnaroundService.ReceivedTime(s);
                    double? days = DateTime.TryParse(s.IdentifiedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) && at >= received
                        ? Math.Round((at - received).TotalDays, 2) : null;
                    return (IReadOnlyList<object?>)new object?[]
                    {
                        s.AccessionNumber, s.Type, s.CollectedAt, s.ReceivedAt ?? Day(s.CreatedDate), s.IdentifiedAt,
                        s.FinalAntibodies, s.IdentifiedBy, s.ReviewedBy, s.ReviewedAt,
                        s.IsReviewed ? "reviewed" : "awaiting review", days,
                    };
                })
                .ToList();
            return new DataExportTable("Identifications", new[]
            {
                "accession", "specimen_type", "collected", "received", "identified_at", "final_antibodies",
                "identified_by", "reviewed_by", "reviewed_at", "review_status", "received_to_confirmed_days",
            }, rows);
        }

        private static IReadOnlyList<DataExportTable> Turnaround(IReadOnlyList<Specimen> specimens, DateTime from, DateTime to, int threshold, DateTime now)
        {
            var inRange = specimens.Where(s => !s.IsCancelled && InRange(s.CreatedDate, from, to))
                .OrderBy(s => s.CreatedDate, StringComparer.Ordinal).ThenBy(s => s.AccessionNumber, StringComparer.Ordinal).ToList();
            var rows = inRange.Select(s =>
            {
                var received = TurnaroundService.ReceivedTime(s);
                double? toConfirm = null, toReview = null;
                if (s.HasFinalCall && DateTime.TryParse(s.IdentifiedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var c) && c >= received)
                {
                    toConfirm = Math.Round((c - received).TotalDays, 2);
                    if (s.IsReviewed && DateTime.TryParse(s.ReviewedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var r) && r >= c)
                        toReview = Math.Round((r - c).TotalHours, 2);
                }
                var age = (int)(now.Date - received.Date).TotalDays;
                var status = s.HasFinalCall ? (s.IsReviewed ? "reviewed" : "confirmed") :
                    s.IsActive && age > threshold ? "open, overdue" : "open";
                return (IReadOnlyList<object?>)new object?[]
                {
                    s.AccessionNumber, s.ReceivedAt ?? Day(s.CreatedDate), s.IdentifiedAt, toConfirm, s.ReviewedAt, toReview, status,
                };
            }).ToList();
            var stats = TurnaroundService.Compute(specimens, from, to, threshold, now);
            var summary = new List<IReadOnlyList<object?>>
            {
                new object?[] { "Received to confirmed (days)", stats.ReceivedToConfirmed.Count, Round(stats.ReceivedToConfirmed.Median), Round(stats.ReceivedToConfirmed.Percentile90) },
                new object?[] { "Confirmed to reviewed (hours)", stats.ConfirmedToReviewed.Count, Round(stats.ConfirmedToReviewed.Median), Round(stats.ConfirmedToReviewed.Percentile90) },
                new object?[] { $"Open longer than {threshold.ToString(CultureInfo.InvariantCulture)} days", stats.Overdue.Count, null, null },
            };
            return new[]
            {
                new DataExportTable("Investigations", new[]
                {
                    "accession", "received", "identified_at", "received_to_confirmed_days", "reviewed_at", "confirmed_to_reviewed_hours", "status",
                }, rows),
                new DataExportTable("Summary", new[] { "measure", "count", "median", "p90" }, summary),
            };
        }

        private static IReadOnlyList<DataExportTable> Prevalence(IEnumerable<Specimen> specimens, DateTime from, DateTime to)
        {
            var result = AntibodyPrevalenceService.Compute(specimens, from, to);
            var rows = result.Points.Select(p => (IReadOnlyList<object?>)new object?[]
            {
                p.MonthLabel, p.Antibody, p.Patients, p.PatientsInvestigated, Math.Round(p.Percent, 1),
            }).ToList();
            return new[]
            {
                new DataExportTable("Prevalence", new[] { "month", "antibody", "patients", "patients_investigated", "percent" }, rows),
            };
        }

        private static byte[] XlsxBytes(IReadOnlyList<DataExportTable> tables, DataExportKind kind, DateTime from, DateTime to, DateTime now)
        {
            var sheets = tables.Select(t => new XlsxWorksheet(t.Name,
                new[] { (IReadOnlyList<object?>)t.Header.Cast<object?>().ToList() }.Concat(t.Rows).ToList())).ToList();
            sheets.Add(About(kind, from, to, now));
            return XlsxWriter.ToBytes(sheets);
        }

        private static XlsxWorksheet About(DataExportKind kind, DateTime from, DateTime to, DateTime now) => new("About", new List<IReadOnlyList<object?>>
        {
            new object?[] { "HemoIQ " + KindName(kind) + " export" },
            new object?[] { "Range", from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " to " + to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) },
            new object?[] { "Generated", now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) },
            new object?[] { "Software", SoftwareIdentity.Version },
            new object?[] { "Source", "Confirmed final identifications entered by staff. Quality-management data, not a diagnosis." },
        });

        /// <summary>RFC 4180 CSV with invariant numbers; a value starting with = + - @ is prefixed with ' so a spreadsheet never runs it.</summary>
        public static string Csv(DataExportTable table)
        {
            var sb = new StringBuilder();
            sb.Append(string.Join(",", table.Header.Select(Field))).Append("\r\n");
            foreach (var row in table.Rows)
                sb.Append(string.Join(",", row.Select(v => Field(v switch
                {
                    null => "",
                    double d => d.ToString("0.##", CultureInfo.InvariantCulture),
                    IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                    _ => v.ToString() ?? "",
                })))).Append("\r\n");
            return sb.ToString();
        }

        private static string Field(string value)
        {
            var v = value;
            if (v.Length > 0 && (v[0] is '=' or '+' or '@' || v[0] == '-' && !double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
                v = "'" + v;
            return v.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + v.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : v;
        }

        private static bool InRange(string? stored, DateTime from, DateTime to)
        {
            var day = Day(stored);
            return day != null &&
                   string.CompareOrdinal(day, from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) >= 0 &&
                   string.CompareOrdinal(day, to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) <= 0;
        }

        private static string? Day(string? stored) =>
            string.IsNullOrWhiteSpace(stored) ? null : stored.Trim().Length >= 10 ? stored.Trim()[..10] : null;

        private static double? Round(double? v) => v is double d ? Math.Round(d, 2) : null;

        /// <summary>The audit payload for an export (no data, only what was written).</summary>
        public static string AuditJson(DataExportKind kind, DateTime from, DateTime to, string file, int rows) => JsonSerializer.Serialize(new
        {
            kind = KindName(kind),
            from = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            to = to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            file,
            rows,
        });
    }
}
