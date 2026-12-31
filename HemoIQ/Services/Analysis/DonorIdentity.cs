using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Which donor a panel cell comes from (round 3 #4). The same donor cell tested in more than one
/// run (untreated and enzyme-treated, say) or in two copies of the same lot is one piece of
/// evidence, not two: rule-out counts, the 2×2 tables of the score, the identification rule and
/// the likelihood count it once.
/// </summary>
/// <remarks>
/// The key is, in order: the donor id printed on the antigram, when there is one; otherwise the
/// lot number and cell number; otherwise the panel and cell number (so different runs of one panel
/// still merge). Two panels from different lots are never merged on antigen profile alone: two
/// donors with the same typing are still two donors, and merging them would understate the
/// evidence.
/// </remarks>
public static class DonorIdentity
{
    public static string Key(int panelId, string? lotNumber, PanelCell cell)
    {
        if (!string.IsNullOrWhiteSpace(cell.DonorId))
            return "donor:" + cell.DonorId.Trim();
        if (!string.IsNullOrWhiteSpace(lotNumber))
            return "lot:" + lotNumber.Trim() + "|" + cell.CellNumber.Trim();
        return "panel:" + panelId.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + cell.CellNumber.Trim();
    }

    /// <summary>
    /// Accumulates weighted evidence per donor so that each donor contributes at most the weight of
    /// its best run: a donor reactive in two runs adds that weight once to "reactive", and a donor
    /// reactive in one run and nonreactive in another splits it between the two in proportion.
    /// </summary>
    public sealed class Tally
    {
        private readonly Dictionary<string, (double MaxWeight, Dictionary<int, double> Groups)> _donors = new(StringComparer.Ordinal);

        /// <summary>Adds one reaction of a donor to a group (for example 0 = Ag+ reactive, 1 = Ag+ nonreactive...).</summary>
        public void Add(string donor, int group, double weight)
        {
            if (!_donors.TryGetValue(donor, out var d))
            {
                d = (0, new Dictionary<int, double>());
            }
            d.Groups.TryGetValue(group, out var g);
            d.Groups[group] = g + weight;
            _donors[donor] = (Math.Max(d.MaxWeight, weight), d.Groups);
        }

        /// <summary>The weighted count of a group, each donor scaled to its best run's weight.</summary>
        public double Group(int group)
        {
            double total = 0;
            foreach (var (_, d) in _donors)
            {
                if (!d.Groups.TryGetValue(group, out var g)) continue;
                var sum = d.Groups.Values.Sum();
                if (sum > 0) total += d.MaxWeight * g / sum;
            }
            return total;
        }

        /// <summary>Distinct donors with any reaction in the group.</summary>
        public int Donors(int group) => _donors.Values.Count(d => d.Groups.ContainsKey(group));

        public int DonorCount => _donors.Count;
    }
}
