using System;
using System.Collections.Generic;
using System.Linq;
using HemoIQ.Models;

namespace HemoIQ.ViewModels
{
    public class CompareReactionRow
    {
        public string CellNumber { get; set; } = string.Empty;
        public string LeftLabel { get; set; } = string.Empty;
        public string RightLabel { get; set; } = string.Empty;
        public string LeftIS { get; set; } = "NT";
        public string LeftC37 { get; set; } = "NT";
        public string LeftAHG { get; set; } = "NT";
        public string LeftCC { get; set; } = "NT";
        public string RightIS { get; set; } = "NT";
        public string RightC37 { get; set; } = "NT";
        public string RightAHG { get; set; } = "NT";
        public string RightCC { get; set; } = "NT";
        public List<string> ExtraPhaseNames { get; } = new();
        public Dictionary<string, string> LeftExtra { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> RightExtra { get; } = new(StringComparer.OrdinalIgnoreCase);

        public bool AhgChanged => !SameGrade(LeftAHG, RightAHG);
        public bool AnyChanged => Diffs().Count > 0;
        public string Explanation
        {
            get
            {
                var diffs = Diffs();
                if (diffs.Count == 0)
                    return $"Cell {CellNumber} matches on all compared phases.";
                return $"Cell {CellNumber} differs: {string.Join("; ", diffs)}.";
            }
        }

        public string GetLeftExtra(string phase) => GradeOrNt(LeftExtra, phase);
        public string GetRightExtra(string phase) => GradeOrNt(RightExtra, phase);
        public bool ExtraChanged(string phase) => !SameGrade(GetLeftExtra(phase), GetRightExtra(phase));

        public static CompareReactionRow Build(
            string cellNumber,
            string leftIS, string leftC37, string leftAHG, string leftCC,
            string rightIS, string rightC37, string rightAHG, string rightCC,
            IReadOnlyDictionary<string, string>? leftExtra = null,
            IReadOnlyDictionary<string, string>? rightExtra = null,
            IEnumerable<string>? extraPhases = null,
            string? leftLabel = null,
            string? rightLabel = null)
        {
            var row = new CompareReactionRow
            {
                CellNumber = cellNumber,
                LeftIS = leftIS ?? "NT",
                LeftC37 = leftC37 ?? "NT",
                LeftAHG = leftAHG ?? "NT",
                LeftCC = leftCC ?? "NT",
                RightIS = rightIS ?? "NT",
                RightC37 = rightC37 ?? "NT",
                RightAHG = rightAHG ?? "NT",
                RightCC = rightCC ?? "NT",
                LeftLabel = leftLabel ?? "",
                RightLabel = rightLabel ?? "",
            };
            foreach (var name in UnionExtraPhases(extraPhases, leftExtra, rightExtra))
            {
                row.ExtraPhaseNames.Add(name);
                row.LeftExtra[name] = GradeOrNt(leftExtra, name);
                row.RightExtra[name] = GradeOrNt(rightExtra, name);
            }
            return row;
        }

        private List<string> Diffs()
        {
            var diffs = new List<string>();
            AddDiff(diffs, "IS", LeftIS, RightIS);
            AddDiff(diffs, "37°C", LeftC37, RightC37);
            AddDiff(diffs, "AHG", LeftAHG, RightAHG);
            foreach (var phase in ExtraPhaseNames)
                AddDiff(diffs, phase, GetLeftExtra(phase), GetRightExtra(phase));
            AddDiff(diffs, "CC", LeftCC, RightCC);
            return diffs;
        }

        public static string RunName(string? label, string fallback) =>
            string.IsNullOrWhiteSpace(label) ? fallback : label.Trim();

        public static string GradeHeader(string? runLabel, string phase, string fallback) =>
            $"{RunName(runLabel, fallback)} {phase}";

        private void AddDiff(List<string> diffs, string phase, string left, string right)
        {
            if (SameGrade(left, right)) return;
            diffs.Add($"{phase} ({RunName(LeftLabel, "this")} {left} vs {RunName(RightLabel, "other")} {right})");
        }

        private static bool SameGrade(string? left, string? right) =>
            string.Equals(string.IsNullOrWhiteSpace(left) ? "NT" : left,
                string.IsNullOrWhiteSpace(right) ? "NT" : right,
                StringComparison.OrdinalIgnoreCase);

        private static string GradeOrNt(IReadOnlyDictionary<string, string>? extras, string phase)
        {
            if (extras != null && extras.TryGetValue(phase, out var value) && !string.IsNullOrWhiteSpace(value))
                return value;
            return "NT";
        }

        private static List<string> UnionExtraPhases(
            IEnumerable<string>? configured,
            IReadOnlyDictionary<string, string>? leftExtra,
            IReadOnlyDictionary<string, string>? rightExtra)
        {
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in (configured ?? Array.Empty<string>())
                .Concat(leftExtra?.Keys ?? Array.Empty<string>())
                .Concat(rightExtra?.Keys ?? Array.Empty<string>()))
            {
                if (string.IsNullOrWhiteSpace(name) || ExtraPhaseParser.IsReserved(name)) continue;
                if (!seen.Add(name)) continue;
                names.Add(name.Trim());
            }
            return names;
        }
    }
}
