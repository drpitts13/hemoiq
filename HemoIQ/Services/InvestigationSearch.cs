using System;
using System.Collections.Generic;
using System.Linq;
using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    public sealed class InvestigationSearchRow
    {
        public string Accession { get; init; } = string.Empty;
        public string Mrn { get; init; } = string.Empty;
        public string Patient { get; init; } = string.Empty;
        public string DateOfBirth { get; init; } = string.Empty;
        public string Date { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public string FinalId { get; init; } = string.Empty;
        public string IdentifiedBy { get; init; } = string.Empty;
        public string Encounter { get; init; } = string.Empty;
        /// <summary>Panels tested, e.g. "Resolve A (Ortho, lot 1234); Selected (lot 77)".</summary>
        public string Panels { get; init; } = string.Empty;
    }

    /// <summary>
    /// Finds investigations by accession, MRN, patient name or DOB, final
    /// antibodies, technologist, previous antibodies, collector, locations, encounter,
    /// ordering provider, or the name, manufacturer or lot of any panel tested. Every word of the
    /// query must match at least one field (case-insensitive substring).
    /// </summary>
    public static class InvestigationSearch
    {
        public static List<InvestigationSearchRow> Search(DatabaseService db, string? query,
            DateTime? from = null, DateTime? to = null)
        {
            var words = (query ?? string.Empty)
                .Split(new[] { ' ', '\t', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            var patients = db.GetAllPatients().ToDictionary(p => p.Mrn, StringComparer.OrdinalIgnoreCase);
            var panelsBySpecimen = db.GetPanelsBySpecimen();
            var fromText = from?.ToString("yyyy-MM-dd");
            var toText = to?.ToString("yyyy-MM-dd");

            var rows = new List<InvestigationSearchRow>();
            // Match on the searchable columns only; read the whole record of a match (#48: 50,000 specimens within 500 ms).
            foreach (var f in db.GetSpecimenSearchFields())
            {
                var created0 = f.CreatedDate.Length >= 10 ? f.CreatedDate[..10] : f.CreatedDate;
                if (fromText != null && string.CompareOrdinal(created0, fromText) < 0) continue;
                if (toText != null && string.CompareOrdinal(created0, toText) > 0) continue;
                Patient? p0 = null;
                if (f.Mrn != null) patients.TryGetValue(f.Mrn, out p0);
                panelsBySpecimen.TryGetValue(f.AccessionNumber, out var panels0);
                var candidate = new[]
                {
                    panels0 == null ? string.Empty : DescribePanels(panels0),
                    f.AccessionNumber, f.Mrn, p0?.Name, p0?.DateOfBirth, f.FinalAntibodies,
                    f.IdentifiedBy, f.PreviousAntibodies, f.FinalComment,
                    f.Collector, f.CollectionLocation, f.OrderingLocation, f.OrderingProvider, f.EncounterNumber,
                };
                if (!words.All(w => TextFilter.Matches(w, candidate))) continue;
                if (db.GetSpecimen(f.AccessionNumber) is not Specimen s) continue;

                var created = created0;
                var p = p0;
                var panelText = candidate[0] ?? string.Empty;

                rows.Add(new InvestigationSearchRow
                {
                    Accession = s.AccessionNumber,
                    Mrn = s.Mrn ?? string.Empty,
                    Patient = p?.Name ?? string.Empty,
                    DateOfBirth = p?.DateOfBirth ?? string.Empty,
                    Date = created,
                    Status = InvestigationStatusService.Compute(db, s).Label,
                    FinalId = s.FinalAntibodies ?? string.Empty,
                    IdentifiedBy = s.IdentifiedBy ?? string.Empty,
                    Encounter = s.EncounterNumber ?? string.Empty,
                    Panels = panelText,
                });
            }
            return rows
                .OrderByDescending(r => r.Date, StringComparer.Ordinal)
                .ThenBy(r => r.Accession, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static string DescribePanels(IEnumerable<(string Name, string? Vendor, string? Lot)> panels) =>
            string.Join("; ", panels.Select(x =>
            {
                var extra = new List<string>();
                if (!string.IsNullOrWhiteSpace(x.Vendor)) extra.Add(x.Vendor!.Trim());
                if (!string.IsNullOrWhiteSpace(x.Lot)) extra.Add("lot " + x.Lot!.Trim());
                return extra.Count == 0 ? x.Name : $"{x.Name} ({string.Join(", ", extra)})";
            }));
    }
}
