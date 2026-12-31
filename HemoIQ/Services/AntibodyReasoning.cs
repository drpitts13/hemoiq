using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>
    /// Plain-language reasoning per antibody (round 3 #29): one line that says why the antibody has its status,
    /// built only from evidence the analysis already recorded: the rule-out cells and their strength and quality,
    /// the dosage signature or trend, the grade-aware likelihood ratio, the solver's role for it (member, masked,
    /// explained by another antibody, not separately demonstrated), the cells still needed for the lab's rule and
    /// the next test. For example: "anti-Jka: ruled out on 1 heterozygous cell (probably excluded); dosage pattern
    /// present; evidence favours anti-Jka 14:1; next: retest with a homozygous Jka+ Jkb- cell." It states
    /// evidence for review, never a diagnosis, and names the identification rule the analysis used ("the lab's
    /// 1+1 rule", "the lab's 3+3 rule or Fisher p ≤ 0.05"), never a fixed 3+3.
    /// </summary>
    public static class AntibodyReasoning
    {
        /// <summary>Likelihood ratios between these bounds read as "about even".</summary>
        public const double EvenLow = 0.5, EvenHigh = 2.0;

        /// <summary>The one-line reasoning for <paramref name="antibody"/> (anti-X); empty when the analysis has nothing on it.</summary>
        public static string Line(string antibody, AnalysisResult result)
        {
            if (string.IsNullOrWhiteSpace(antibody) || result == null) return string.Empty;
            var ag = antibody.StartsWith("anti-", StringComparison.Ordinal) ? antibody[5..] : antibody;
            var parts = new List<string>();
            var untypeable = result.UntypeableSpecificities.FirstOrDefault(u => string.Equals(u.Antibody, antibody, StringComparison.Ordinal));
            if (untypeable != null)
                return $"{antibody}: cannot be ruled out or supported from the current panels ({ag} is not typed); next: type {ag} on the linked cells or test cells typed for it.";

            bool suspected = result.Suspected.ContainsKey(antibody);
            bool ruledOut = result.RuledOut.ContainsKey(antibody);
            var evaluation = result.RuleoutEvaluations.FirstOrDefault(e => string.Equals(e.Antibody, antibody, StringComparison.Ordinal));
            var reconsidered = result.ReconsideredRuleoutFor(antibody);
            result.SuspectedStatistics.TryGetValue(antibody, out var st);
            var solution = result.AntibodySolution;
            string? next = null;

            // Status: the rule-out, or the identification rule, with the solver's role.
            if (ruledOut)
            {
                var cells = RuleoutCells(evaluation, result.RuledOut[antibody]);
                var strength = StrengthOf(result, antibody, evaluation);
                parts.Add($"ruled out on {cells}" + (strength == RuleoutStrength.ProbablyExcluded ? " (probably excluded)" : string.Empty));
                if (reconsidered != null)
                    parts.Add($"but evidence suggests a false-negative rule-out ({reconsidered.LikelihoodRatioDisplay}:1 on the cells {reconsidered.ExplainedBy} does not explain); not identified on this alone");
                if (reconsidered != null || strength == RuleoutStrength.ProbablyExcluded)
                    next = RetestFor(ag, evaluation);
            }
            if (st != null && (suspected || !ruledOut))
            {
                var rule = RuleName(result, st);
                if (st.MeetsIdentificationRule)
                    parts.Add(st.RuleMetBy == "fisher" && st.IdentificationPValue is double p
                        ? $"meets {rule} by Fisher p = {p.ToString("0.000", CultureInfo.InvariantCulture)} (not confirmed)"
                        : $"meets {rule} (not confirmed)");
                else if (st.NotSeparatelyDemonstratedBy is { Count: > 0 } by)
                {
                    parts.Add($"not separately demonstrated: every reactive {ag}+ cell is explained by {string.Join(" + ", by)}, " +
                              (st.NotSeparatelyDemonstratedCells > 0
                                  ? $"and its {st.NotSeparatelyDemonstratedCells} own {ag}+ cell(s) did not react (not ruled out)"
                                  : $"and no {ag}+ cell without their antigens has been tested (not ruled out)"));
                    next ??= $"test {ag}+ cells negative for {string.Join(" ", by.Select(b => AntigenOf(b) + "-"))}";
                }
                else if (st.MaskedBy.Count > 0)
                {
                    parts.Add($"possibly masked by {string.Join(" + ", st.MaskedBy)} (reaction strength points to it, but no reactive {ag}+ cell lacks their antigens)");
                    next ??= $"test {ag}+ cells negative for {string.Join(" ", st.MaskedBy.Select(b => AntigenOf(b) + "-"))}";
                }
                else if (st.ExplainedBy.Count > 0)
                {
                    parts.Add($"every reactive {ag}+ cell is explained by {string.Join(" + ", st.ExplainedBy)}" +
                              (st.LinkedTo.Count > 0 ? $" ({ag} usually travels with {string.Join("/", st.LinkedTo.Select(AntigenOf))})" : string.Empty) +
                              "; not needed to explain the panel, not excluded");
                    next ??= $"test {ag}+ cells negative for {string.Join(" ", st.ExplainedBy.Select(b => AntigenOf(b) + "-"))}";
                }
                else
                {
                    parts.Add($"short of {rule}" +
                              (st.ConflictingCells.Count > 0 ? $"; {st.ConflictingCells.Count} {ag}+ cell(s) that should react did not" : string.Empty));
                }
                if (solution != null && solution.Antibodies.Contains(antibody))
                    parts.Add(solution.Antibodies.Count == 1
                        ? "explains the reactive cells on its own"
                        : $"part of the best-fitting set {solution.Display}" + (solution.Added.Contains(antibody) ? " (added by the multiple-antibody solver)" : string.Empty));
                if (!st.MeetsIdentificationRule && (st.NeedPositiveCells > 0 || st.NeedNegativeCells > 0))
                    parts.Add(CellsNeeded(ag, st, rule));
            }
            else if (!ruledOut && evaluation != null)
            {
                parts.Add(evaluation.ObservedCount == 0 && evaluation.DosageExcludedCells.Count > 0
                    ? $"not ruled out: its {evaluation.DosageExcludedCells.Count} nonreactive {ag}+ cell(s) are heterozygous or of unknown zygosity"
                    : $"not ruled out ({evaluation.ObservedCount} of {evaluation.RequiredCount} rule-out cell(s))");
                if (evaluation.DosageExcludedCells.Count > 0) next ??= RetestFor(ag, evaluation);
            }
            if (parts.Count == 0) return string.Empty;

            // Dosage and the grade-aware likelihood.
            var dosage = result.DosageAssessments?.FirstOrDefault(d => string.Equals(d.Antibody, antibody, StringComparison.Ordinal) && (d.Signature || d.TrendPresent));
            if (dosage != null)
                parts.Add(dosage.Signature ? "dosage pattern present"
                    : $"dosage trend present (p = {dosage.TrendPValue.ToString("0.000", CultureInfo.InvariantCulture)})");
            if (result.EvidenceLikelihoods != null && result.EvidenceLikelihoods.TryGetValue(antibody, out var lr) && lr.LikelihoodRatio > 0)
                parts.Add(LikelihoodText(antibody, lr.LikelihoodRatio));

            // The next test: a recommended inventory cell that names the antibody, else the phenotype to ask for.
            var cell = result.SelectedCellRecommendations.FirstOrDefault(r => !r.IsExpired && Names(r, antibody));
            if (cell != null)
            {
                var where = string.IsNullOrWhiteSpace(cell.PanelName) ? $"cell {cell.CellNumber}" : $"{cell.PanelName} cell {cell.CellNumber}";
                parts.Add(next != null ? $"next: {next} ({where} is in the inventory)" : $"next: test {where}");
            }
            else if (next != null)
                parts.Add("next: " + next);

            return $"{antibody}: {string.Join("; ", parts)}.";
        }

        /// <summary>"the lab's 3+3 rule", "the lab's 1+1 rule or Fisher p ≤ 0.05", or "this analysis's …" when the rule was overridden.</summary>
        public static string RuleName(AnalysisResult result, SuspectedStatistics? st)
        {
            int n;
            string mode;
            if (result.SettingsUsed is LabSettings used)
            {
                n = Analysis.AnalysisRules.IdentificationCellCount(used);
                mode = Analysis.AnalysisRules.IdentificationRuleMode(used);
            }
            else
            {
                n = st?.IdentificationRequired is int r && r >= 1 && r <= 3 ? r : 3;
                mode = string.IsNullOrEmpty(st?.RuleMode) ? LabSettings.RuleModeCells : st!.RuleMode;
            }
            var whose = result.IdentificationRuleOverridden ? "this analysis's" : "the lab's";
            var cells = string.Create(CultureInfo.InvariantCulture, $"{n}+{n}");
            return mode switch
            {
                LabSettings.RuleModeFisher => $"{whose} Fisher p ≤ 0.05 rule",
                LabSettings.RuleModeEither => $"{whose} {cells} rule or Fisher p ≤ 0.05",
                _ => $"{whose} {cells} rule",
            };
        }

        private static string LikelihoodText(string antibody, double lr)
        {
            if (lr >= EvenLow && lr <= EvenHigh) return $"evidence about even ({LikelihoodMath.FormatRatio(lr)}:1)";
            return lr > EvenHigh
                ? $"evidence favours {antibody} {LikelihoodMath.FormatRatio(lr)}:1"
                : $"evidence is against {antibody} {LikelihoodMath.FormatRatio(1 / lr)}:1";
        }

        private static string CellsNeeded(string ag, SuspectedStatistics st, string rule)
        {
            var avoid = st.AvoidAntigens.Where(a => !string.Equals(a, ag, StringComparison.Ordinal)).ToList();
            var without = avoid.Count > 0 ? " " + string.Join(" ", avoid.Select(a => a + "-")) : string.Empty;
            var needs = new List<string>();
            if (st.NeedPositiveCells > 0) needs.Add($"{st.NeedPositiveCells} more reactive {ag}+{without} cell(s)");
            if (st.NeedNegativeCells > 0) needs.Add($"{st.NeedNegativeCells} more nonreactive {ag}-{without} cell(s)");
            return $"needs {string.Join(" and ", needs)} for {rule}";
        }

        /// <summary>"1 heterozygous cell", "2 homozygous cells and 1 heterozygous cell, 1 of reduced quality".</summary>
        private static string RuleoutCells(RuleoutEvaluation? e, int count)
        {
            if (e == null || e.Cells.Count == 0) return $"{count} qualifying cell{(count == 1 ? "" : "s")}";
            var donors = e.Cells.GroupBy(c => string.IsNullOrEmpty(c.DonorKey) ? $"{c.PanelId}/{c.CellNumber}" : c.DonorKey, StringComparer.Ordinal)
                .Select(g => g.First()).ToList();
            int full = donors.Count(c => c.FullExpression || c.IsHomozygous);
            int partial = donors.Count - full;
            var kinds = new List<string>();
            if (full > 0) kinds.Add($"{full} homozygous{(e.Antigen.Length > 0 && !AntigenConstants.AntitheticalPairs.ContainsKey(e.Antigen) ? " (no dosage)" : "")} cell{(full == 1 ? "" : "s")}");
            if (partial > 0) kinds.Add($"{partial} heterozygous cell{(partial == 1 ? "" : "s")}");
            var text = string.Join(" and ", kinds);
            int reduced = donors.Count(c => c.Quality == RuleoutQuality.Reduced);
            if (reduced > 0)
            {
                var why = donors.Where(c => c.Quality == RuleoutQuality.Reduced).SelectMany(c => c.QualityReasons).Distinct(StringComparer.Ordinal).Take(2).ToList();
                text += $", {reduced} of reduced quality" + (why.Count > 0 ? $" ({string.Join("; ", why)})" : string.Empty);
            }
            if (e.InvalidCells.Count > 0)
                text += $"; {e.InvalidCells.Count} more not counted (check cell did not react)";
            return text;
        }

        private static RuleoutStrength StrengthOf(AnalysisResult result, string antibody, RuleoutEvaluation? e) =>
            result.RuleoutStrengths != null && result.RuleoutStrengths.TryGetValue(antibody, out var s) ? s
            : e != null ? RuleoutStrengthText.Of(e) : RuleoutStrength.Excluded;

        /// <summary>A homozygous cell for a dosage antigen (Jka+ Jkb-), or an antigen-positive cell for one without dosage.</summary>
        private static string RetestFor(string ag, RuleoutEvaluation? e)
        {
            var enzyme = AntigenTreatmentEffects.GetCellEffect(CellTreatment.Ficin, ag) == AntigenEffect.Enhanced
                ? " (or an enzyme-treated cell, which enhances it)" : string.Empty;
            return AntigenConstants.AntitheticalPairs.TryGetValue(ag, out var partner)
                ? $"retest with a homozygous {ag}+ {partner}- cell{enzyme}"
                : $"retest with another {ag}+ cell{enzyme}";
        }

        private static bool Names(SelectedCellRecommendation r, string antibody) =>
            r.Distinguishes.Any(d => ContainsAntibody(d, antibody)) || ContainsAntibody(r.Explanation, antibody);

        /// <summary>True when <paramref name="text"/> names <paramref name="antibody"/> as a whole word (anti-K, not anti-Kpa).</summary>
        internal static bool ContainsAntibody(string? text, string antibody)
        {
            if (string.IsNullOrEmpty(text)) return false;
            int i = 0;
            while ((i = text.IndexOf(antibody, i, StringComparison.Ordinal)) >= 0)
            {
                int end = i + antibody.Length;
                if (end >= text.Length || !char.IsLetterOrDigit(text[end])) return true;
                i = end;
            }
            return false;
        }

        private static string AntigenOf(string antibody) =>
            antibody.StartsWith("anti-", StringComparison.Ordinal) ? antibody[5..] : antibody;
    }
}
