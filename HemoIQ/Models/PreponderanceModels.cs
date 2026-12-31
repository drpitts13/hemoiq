using System;
using System.Collections.Generic;
using System.Globalization;

namespace HemoIQ.Models
{
    /// <summary>
    /// The dosage evidence for one antibody to an antigen with an antithetical partner (round 3 #6, #7),
    /// from <c>DosageEvidenceStage</c>: homozygous against heterozygous antigen-positive cells, with
    /// untreated and enzyme-treated runs kept apart and the grade trend tested per phase. Evidence for
    /// review, not a diagnosis.
    /// </summary>
    public sealed class DosageAssessment
    {
        public string Antibody { get; set; } = string.Empty;
        public string Antigen { get; set; } = string.Empty;
        /// <summary>The runs read: "untreated" or "enzyme" (ficin or papain).</summary>
        public string Group { get; set; } = string.Empty;
        /// <summary>Distinct donor cells, homozygous and reactive.</summary>
        public int HomozygousReactive { get; set; }
        public int HomozygousNonreactive { get; set; }
        public int HeterozygousReactive { get; set; }
        public int HeterozygousNonreactive { get; set; }
        /// <summary>Mean strongest grade (0–4, w+ = 0.5) of the homozygous and heterozygous cells, nonreactive cells included.</summary>
        public double AvgHomozygous { get; set; }
        public double AvgHeterozygous { get; set; }
        /// <summary>The phase with the strongest grade trend: "IS/RT", "37 °C" or "AHG"; empty when none was tested.</summary>
        public string Phase { get; set; } = string.Empty;
        /// <summary>One-sided Mann–Whitney p for "homozygous cells react more strongly than heterozygous cells" in <see cref="Phase"/>; 1 when not tested.</summary>
        public double TrendPValue { get; set; } = 1;
        /// <summary>True when the trend test is significant (p ≤ the dosage trend alpha) and the homozygous mean is higher.</summary>
        public bool TrendPresent { get; set; }
        /// <summary>
        /// The dosage signature (#6): every reactive antigen-positive cell homozygous and every nonreactive
        /// antigen-positive cell heterozygous, with enough cells of each.
        /// </summary>
        public bool Signature { get; set; }
        /// <summary>
        /// Another antigen on every reactive antigen-positive cell and on no nonreactive one, which explains the
        /// picture as well as dosage does; the signature and trend are then not read. Empty when none.
        /// </summary>
        public string ConfoundedBy { get; set; } = string.Empty;
    }

    /// <summary>
    /// One enzyme comparison for an enzyme-enhanced antigen (round 3 #8): the same cell (or a cell of the
    /// same donor, or a profile-matched cell of another panel) tested untreated and after ficin or papain.
    /// </summary>
    public sealed class EnzymeEnhancementObservation
    {
        public string Antibody { get; set; } = string.Empty;
        public string Antigen { get; set; } = string.Empty;
        /// <summary>"enhanced" (nonreactive untreated, reactive after enzyme) or "enzyme rule-out" (homozygous cell nonreactive after enzyme).</summary>
        public string Kind { get; set; } = string.Empty;
        public string UntreatedCell { get; set; } = string.Empty;
        public string TreatedCell { get; set; } = string.Empty;
        /// <summary>"same cell", "same donor" or "matched by antigen profile" (cross-panel pairing).</summary>
        public string Pairing { get; set; } = string.Empty;
        /// <summary>Donor key of the untreated cell, for the likelihood; empty for a cross-panel pair or an enzyme rule-out.</summary>
        public string UntreatedDonorKey { get; set; } = string.Empty;
        public int UntreatedRunId { get; set; }
        public string UntreatedCellNumber { get; set; } = string.Empty;
        public string Explanation { get; set; } = string.Empty;

        public const string EnhancedKind = "enhanced";
        public const string EnzymeRuleoutKind = "enzyme rule-out";
    }

    /// <summary>
    /// A ruled-out antibody the evidence strongly favours (round 3 #1): "ruled out, but evidence suggests
    /// a false-negative rule-out". It stays ruled out under the lab's rule, returns to the suspected list
    /// below every antibody that is not ruled out, never meets the identification rule on this alone,
    /// and comes with a retest recommendation. Evidence for review, not a diagnosis.
    /// </summary>
    public sealed class ReconsideredRuleout
    {
        public string Antibody { get; set; } = string.Empty;
        public string Antigen { get; set; } = string.Empty;
        /// <summary>The rule-out strength from the rule-out stage (round 3 #3).</summary>
        public RuleoutStrength Strength { get; set; }
        /// <summary>The likelihood ratio on the cells the best explaining set leaves unexplained.</summary>
        public double LikelihoodRatio { get; set; }
        public double Log10LikelihoodRatio { get; set; }
        /// <summary>The ratio needed: the lab's threshold, times the "excluded" multiplier for a firm exclusion.</summary>
        public double Threshold { get; set; }
        /// <summary>The explaining set whose cells were set aside ("anti-E + anti-c"), or "none".</summary>
        public string ExplainedBy { get; set; } = string.Empty;
        /// <summary>Distinct donor cells the set does not explain that were read.</summary>
        public int CellsConsidered { get; set; }
        /// <summary>Reactive antigen-positive donor cells among them.</summary>
        public int ReactiveAntigenPositive { get; set; }
        /// <summary>The rule-out cells, as "Panel cell 4 (run): heterozygous, reduced quality (…)".</summary>
        public List<string> RuleoutCells { get; set; } = new();
        /// <summary>The supporting facts: dosage signature, enzyme enhancement, reduced-quality rule-out cells.</summary>
        public List<string> Evidence { get; set; } = new();
        /// <summary>Which cell to retest, how, and why.</summary>
        public string Retest { get; set; } = string.Empty;
        /// <summary>One sentence for the explanation, the grid and the report.</summary>
        public string Reason { get; set; } = string.Empty;

        // ── Round 3 follow-up (robust explaining set, single-cell threshold, ranking) ──

        /// <summary>
        /// Which explaining set gave the evidence: "the solver's best set", "an alternative set of the solver",
        /// one of those less its implausible members, or "the suspected antibodies". Empty on older results.
        /// </summary>
        public string ExplainingSetBasis { get; set; } = string.Empty;
        /// <summary>Members of that set left out as implausible for the reactions they explain, with the reason.</summary>
        public List<string> SetAside { get; set; } = new();
        /// <summary>True when the lower single-cell threshold (one rule-out cell, reduced quality or the only discordant cell) was used.</summary>
        public bool SingleCellThreshold { get; set; }
        /// <summary>Suspects moved below this antibody because their evidence is weaker, conflicting or explained by others.</summary>
        public List<string> RankedAbove { get; set; } = new();

        public string LikelihoodRatioDisplay => LikelihoodMath.FormatRatio(LikelihoodRatio);

        public string ThresholdDisplay => Threshold.ToString("#,0", CultureInfo.InvariantCulture);
    }
}
