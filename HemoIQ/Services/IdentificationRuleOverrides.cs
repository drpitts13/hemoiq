using System;
using System.Globalization;
using HemoIQ.Models;
using HemoIQ.Services.Analysis;

namespace HemoIQ.Services
{
    /// <summary>
    /// The per-analysis identification rule (round 3 #31). The lab-wide rule (N + N, Fisher or Either, in
    /// Preferences) is the default; a specimen may carry an override (<see cref="IdentificationRuleOverride"/>)
    /// that changes N, the method or both for that analysis only. The analyzer applies it to its own copy
    /// of the settings before any stage runs (<see cref="Apply"/>), so every stage, the stored snapshot and
    /// the explanations use the rule in force, and the shared settings are never changed.
    /// </summary>
    public static class IdentificationRuleOverrides
    {
        /// <summary>Longest reason stored for an override.</summary>
        public const int MaxReasonLength = 500;

        /// <summary>Audit action when an override is set or changed.</summary>
        public const string SetAction = "set_identification_rule_override";

        /// <summary>Audit action when an override is cleared (the analysis returns to the lab default).</summary>
        public const string ClearAction = "clear_identification_rule_override";

        /// <summary>
        /// Checks and normalizes an override: N 1 to 3 or null, a known method or null, at least one of the
        /// two, and a non-blank reason of at most <see cref="MaxReasonLength"/> characters.
        /// </summary>
        public static (int? CellCount, string? RuleMode, string Reason) Validate(int? cellCount, string? ruleMode, string? reason)
        {
            var mode = string.IsNullOrWhiteSpace(ruleMode) ? null : ruleMode.Trim();
            if (cellCount is int n && (n < 1 || n > 3))
                throw new InvalidOperationException("The identification rule cell count must be 1, 2 or 3 (1+1, 2+2 or 3+3).");
            if (mode != null && Array.IndexOf(LabSettings.IdentificationRuleModes, mode) < 0)
                throw new InvalidOperationException("The identification rule method must be 3+3 (cell count), Fisher or Either.");
            if (cellCount == null && mode == null)
                throw new InvalidOperationException(
                    "Choose a cell count, a method or both for this analysis, or clear the override to use the lab default.");
            var r = reason?.Trim() ?? string.Empty;
            if (r.Length == 0)
                throw new ReasonRequiredException("A reason is required to change the identification rule for this analysis.",
                    new[] { "identification rule for this analysis" });
            if (r.Length > MaxReasonLength)
                throw new InvalidOperationException($"The reason is longer than {MaxReasonLength} characters.");
            return (cellCount, mode, r);
        }

        /// <summary>
        /// A copy of <paramref name="settings"/> with the override's N and method in place of the lab's.
        /// The input is never changed. Without an override the copy has the lab's values.
        /// </summary>
        public static LabSettings Apply(LabSettings settings, IdentificationRuleOverride? ruleOverride)
        {
            ArgumentNullException.ThrowIfNull(settings);
            var copy = settings.Clone();
            if (ruleOverride == null) return copy;
            if (ruleOverride.CellCount is int n && n >= 1 && n <= 3)
                copy.IdentificationCellCount = n;
            if (ruleOverride.RuleMode != null && Array.IndexOf(LabSettings.IdentificationRuleModes, ruleOverride.RuleMode) >= 0)
                copy.IdentificationRuleMode = ruleOverride.RuleMode;
            return copy;
        }

        /// <summary>The rule in words, as the results and the report state it: "1 + 1", "Fisher p ≤ 0.05" or "3 + 3 or Fisher p ≤ 0.05".</summary>
        public static string RuleText(LabSettings settings)
        {
            var n = AnalysisRules.IdentificationCellCount(settings);
            var cells = string.Create(CultureInfo.InvariantCulture, $"{n} + {n}");
            return AnalysisRules.IdentificationRuleMode(settings) switch
            {
                LabSettings.RuleModeFisher => "Fisher p ≤ 0.05",
                LabSettings.RuleModeEither => cells + " or Fisher p ≤ 0.05",
                _ => cells,
            };
        }

        /// <summary>
        /// Records the rule actually used on the result: the rule in words, N and the method, the lab's own
        /// rule, and the override (who, when, why) when there was one; the override is also added to the rule
        /// configuration note, so the summary and the explanation say so.
        /// </summary>
        /// <param name="labRule">The lab-wide rule in words when overridden; null means <paramref name="used"/> is the lab's rule.</param>
        public static void Record(AnalysisResult result, LabSettings used, IdentificationRuleOverride? ruleOverride, string? labRule)
        {
            ArgumentNullException.ThrowIfNull(result);
            result.IdentificationRuleUsed = RuleText(used);
            result.IdentificationRuleCellCount = AnalysisRules.IdentificationCellCount(used);
            result.IdentificationRuleMethod = AnalysisRules.IdentificationRuleMode(used);
            result.LabIdentificationRule = labRule ?? RuleText(used);
            result.IdentificationRuleOverridden = ruleOverride != null;
            result.IdentificationRuleOverride = ruleOverride;
            if (ruleOverride != null)
            {
                var sentence = OverrideSentence(result);
                result.RuleConfigurationNote = string.IsNullOrWhiteSpace(result.RuleConfigurationNote)
                    ? sentence
                    : result.RuleConfigurationNote + " " + sentence;
            }
        }

        /// <summary>"The identification rule 1 + 1 was set for this analysis only by tech on 2026-12-30 10:00: reason (lab default 3 + 3 or Fisher p ≤ 0.05)."</summary>
        public static string OverrideSentence(AnalysisResult result)
        {
            var o = result.IdentificationRuleOverride;
            if (o == null) return string.Empty;
            return $"The identification rule {result.IdentificationRuleUsed} was set for this analysis only by {Who(o)} on {When(o)}: " +
                   $"{o.Reason} (lab default {result.LabIdentificationRule}).";
        }

        /// <summary>
        /// One line for the result and the printed report: the rule in force, and for an override who set it,
        /// when and why, and the lab's default. Empty for a result without a recorded rule.
        /// </summary>
        public static string Banner(AnalysisResult result)
        {
            if (string.IsNullOrEmpty(result.IdentificationRuleUsed)) return string.Empty;
            var o = result.IdentificationRuleOverride;
            if (!result.IdentificationRuleOverridden || o == null)
                return $"Identification rule: {result.IdentificationRuleUsed} (lab default).";
            return $"Identification rule for this analysis: {result.IdentificationRuleUsed}, overridden by {Who(o)} on {When(o)}: " +
                   $"{o.Reason}. Lab default: {result.LabIdentificationRule}.";
        }

        private static string Who(IdentificationRuleOverride o) => string.IsNullOrWhiteSpace(o.SetBy) ? "unknown" : o.SetBy;

        private static string When(IdentificationRuleOverride o) => string.IsNullOrWhiteSpace(o.SetAt) ? "an unrecorded time" : o.SetAt;
    }
}
