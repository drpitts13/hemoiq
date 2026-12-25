using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>
    /// Antigen-negative donor frequencies by population, read once from the embedded table
    /// antigen-frequencies.json (with its source). A missing figure is null: "unknown", never guessed.
    /// </summary>
    public sealed class AntigenFrequencyTable
    {
        private static readonly Lazy<AntigenFrequencyTable> Loaded =
            new(() => Parse(EmbeddedData.ReadText("antigen-frequencies.json")));

        private readonly Dictionary<string, (string System, Dictionary<string, double?> Negative)> _antigens;

        private AntigenFrequencyTable(List<(string Key, string Label)> populations,
            Dictionary<string, (string, Dictionary<string, double?>)> antigens, string source)
        {
            Populations = populations;
            _antigens = antigens;
            Source = source;
        }

        public static AntigenFrequencyTable Default => Loaded.Value;

        public IReadOnlyList<(string Key, string Label)> Populations { get; }
        public string Source { get; }
        public IEnumerable<string> Antigens => _antigens.Keys;

        /// <summary>Fraction of donors negative for the antigen, or null when the table has no figure.</summary>
        public double? NegativeFraction(string antigen, string population) =>
            _antigens.TryGetValue(antigen, out var a) && a.Negative.TryGetValue(population, out var f) ? f : null;

        public string? System(string antigen) => _antigens.TryGetValue(antigen, out var a) ? a.System : null;

        public static AntigenFrequencyTable Parse(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.GetProperty("format").GetString() != "hemoiq-antigen-frequencies")
                throw new InvalidDataException("The antigen frequency table has the wrong format.");
            var source = root.GetProperty("source").GetString() ?? "";
            if (string.IsNullOrWhiteSpace(source))
                throw new InvalidDataException("The antigen frequency table must name its source.");
            var populations = root.GetProperty("populations").EnumerateArray()
                .Select(p => (p.GetProperty("key").GetString() ?? "", p.GetProperty("label").GetString() ?? ""))
                .ToList();
            var antigens = new Dictionary<string, (string, Dictionary<string, double?>)>(StringComparer.Ordinal);
            foreach (var a in root.GetProperty("antigens").EnumerateArray())
            {
                var name = a.GetProperty("antigen").GetString() ?? "";
                if (!AntigenConstants.IsKnown(name))
                    throw new InvalidDataException($"The antigen frequency table names an unknown antigen \"{name}\".");
                var neg = new Dictionary<string, double?>(StringComparer.Ordinal);
                foreach (var (key, _) in populations)
                {
                    if (!a.GetProperty("negative").TryGetProperty(key, out var v) || v.ValueKind == JsonValueKind.Null)
                    {
                        neg[key] = null;
                        continue;
                    }
                    var f = v.GetDouble();
                    if (f <= 0 || f > 1)
                        throw new InvalidDataException($"The {key} frequency of {name} must be above 0 and at most 1.");
                    neg[key] = f;
                }
                if (!antigens.TryAdd(name, (a.GetProperty("system").GetString() ?? "", neg)))
                    throw new InvalidDataException($"The antigen frequency table lists {name} twice.");
            }
            return new AntigenFrequencyTable(populations, antigens, source);
        }
    }

    public sealed class AntigenFrequencyLine
    {
        public string Antigen { get; init; } = string.Empty;
        public double? NegativeFraction { get; init; }
        public string Display => NegativeFraction is double f
            ? (f * 100).ToString(f < 0.01 ? "0.0#" : "0.#", CultureInfo.InvariantCulture) + "% negative"
            : "unknown";
    }

    public sealed class AntigenNegativeEstimate
    {
        public string Population { get; init; } = string.Empty;
        public string PopulationLabel { get; init; } = string.Empty;
        public int UnitsNeeded { get; init; }
        public List<AntigenFrequencyLine> Lines { get; } = new();
        /// <summary>Product of the antigen-negative fractions; null when any antigen has no figure.</summary>
        public double? CombinedFraction { get; set; }
        /// <summary>Expected donor units to screen for <see cref="UnitsNeeded"/> compatible units (N ÷ fraction, rounded up).</summary>
        public int? ExpectedUnitsToScreen { get; set; }
        /// <summary>Units to screen for a 95% chance of finding <see cref="UnitsNeeded"/> compatible units.</summary>
        public int? UnitsFor95Percent { get; set; }
        public List<string> Notes { get; } = new();

        public string Summary
        {
            get
            {
                var antigens = string.Join(", ", Lines.Select(l => l.Antigen + "−"));
                if (CombinedFraction is not double f)
                    return $"{PopulationLabel}: the frequency of {antigens} units is unknown because " +
                           $"{string.Join(", ", Lines.Where(l => l.NegativeFraction == null).Select(l => l.Antigen))} has no frequency figure. " +
                           "Ask the blood supplier. Estimate only.";
                return string.Create(CultureInfo.InvariantCulture,
                    $"{PopulationLabel}: about {f * 100:0.##}% of donors are {antigens}; expect to screen about " +
                    $"{ExpectedUnitsToScreen} units to find {UnitsNeeded} compatible (95% chance within {UnitsFor95Percent} units). Estimate only.");
            }
        }
    }

    /// <summary>
    /// Expected frequency of antigen-negative (compatible) donor units for a set of antibodies, and the
    /// number of units to screen to find N of them: the product of the antigen-negative fractions in one
    /// population, assuming the antigens are inherited independently. Antigens of the same blood group
    /// system (for example Rh C and E) are linked, so the product is only an approximation there and the
    /// estimate says so. An antigen with no figure makes the combined frequency unknown. Planning aid for
    /// the blood supplier request, not a crossmatch or a guarantee.
    /// </summary>
    public static class AntigenNegativeUnitCalculator
    {
        /// <summary>The antigens behind a list of antibodies ("anti-K; anti-E"), known antigens only, in order.</summary>
        public static List<string> AntigensFor(IEnumerable<string> antibodies)
        {
            var list = new List<string>();
            foreach (var ab in antibodies)
            {
                var key = PatientHistory.AntibodyKey(ab);
                if (key == null) continue;
                var ag = key[5..];
                if (AntigenConstants.IsKnown(ag) && !list.Contains(ag, StringComparer.Ordinal)) list.Add(ag);
            }
            return list;
        }

        /// <summary>The calculator text for typed antibodies: one estimate per population, notes, and the source.</summary>
        public static string Report(string? antibodiesText, int unitsNeeded, AntigenFrequencyTable? table = null)
        {
            table ??= AntigenFrequencyTable.Default;
            var names = FinalAntibodyParser.Split(antibodiesText);
            var antigens = AntigensFor(names);
            var unknownNames = names.Where(n => PatientHistory.AntibodyKey(n) is not string k || !AntigenConstants.IsKnown(k[5..])).ToList();
            var sb = new System.Text.StringBuilder();
            if (antigens.Count == 0)
            {
                sb.AppendLine("Enter at least one antibody to a known antigen, for example anti-K; anti-E.");
                if (unknownNames.Count > 0) sb.AppendLine("Not recognized: " + string.Join(", ", unknownNames) + ".");
                return sb.ToString().TrimEnd();
            }
            sb.AppendLine($"Units negative for {string.Join(", ", antigens.Select(a => a + "−"))}; {unitsNeeded} compatible unit(s) needed.");
            if (unknownNames.Count > 0) sb.AppendLine("Not recognized (left out): " + string.Join(", ", unknownNames) + ".");
            var notes = new List<string>();
            foreach (var (key, _) in table.Populations)
            {
                var est = Estimate(antigens, key, unitsNeeded, table);
                sb.AppendLine();
                sb.AppendLine(est.Summary);
                foreach (var line in est.Lines)
                    sb.AppendLine($"  {line.Antigen}: {line.Display}");
                foreach (var n in est.Notes.Where(n => !notes.Contains(n))) notes.Add(n);
            }
            if (notes.Count > 0)
            {
                sb.AppendLine();
                foreach (var n in notes) sb.AppendLine("Note: " + n);
            }
            sb.AppendLine();
            sb.AppendLine("Assumes the antigens are inherited independently. Source: " + table.Source);
            return sb.ToString().TrimEnd();
        }

        public static AntigenNegativeEstimate Estimate(
            IReadOnlyList<string> antigens, string population, int unitsNeeded, AntigenFrequencyTable? table = null)
        {
            table ??= AntigenFrequencyTable.Default;
            if (unitsNeeded < 1) throw new ArgumentOutOfRangeException(nameof(unitsNeeded), "At least one unit is needed.");
            var label = table.Populations.FirstOrDefault(p => p.Key == population).Label ?? population;
            var estimate = new AntigenNegativeEstimate { Population = population, PopulationLabel = label, UnitsNeeded = unitsNeeded };
            double product = 1;
            var unknown = false;
            foreach (var ag in antigens)
            {
                var f = table.NegativeFraction(ag, population);
                estimate.Lines.Add(new AntigenFrequencyLine { Antigen = ag, NegativeFraction = f });
                if (f is double v) product *= v;
                else unknown = true;
            }
            if (antigens.Count == 0)
            {
                estimate.Notes.Add("No antigens selected.");
                return estimate;
            }
            var linked = antigens.GroupBy(ag => table.System(ag) ?? ag, StringComparer.Ordinal)
                .Where(g => g.Count() > 1).ToList();
            foreach (var g in linked)
                estimate.Notes.Add($"{string.Join(" and ", g)} are in the same blood group system ({g.Key}) and are inherited together; " +
                                   "the product of their frequencies is only an approximation. Use a phenotype (haplotype) frequency table for these.");
            if (unknown) return estimate;
            estimate.CombinedFraction = product;
            estimate.ExpectedUnitsToScreen = (int)Math.Ceiling(unitsNeeded / product - 1e-9);
            estimate.UnitsFor95Percent = UnitsForProbability(product, unitsNeeded, 0.95);
            if (product < 0.01)
                estimate.Notes.Add("Fewer than 1 in 100 donors are compatible: request antigen-negative units from the blood supplier or a rare donor program rather than screening inventory.");
            return estimate;
        }

        /// <summary>
        /// Smallest number of units n with P(at least <paramref name="needed"/> negative units among n) ≥ p,
        /// for units negative independently with probability <paramref name="fraction"/> (binomial). Null above 1,000,000.
        /// </summary>
        public static int? UnitsForProbability(double fraction, int needed, double p)
        {
            if (fraction >= 1) return needed;
            for (var n = needed; n <= 1_000_000; n++)
            {
                // P(X >= needed) = 1 - sum_{k < needed} C(n,k) f^k (1-f)^(n-k), computed in logs.
                double below = 0;
                for (var k = 0; k < needed; k++)
                    below += Math.Exp(LogChoose(n, k) + k * Math.Log(fraction) + (n - k) * Math.Log(1 - fraction));
                if (1 - below >= p) return n;
            }
            return null;
        }

        private static double LogChoose(int n, int k)
        {
            double r = 0;
            for (var i = 1; i <= k; i++) r += Math.Log(n - k + i) - Math.Log(i);
            return r;
        }
    }
}
