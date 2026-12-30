using System;
using System.Collections.Generic;
using System.Globalization;

namespace HemoIQ.Models
{
    /// <summary>
    /// Weighted cell counts behind one candidate's likelihood ratio. Antigen-positive cells are split
    /// into full-expression cells (homozygous, or an antigen without dosage) and heterozygous cells of
    /// a dosage antigen, which a weak antibody may miss more often.
    /// </summary>
    public sealed class LikelihoodCounts
    {
        public double AgPositiveReactive { get; set; }
        public double AgPositiveNonreactive { get; set; }
        public double HeterozygousReactive { get; set; }
        public double HeterozygousNonreactive { get; set; }
        public double AgNegativeReactive { get; set; }
        public double AgNegativeNonreactive { get; set; }

        public double Total =>
            AgPositiveReactive + AgPositiveNonreactive + HeterozygousReactive + HeterozygousNonreactive +
            AgNegativeReactive + AgNegativeNonreactive;

        public double Reactive => AgPositiveReactive + HeterozygousReactive + AgNegativeReactive;
    }

    /// <summary>The error model of the likelihood ratio: probabilities of a false reaction.</summary>
    public sealed class LikelihoodErrorModel
    {
        /// <summary>P(reactive | antigen-negative cell, antibody present): a false-positive reaction.</summary>
        public double FalsePositive { get; init; } = 0.02;
        /// <summary>P(nonreactive | full-expression antigen-positive cell, antibody present).</summary>
        public double FalseNegative { get; init; } = 0.05;
        /// <summary>P(nonreactive | heterozygous cell of a dosage antigen, antibody present).</summary>
        public double HeterozygousFalseNegative { get; init; } = 0.20;

        public static LikelihoodErrorModel From(LabSettings settings) => new()
        {
            FalsePositive = settings.LikelihoodFalsePositivePercent / 100.0,
            FalseNegative = settings.LikelihoodFalseNegativePercent / 100.0,
            HeterozygousFalseNegative = settings.LikelihoodHeterozygousFalseNegativePercent / 100.0,
        };

        public string Describe() =>
            FormattableString.Invariant(
                $"false-positive {FalsePositive * 100:0.#}%, false-negative {FalseNegative * 100:0.#}%, heterozygous false-negative {HeterozygousFalseNegative * 100:0.#}%");
    }

    /// <summary>
    /// Supporting likelihood-ratio evidence for one candidate antibody, shown beside the Fisher score.
    /// It never changes which antibodies are suspected or ruled out. Not a diagnosis.
    /// </summary>
    public sealed class CandidateLikelihood
    {
        public string Antibody { get; set; } = string.Empty;
        public string Antigen { get; set; } = string.Empty;
        public LikelihoodCounts Counts { get; set; } = new();
        /// <summary>Probability of a reaction on any cell if the antibody is absent (smoothed reactive share).</summary>
        public double NullReactiveRate { get; set; }
        public double Log10LikelihoodRatio { get; set; }
        public double LikelihoodRatio { get; set; }
        public double Prior { get; set; }
        /// <summary>True when the prior came from the table; false for the default prior.</summary>
        public bool PriorFromTable { get; set; }
        /// <summary>"lab" (a Preferences override), "table" or "default" (round 3 #22); empty on older results.</summary>
        public string PriorSource { get; set; } = string.Empty;
        public double Posterior { get; set; }
        public string ErrorModel { get; set; } = string.Empty;

        // ── Ordinal ("preponderance of evidence") likelihood, round 3 #19 ──────

        /// <summary>"binary" (reactive or not; the suspected-antibody figure) or "ordinal" (grade-aware); empty on older results.</summary>
        public string Model { get; set; } = string.Empty;
        /// <summary>True when the grades varied enough to be read (strong against weak reactions).</summary>
        public bool GradesUsed { get; set; }
        /// <summary>The heterozygous false-negative rate used for this antibody (the panel's dosage estimate or the lab's rate).</summary>
        public double HeterozygousFalseNegativeUsed { get; set; }
        /// <summary>True when the rate came from this panel's dosage evidence (round 3 #7).</summary>
        public bool DosageRateFromPanel { get; set; }
        /// <summary>Donor cells nonreactive untreated but reactive after ficin or papain, read as reactive (round 3 #8).</summary>
        public int EnzymeEnhancedCells { get; set; }
        /// <summary>Distinct donor cells read.</summary>
        public int DonorCells { get; set; }
        /// <summary>
        /// Antigen-positive readings by tube AHG only for an antibody that reacts only by PEG, gel or solid phase in
        /// this specimen, read as low-sensitivity evidence (round 3 follow-up; 0 on older results).
        /// </summary>
        public int LowSensitivityReadings { get; set; }

        public string LikelihoodRatioDisplay => LikelihoodMath.FormatRatio(LikelihoodRatio);

        public string PosteriorDisplay =>
            Posterior >= 0.9995 ? ">99.9%"
            : Posterior < 0.0005 ? "<0.1%"
            : (Posterior * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";

        /// <summary>One sentence for the explanation and the report.</summary>
        public string Summary =>
            FormattableString.Invariant(
                $"Supporting evidence (likelihood model): likelihood ratio {LikelihoodRatioDisplay} for {Antibody} ") +
            FormattableString.Invariant(
                $"({Counts.AgPositiveReactive + Counts.HeterozygousReactive:0.#} Ag+ reactive, {Counts.AgPositiveNonreactive + Counts.HeterozygousNonreactive:0.#} Ag+ nonreactive, ") +
            FormattableString.Invariant(
                $"{Counts.AgNegativeReactive:0.#} Ag− reactive, {Counts.AgNegativeNonreactive:0.#} Ag− nonreactive; {ErrorModel}); ") +
            FormattableString.Invariant(
                $"with a {(PriorSource == "lab" ? "laboratory" : PriorFromTable ? "population" : "default")} prior of {Prior:0.0##} the posterior is {PosteriorDisplay}. ") +
            "Model-based support beside the Fisher score, not a diagnosis";
    }

    /// <summary>Hand-checkable arithmetic of the likelihood ratio and posterior.</summary>
    public static class LikelihoodMath
    {
        public static string FormatRatio(double lr)
        {
            if (double.IsPositiveInfinity(lr) || lr >= 1e6) return ">1,000,000";
            if (lr < 1e-6) return "<0.000001";
            if (lr >= 100) return lr.ToString("#,0", CultureInfo.InvariantCulture);
            if (lr >= 1) return lr.ToString("0.0", CultureInfo.InvariantCulture);
            return lr.ToString("0.000", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Explicit identification-rule status of one candidate: met as 3 + 3, met by the lab's smaller rule
    /// (2 + 2 or 1 + 1, including 2 + 3 and 3 + 2 cell sets), or not met with what is missing.
    /// </summary>
    public sealed class IdentificationRuleCheck
    {
        public int Required { get; set; }
        public int AgPositiveReactive { get; set; }
        public int AgNegativeNonreactive { get; set; }
        public bool MeetsLabRule { get; set; }
        public bool MeetsThreePlusThree { get; set; }
        public List<string> Missing { get; set; } = new();
        public string Status { get; set; } = string.Empty;
    }
}
