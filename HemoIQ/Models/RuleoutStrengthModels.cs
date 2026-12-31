using System.Collections.Generic;

namespace HemoIQ.Models
{
    /// <summary>
    /// How firmly an antibody is excluded (round 3 #3). The order matters: a higher value is a firmer
    /// exclusion, so the levels can be compared. <see cref="NotExcluded"/> is 0, the value an
    /// antibody gets when it has no rule-out evaluation at all.
    /// </summary>
    public enum RuleoutStrength
    {
        /// <summary>The configured rule-out criterion is not met; the antibody stays open.</summary>
        NotExcluded = 0,
        /// <summary>
        /// The criterion is met, but only on cells that may not show a weak antibody: heterozygous or
        /// variable-expression cells, cells whose quality is reduced (<see cref="RuleoutQuality"/>), or
        /// fewer good full-expression cells than the lab's "excluded" count (one cell by default).
        /// </summary>
        ProbablyExcluded = 1,
        /// <summary>
        /// The criterion is met on at least the lab's "excluded" count of good-quality full-expression
        /// cells (homozygous for a dosage antigen, or an antigen without dosage).
        /// </summary>
        Excluded = 2,
    }

    /// <summary>
    /// The quality of one nonreactive antigen-positive rule-out cell (round 3 #2). The reasons are
    /// on <see cref="RuleoutDetail.QualityReasons"/>.
    /// </summary>
    public enum RuleoutQuality
    {
        /// <summary>A valid negative on a cell that should show the antibody.</summary>
        Good = 0,
        /// <summary>
        /// Counted, but a weaker rule-out: the reagent cell was past its expiry date when tested, the
        /// run used a weaker method than the one the antibody reacts by (tube against PEG or gel), or
        /// the cell was not tested in the phase where this antibody reacts.
        /// </summary>
        Reduced = 1,
        /// <summary>Not counted: the AHG negative is invalid because its check cell did not react.</summary>
        Invalid = 2,
    }

    /// <summary>
    /// Whether the panel's reactions are weak overall (round 3 #9), for example every reactive cell
    /// w+ to 1+. In a weak batch a heterozygous cell can be just negative with a real antibody, so the
    /// analysis raises the heterozygous false-negative rate and does not count heterozygous rule-outs.
    /// </summary>
    public class WeakReactivityAssessment
    {
        /// <summary>True when the weak-batch adjustments are in effect for this analysis.</summary>
        public bool IsWeak { get; set; }
        /// <summary>"Auto" (detected from the grades), "On" (lab setting) or "Off".</summary>
        public string Mode { get; set; } = "Auto";
        /// <summary>Reactive panel cells (autocontrol excluded) the detector looked at.</summary>
        public int ReactiveCells { get; set; }
        /// <summary>The strongest grade among them, on the 0–4 scale (w+ = 0.5).</summary>
        public double StrongestGrade { get; set; }
        /// <summary>The heterozygous false-negative rate the likelihood used, in percent.</summary>
        public int HeterozygousFalseNegativePercent { get; set; }
        /// <summary>One sentence for the result and the report; empty when not weak.</summary>
        public string Explanation { get; set; } = string.Empty;
    }

    /// <summary>
    /// The patient's own typing for one antibody's antigen, as used in the main score (round 3 #21).
    /// Evidence for review, not a diagnosis.
    /// </summary>
    public class PhenotypeScoreEvidence
    {
        public string Antibody { get; set; } = string.Empty;
        public string Antigen { get; set; } = string.Empty;
        /// <summary>"+" or "-".</summary>
        public string PatientValue { get; set; } = string.Empty;
        /// <summary>"serology" or "genotype".</summary>
        public string Source { get; set; } = string.Empty;
        /// <summary>True when the genotype names a variant allele for this antigen (partial or weak antigen).</summary>
        public bool Variant { get; set; }
        /// <summary>The change made to the combined score (positive supports, negative marks down).</summary>
        public double ScoreAdjustment { get; set; }
        public string Explanation { get; set; } = string.Empty;
    }

    /// <summary>
    /// The prevalence prior of one antibody as this analysis used it (round 3 #22): one model for the
    /// solver and the likelihood.
    /// </summary>
    public class PrevalencePriorUse
    {
        public string Antibody { get; set; } = string.Empty;
        public double Prior { get; set; }
        /// <summary>"table", "lab" (a Preferences override) or "default".</summary>
        public string Source { get; set; } = "table";
        /// <summary>Common, LessCommon or Rare.</summary>
        public string Frequency { get; set; } = string.Empty;
    }

    /// <summary>Summary of rule-out strengths for the report and the "not excluded" list.</summary>
    public static class RuleoutStrengthText
    {
        public static string Display(RuleoutStrength strength) => strength switch
        {
            RuleoutStrength.Excluded => "Excluded",
            RuleoutStrength.ProbablyExcluded => "Probably excluded",
            _ => "Not excluded",
        };

        /// <summary>The level of an evaluation, with results saved before round 3 read from <see cref="RuleoutEvaluation.MeetsCriteria"/>.</summary>
        public static RuleoutStrength Of(RuleoutEvaluation evaluation) =>
            evaluation.Strength ?? (evaluation.MeetsCriteria ? RuleoutStrength.Excluded : RuleoutStrength.NotExcluded);

        /// <summary>Antibodies ruled out only as probably excluded, in name order.</summary>
        public static List<RuleoutEvaluation> ProbablyExcluded(IEnumerable<RuleoutEvaluation> evaluations)
        {
            var list = new List<RuleoutEvaluation>();
            foreach (var e in evaluations)
                if (Of(e) == RuleoutStrength.ProbablyExcluded) list.Add(e);
            list.Sort((a, b) => string.CompareOrdinal(a.Antibody, b.Antibody));
            return list;
        }
    }
}
