using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>One patient's antibody in one month: a row of the de-duplicated count sheet.</summary>
    public sealed record PrevalencePatientRow(DateTime Month, string Patient, string Antibody, int Investigations, string Accessions)
    {
        public string MonthLabel => Month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    }

    /// <summary>One antibody in one month: patients with it, and the share of patients investigated that month.</summary>
    public sealed record PrevalencePoint(DateTime Month, string Antibody, int Patients, int PatientsInvestigated)
    {
        public double Percent => PatientsInvestigated == 0 ? 0 : 100.0 * Patients / PatientsInvestigated;
        public string MonthLabel => Month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        public string PercentDisplay => Percent.ToString("F1", CultureInfo.CurrentCulture) + "%";
    }

    /// <summary>The monthly series for one antibody, one value per month of <see cref="AntibodyPrevalenceResult.Months"/>.</summary>
    public sealed record PrevalenceSeries(string Antibody, IReadOnlyList<int> Counts, IReadOnlyList<double> Percents)
    {
        public int Total => Counts.Sum();
    }

    public sealed class AntibodyPrevalenceResult
    {
        /// <summary>Every month from the first to the last of the range, including months with no confirmations.</summary>
        public IReadOnlyList<DateTime> Months { get; init; } = Array.Empty<DateTime>();
        /// <summary>Distinct patients with at least one confirmed investigation, per month (the percentage denominator).</summary>
        public IReadOnlyList<int> PatientsInvestigated { get; init; } = Array.Empty<int>();
        /// <summary>Confirmed investigations per month, before de-duplication by patient.</summary>
        public IReadOnlyList<int> Investigations { get; init; } = Array.Empty<int>();
        /// <summary>Every antibody seen in the range, most patient-months first.</summary>
        public IReadOnlyList<PrevalenceSeries> Series { get; init; } = Array.Empty<PrevalenceSeries>();
        /// <summary>Long form: one row per month and antibody with at least one patient.</summary>
        public IReadOnlyList<PrevalencePoint> Points { get; init; } = Array.Empty<PrevalencePoint>();
        /// <summary>The de-duplicated per-patient counts behind <see cref="Points"/>.</summary>
        public IReadOnlyList<PrevalencePatientRow> PatientRows { get; init; } = Array.Empty<PrevalencePatientRow>();

        public static AntibodyPrevalenceResult Empty { get; } = new();

        /// <summary>The <paramref name="count"/> antibodies with the most patient-months (ties by name).</summary>
        public IReadOnlyList<string> TopAntibodies(int count) =>
            Series.Take(Math.Max(0, count)).Select(s => s.Antibody).ToList();

        public PrevalenceSeries? SeriesFor(string antibody) =>
            Series.FirstOrDefault(s => string.Equals(s.Antibody, antibody, StringComparison.Ordinal));
    }

    /// <summary>
    /// Monthly antibody prevalence from confirmed final identifications (item #47).
    /// <para>Counting rule: a confirmed, not cancelled investigation is placed in the calendar month
    /// of its confirmation (Identified at). Within one month each patient counts once per antibody,
    /// however many of their specimens named it; the patient is the MRN (trimmed, upper case), or the
    /// accession when no MRN was recorded. A patient confirmed with the same antibody in two
    /// different months counts in both. The percentage is patients with the antibody divided by the
    /// distinct patients with any confirmed investigation that month. Only "anti-" specificities
    /// form a series (antigen case kept: anti-E and anti-e are different); results that name no
    /// specificity, such as All Clinically Significant Antibodies Ruled Out, count only in the
    /// denominator. Investigations without a valid confirmation date are left out.</para>
    /// </summary>
    public static class AntibodyPrevalenceService
    {
        public const string CountingRule =
            "Each patient (MRN, or accession when no MRN) counts once per antibody per calendar month of confirmation. " +
            "Percent = patients with the antibody / distinct patients with a confirmed investigation that month. " +
            "Cancelled and undated investigations are excluded.";

        public static string PatientKey(Specimen s) =>
            string.IsNullOrWhiteSpace(s.Mrn) ? "accession:" + s.AccessionNumber.Trim() : s.Mrn.Trim().ToUpperInvariant();

        public static AntibodyPrevalenceResult Compute(IEnumerable<Specimen> specimens, DateTime? from, DateTime? to)
        {
            var confirmed = new List<(Specimen Specimen, DateTime Month)>();
            foreach (var s in specimens)
            {
                if (!s.HasFinalCall || s.IsCancelled) continue;
                if (!AntibodyAnalyticsService.TryParseIdentifiedAt(s.IdentifiedAt, out var at)) continue;
                if (from.HasValue && at.Date < from.Value.Date) continue;
                if (to.HasValue && at.Date > to.Value.Date) continue;
                confirmed.Add((s, new DateTime(at.Year, at.Month, 1)));
            }
            if (confirmed.Count == 0) return AntibodyPrevalenceResult.Empty;

            var first = from.HasValue ? new DateTime(from.Value.Year, from.Value.Month, 1) : confirmed.Min(c => c.Month);
            var last = to.HasValue ? new DateTime(to.Value.Year, to.Value.Month, 1) : confirmed.Max(c => c.Month);
            if (last < first) (first, last) = (last, first);
            var months = new List<DateTime>();
            for (var m = first; m <= last; m = m.AddMonths(1)) months.Add(m);
            var index = months.Select((m, i) => (m, i)).ToDictionary(x => x.m, x => x.i);

            var investigated = months.Select(_ => new HashSet<string>(StringComparer.Ordinal)).ToList();
            var investigations = new int[months.Count];
            // (month, antibody key, patient) -> accessions
            var cells = new Dictionary<(DateTime Month, string Antibody, string Patient), List<string>>();
            foreach (var (s, month) in confirmed)
            {
                var i = index[month];
                var patient = PatientKey(s);
                investigated[i].Add(patient);
                investigations[i]++;
                var keys = FinalAntibodyParser.Split(s.FinalAntibodies)
                    .Select(PatientHistory.AntibodyKey)
                    .OfType<string>()
                    .Distinct(StringComparer.Ordinal);
                foreach (var key in keys)
                {
                    var cell = (month, key, patient);
                    if (!cells.TryGetValue(cell, out var list)) cells[cell] = list = new List<string>();
                    list.Add(s.AccessionNumber);
                }
            }

            var patientRows = cells
                .Select(kv => new PrevalencePatientRow(kv.Key.Month, DisplayPatient(kv.Key.Patient), kv.Key.Antibody,
                    kv.Value.Count, string.Join("; ", kv.Value.OrderBy(a => a, StringComparer.Ordinal))))
                .OrderBy(r => r.Month)
                .ThenBy(r => r.Antibody, StringComparer.Ordinal)
                .ThenBy(r => r.Patient, StringComparer.Ordinal)
                .ToList();

            var byMonthAntibody = cells.Keys
                .GroupBy(k => (k.Month, k.Antibody))
                .ToDictionary(g => g.Key, g => g.Count());

            var points = byMonthAntibody
                .Select(kv => new PrevalencePoint(kv.Key.Month, kv.Key.Antibody, kv.Value, investigated[index[kv.Key.Month]].Count))
                .OrderBy(p => p.Month)
                .ThenByDescending(p => p.Patients)
                .ThenBy(p => p.Antibody, StringComparer.Ordinal)
                .ToList();

            var series = byMonthAntibody.Keys.Select(k => k.Antibody).Distinct(StringComparer.Ordinal)
                .Select(ab =>
                {
                    var counts = months.Select(m => byMonthAntibody.TryGetValue((m, ab), out var n) ? n : 0).ToList();
                    var percents = counts.Select((n, i) => investigated[i].Count == 0 ? 0 : 100.0 * n / investigated[i].Count).ToList();
                    return new PrevalenceSeries(ab, counts, percents);
                })
                .OrderByDescending(s => s.Total)
                .ThenBy(s => s.Antibody, StringComparer.Ordinal)
                .ToList();

            return new AntibodyPrevalenceResult
            {
                Months = months,
                PatientsInvestigated = investigated.Select(h => h.Count).ToList(),
                Investigations = investigations,
                Series = series,
                Points = points,
                PatientRows = patientRows,
            };
        }

        private static string DisplayPatient(string key) =>
            key.StartsWith("accession:", StringComparison.Ordinal) ? "(no MRN) " + key["accession:".Length..] : key;

        /// <summary>
        /// The workbook for the Excel export: the monthly counts and percentages for
        /// <paramref name="antibodies"/> (every antibody when null), the long-form series, the
        /// de-duplicated per-patient counts, and a sheet that states the range and the counting rule.
        /// </summary>
        public static IReadOnlyList<XlsxWorksheet> ToWorksheets(AntibodyPrevalenceResult result, DateTime? from, DateTime? to,
            IReadOnlyCollection<string>? antibodies, DateTime generatedAt)
        {
            var chosen = result.Series
                .Where(s => antibodies == null || antibodies.Contains(s.Antibody, StringComparer.Ordinal))
                .ToList();

            var counts = new List<IReadOnlyList<object?>>();
            var header = new List<object?> { "Month", "Patients investigated", "Confirmed investigations" };
            header.AddRange(chosen.Select(s => (object?)s.Antibody));
            counts.Add(header);
            var percents = new List<IReadOnlyList<object?>> { header.Take(2).Concat(chosen.Select(s => (object?)(s.Antibody + " %"))).ToList() };
            for (var i = 0; i < result.Months.Count; i++)
            {
                var month = result.Months[i].ToString("yyyy-MM", CultureInfo.InvariantCulture);
                var row = new List<object?> { month, result.PatientsInvestigated[i], result.Investigations[i] };
                row.AddRange(chosen.Select(s => (object?)s.Counts[i]));
                counts.Add(row);
                var prow = new List<object?> { month, result.PatientsInvestigated[i] };
                prow.AddRange(chosen.Select(s => (object?)Math.Round(s.Percents[i], 1)));
                percents.Add(prow);
            }

            var chosenSet = chosen.Select(s => s.Antibody).ToHashSet(StringComparer.Ordinal);
            var longForm = new List<IReadOnlyList<object?>>
            {
                new object?[] { "Month", "Antibody", "Patients", "Patients investigated", "Percent of patients investigated" },
            };
            longForm.AddRange(result.Points.Where(p => chosenSet.Contains(p.Antibody))
                .Select(p => (IReadOnlyList<object?>)new object?[] { p.MonthLabel, p.Antibody, p.Patients, p.PatientsInvestigated, Math.Round(p.Percent, 1) }));

            var patients = new List<IReadOnlyList<object?>>
            {
                new object?[] { "Month", "Patient (MRN)", "Antibody", "Counted", "Confirmed investigations that month", "Accessions" },
            };
            patients.AddRange(result.PatientRows.Where(r => chosenSet.Contains(r.Antibody))
                .Select(r => (IReadOnlyList<object?>)new object?[] { r.MonthLabel, r.Patient, r.Antibody, 1, r.Investigations, r.Accessions }));

            var about = new List<IReadOnlyList<object?>>
            {
                new object?[] { "HemoIQ antibody prevalence by month" },
                new object?[] { "Range", (from?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "start") + " to " +
                                         (to?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "today") },
                new object?[] { "Generated", generatedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) },
                new object?[] { "Software", SoftwareIdentity.Version },
                new object?[] { "Counting rule", CountingRule },
                new object?[] { "Source", "Confirmed final identifications entered by staff. Quality-management statistics, not a diagnosis." },
            };

            return new[]
            {
                new XlsxWorksheet("Monthly counts", counts),
                new XlsxWorksheet("Monthly percent", percents),
                new XlsxWorksheet("Series (long form)", longForm),
                new XlsxWorksheet("Per-patient counts", patients),
                new XlsxWorksheet("About", about, BoldHeader: true),
            };
        }
    }
}
