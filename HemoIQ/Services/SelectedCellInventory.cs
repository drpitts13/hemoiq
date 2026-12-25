using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>An in-stock selected cell that the analysis's selected-cell logic would use, with why.</summary>
    public sealed record InventoryMatch(SelectedCellVial Vial, int Score, string Explanation, IReadOnlyList<string> Distinguishes);

    /// <summary>
    /// Searching the selected-cell inventory and tying it to the analysis: profile text ("Jk(a-b-) K+ Lu(b-)")
    /// to typed antigens, profile search, and which in-stock vials the selected-cell recommender
    /// (<see cref="SelectedCellRecommender"/>) would suggest for an analysis. Pure; the database reads and writes
    /// are in <c>DatabaseService.SelectedCells.cs</c>.
    /// </summary>
    public static class SelectedCellInventory
    {
        private static readonly Regex SecondAntigenOnly = new(
            @"\b(Fy|Jk|Kp|Js|Lu|Le)\s*\(\s*b\s*([+\-−–])\s*\)", RegexOptions.Compiled);

        /// <summary>
        /// Typed antigens in profile text: Weiner codes (R1R1), pairs (Jk(a-b-), Lu(b-)) and single antigens
        /// (K+ k- Vel- Kpb-). Case-sensitive for K/k, C/c, E/e, S/s. Unknown words are ignored.
        /// </summary>
        public static Dictionary<string, string> ParseProfile(string? text)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrWhiteSpace(text)) return result;
            var expanded = SecondAntigenOnly.Replace(text, m => $" {m.Groups[1].Value}b{m.Groups[2].Value} ");
            foreach (var (ag, value) in PatientTypingParser.Parse(expanded, null, null).Antigens)
                result[ag] = value == "+" || value == "-" ? value : value.StartsWith('+') ? "+" : "-";
            return result;
        }

        /// <summary>True when the vial is typed as <paramref name="criteria"/> asks for every antigen ("+" also matches "++").</summary>
        public static bool Matches(SelectedCellVial vial, IReadOnlyDictionary<string, string> criteria) =>
            criteria.All(c => vial.Antigens.TryGetValue(c.Key, out var v) && AntigenConstants.IsTypedAntigenValue(v) &&
                (c.Value == "-" ? v == "-" : AntigenConstants.IsAntigenPositiveValue(v)));

        /// <summary>Vials matching a profile query (blank = all), in-stock first, then by label.</summary>
        public static List<SelectedCellVial> Search(IEnumerable<SelectedCellVial> vials, string? profileQuery, bool inStockOnly = false)
        {
            var text = (profileQuery ?? "").Trim();
            // A profile has signs (K-, Jk(a-b-)); other text is a word search, so "Ferrari" never reads as Weiner rr.
            var criteria = text.IndexOfAny(new[] { '+', '-', '−', '–' }) >= 0
                ? ParseProfile(text)
                : new Dictionary<string, string>(StringComparer.Ordinal);
            return vials
                .Where(v => !inStockOnly || v.IsInStock)
                .Where(v => criteria.Count > 0 ? Matches(v, criteria)
                    : text.Length == 0 || TextFilter.Matches(text, v.CellLabel, v.Source, v.LotNumber, v.Location, v.Notes, v.SpecialTypes))
                .OrderByDescending(v => v.IsInStock)
                .ThenBy(v => v.CellLabel, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// In-stock vials (active, in date, vials left) that the selected-cell recommender would suggest for this
        /// analysis, best first. Scored exactly as panel cells are, so the reasons read the same.
        /// </summary>
        public static List<InventoryMatch> InStockFor(AnalysisResult result, IEnumerable<SelectedCellVial> vials)
        {
            var stock = vials.Where(v => v.IsInStock).ToList();
            if (stock.Count == 0) return new();
            var byPanel = stock.ToDictionary(v => -v.Id);
            var recs = SelectedCellRecommender.Recommend(result, Array.Empty<(int, string)>(),
                stock.Select(v => (v.ToPanel(), v.ToPanelCell())));
            return recs
                .Where(r => byPanel.ContainsKey(r.PanelId))
                .Select(r => new InventoryMatch(byPanel[r.PanelId], r.Score, r.Explanation, r.Distinguishes))
                .ToList();
        }

        /// <summary>Active vials that are expired or expire within <paramref name="warningDays"/>, for the expiry alerts.</summary>
        public static (List<SelectedCellVial> Expired, List<SelectedCellVial> Expiring) Expiry(
            IEnumerable<SelectedCellVial> vials, DateTime today, int warningDays)
        {
            var active = vials.Where(v => v.Status == SelectedCellVial.Active && v.VialCount > 0).ToList();
            return (active.Where(v => ExpirationStatus.IsExpired(v.ExpirationDate, today)).ToList(),
                active.Where(v => ExpirationStatus.IsExpiringSoon(v.ExpirationDate, today, warningDays)).ToList());
        }
    }
}
