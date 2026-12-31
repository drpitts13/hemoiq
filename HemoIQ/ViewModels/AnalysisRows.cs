using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    // Display rows for the Analysis tab grids, built from an AnalysisResult by AnalysisRowMapper.

    public class SuspectedRow
    {
        public string Antibody { get; set; } = string.Empty;
        public string Score { get; set; } = string.Empty;
        public string FisherPValue { get; set; } = string.Empty;
        public string PatternScore { get; set; } = string.Empty;
        public string AgPositiveReactive { get; set; } = string.Empty;
        public string AgNegativeNonreactive { get; set; } = string.Empty;
        public string IdentificationRule { get; set; } = string.Empty;
        public bool MeetsIdentificationRule { get; set; }
        /// <summary>Multiple-antibody separation: "2 / 1", "Exempt (history)", or "-" when not evaluated.</summary>
        public string Separation { get; set; } = "-";
        public bool SeparationShort { get; set; }
        /// <summary>Supporting likelihood ratio (model-based, beside the Fisher score); "-" when not computed.</summary>
        public string LikelihoodRatio { get; set; } = "-";
        /// <summary>Posterior probability under the likelihood model and population prior; "-" when not computed.</summary>
        public string Posterior { get; set; } = "-";
        /// <summary>The full likelihood sentence (counts, error model, prior), shown as a tooltip.</summary>
        public string LikelihoodDetail { get; set; } = string.Empty;
        /// <summary>Explicit identification-rule status: met as 3 + 3, met by the lab rule, or what is missing.</summary>
        public string RuleStatus { get; set; } = "-";
        /// <summary>Possible, probable (needs selected cells) or meets the rule; never confirmed by the analyzer.</summary>
        public string Tier { get; set; } = "-";
        /// <summary>Why the candidate is in its tier, and any ranking note, shown as a tooltip.</summary>
        public string TierReason { get; set; } = string.Empty;
        /// <summary>The grade-aware "preponderance of evidence" likelihood ratio (round 3 #19); "-" when not computed.</summary>
        public string EvidenceRatio { get; set; } = "-";
        /// <summary>The grade-aware likelihood sentence, shown as a tooltip.</summary>
        public string EvidenceDetail { get; set; } = string.Empty;
        /// <summary>True when the antibody is ruled out but the evidence suggests a false-negative rule-out (round 3 #1).</summary>
        public bool Reconsidered { get; set; }

        /// <summary>The Explain Analysis text of this antibody (round 2 #39); empty when there is none.</summary>
        public string Why { get; set; } = string.Empty;

        /// <summary>The row tooltip: the identification-rule hint, then why.</summary>
        public string ToolTipText => WhyTooltip.Compose(MeetsIdentificationRule
            ? "Meets the identification cell rule. Double-click to add to Final ID."
            : "Does not yet meet the identification cell rule. Double-click to add to Final ID anyway.", Why);
    }

    public class RuleoutRow
    {
        public string Antibody { get; set; } = string.Empty;
        public int Count { get; set; }
        public int Required { get; set; }
        public bool MeetsRequired { get; set; }
        public bool IsClinicallySignificant { get; set; }
        public string Status { get; set; } = string.Empty;
        public string Explanation { get; set; } = string.Empty;
        /// <summary>Excluded, Probably excluded or Not excluded (round 3 #3); empty for results without evaluations.</summary>
        public string Strength { get; set; } = string.Empty;
        /// <summary>True when the antibody is ruled out only as probably excluded.</summary>
        public bool IsProbablyExcluded { get; set; }
        /// <summary>True when the evidence suggests a false-negative rule-out (round 3 #1): the antibody is back on the suspected list.</summary>
        public bool Reconsidered { get; set; }

        public const string ReconsideredStatus = "Ruled out, reconsider";

        /// <summary>The Explain Analysis text of this antibody (round 2 #39); empty when there is none.</summary>
        public string Why { get; set; } = string.Empty;

        /// <summary>The row tooltip: the rule-out criterion, then why.</summary>
        public string ToolTipText => WhyTooltip.Compose(Explanation, Why);

        public const string BlockedByDosage = "Blocked by dosage";

        public static RuleoutRow From(RuleoutEvaluation evaluation)
        {
            var cs = IsClinicallySignificantAntibody(evaluation.Antibody);
            return new RuleoutRow
            {
                Antibody = evaluation.Antibody,
                Count = evaluation.ObservedCount,
                Required = evaluation.RequiredCount,
                MeetsRequired = evaluation.MeetsCriteria,
                IsClinicallySignificant = cs,
                Status = evaluation.MeetsCriteria ? "Ruled out"
                    : evaluation.ObservedCount == 0 && evaluation.DosageExcludedCells.Count > 0 ? BlockedByDosage
                    : "In progress",
                Explanation = evaluation.Explanation,
                Strength = RuleoutStrengthText.Display(RuleoutStrengthText.Of(evaluation)),
                IsProbablyExcluded = RuleoutStrengthText.Of(evaluation) == RuleoutStrength.ProbablyExcluded,
            };
        }

        public static RuleoutRow From(string antibody, int count, int required)
        {
            var cs = IsClinicallySignificantAntibody(antibody);
            return new RuleoutRow
            {
                Antibody = antibody,
                Count = count,
                Required = required,
                MeetsRequired = count >= required,
                IsClinicallySignificant = cs,
                Status = FormatStatus(count, required, cs)
            };
        }

        public static bool IsClinicallySignificantAntibody(string? antibody)
        {
            if (string.IsNullOrWhiteSpace(antibody)) return false;
            foreach (var ag in AppSettings.Current.AcsAntigenList())
            {
                if (RuleoutPolicy.SameAntibody(antibody, $"anti-{ag}"))
                    return true;
            }
            return false;
        }

        public static string AbsorptionFinding(string kind) => kind switch
        {
            AbsorptionPatternClassifier.RemovedKind => "Reactivity lost",
            AbsorptionPatternClassifier.SurvivedKind => "Reactivity remained",
            AbsorptionPatternClassifier.MixedKind => "Conflicting",
            AbsorptionPatternClassifier.AutoRemovedKind => "Panreactivity lost",
            AbsorptionPatternClassifier.AutoResidualKind => "Residual reactivity",
            AbsorptionPatternClassifier.AutoSurvivedKind => "Reactivity remained",
            AbsorptionPatternClassifier.ResidualKind => "Not explained by adsorbed specificities",
            _ => kind
        };

        public static string FormatStatus(int count, int required, bool clinicallySignificant)
        {
            if (required <= 0) return count.ToString();
            if (count >= required)
                return clinicallySignificant ? $"Meets ACS ({required})" : $"Meets {required}";
            return clinicallySignificant
                ? $"{count} of {required} (ACS)"
                : $"{count} of {required}";
        }
    }

    public class PatternRow
    {
        public string Antibody { get; set; } = string.Empty;
        public int Matches { get; set; }
        public int Mismatches { get; set; }
        public string Confidence { get; set; } = string.Empty;
    }

    public class CombinationRow
    {
        public string Antibodies { get; set; } = string.Empty;
        public string IndividualScores { get; set; } = string.Empty;
        public string CombinationScore { get; set; } = string.Empty;
        public int BothSupport { get; set; }
        public int Ab1Only { get; set; }
        public int Ab2Only { get; set; }
        public int Neither { get; set; }
        /// <summary>
        /// For a common combination (round 3 #16): whether its usual pattern fits and the cells that would
        /// separate the pair; empty for other pairs.
        /// </summary>
        public string SeparationNote { get; set; } = string.Empty;
        /// <summary>The note as a tooltip; null (no tooltip) when there is none.</summary>
        public string? SeparationToolTip => string.IsNullOrWhiteSpace(SeparationNote) ? null : WhyTooltip.Wrap(SeparationNote);
    }

    public class GatedRuleoutRow
    {
        public string Antibody { get; set; } = string.Empty;
        public string TreatmentLabel { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
    }

    public class CrossPanelPairRow
    {
        public string Comparison { get; set; } = string.Empty;
        public string UntreatedCell { get; set; } = string.Empty;
        public string TreatedCell { get; set; } = string.Empty;
        public string MatchQuality { get; set; } = string.Empty;
        public string Disagreeing { get; set; } = string.Empty;
        public string Change { get; set; } = string.Empty;
    }

    public class TreatmentInferenceRow
    {
        public string RunLabel { get; set; } = string.Empty;
        public string Antibody { get; set; } = string.Empty;
        public string Observation { get; set; } = string.Empty;
    }

    public class AbsorptionConclusionRow
    {
        public string AbsorptionLabel { get; set; } = string.Empty;
        public string Antibody { get; set; } = string.Empty;
        public string Finding { get; set; } = string.Empty;
        public string SupportingCells { get; set; } = string.Empty;
        public string ConflictingCells { get; set; } = string.Empty;
        public string EvidenceScore { get; set; } = string.Empty;
        public string Explanation { get; set; } = string.Empty;
        public string AbsorbedOut { get; set; } = string.Empty;
        public string Surviving { get; set; } = string.Empty;
    }

    public class EvidenceCellRow
    {
        public string Kind { get; set; } = string.Empty;
        public string PanelName { get; set; } = string.Empty;
        public string RunLabel { get; set; } = string.Empty;
        public string CellNumber { get; set; } = string.Empty;
        public string IS { get; set; } = string.Empty;
        public string C37 { get; set; } = string.Empty;
        public string AHG { get; set; } = string.Empty;
        public string CC { get; set; } = string.Empty;
        public string Strongest { get; set; } = string.Empty;

        public static EvidenceCellRow From(EvidenceCell c, string kind) => new()
        {
            Kind = kind,
            PanelName = c.PanelName,
            RunLabel = c.RunLabel,
            CellNumber = c.CellNumber,
            IS = c.IS,
            C37 = c.C37,
            AHG = c.AHG,
            CC = c.CC,
            Strongest = $"{c.StrongestPhase} {c.StrongestValue}".Trim(),
        };
    }

    public class CandidateExplanationRow
    {
        public string Antibody { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string Supporting { get; set; } = string.Empty;
        /// <summary>
        /// Count of cells that block rule-out (typically antigen-positive and reactive),
        /// not Ag−-but-reactive pattern conflicts from the Suspected Antibodies tab.
        /// </summary>
        public string Conflicting { get; set; } = string.Empty;
        /// <summary>The plain-language reasoning line (round 3 #29); empty on analyses saved before it.</summary>
        public string Reasoning { get; set; } = string.Empty;
        public string Narrative { get; set; } = string.Empty;
    }

    public class PatientTypingRow
    {
        public string Antibody { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public string PatientValue { get; set; } = string.Empty;
        public string Explanation { get; set; } = string.Empty;
    }

    public class SelectedCellRow
    {
        public string PanelName { get; set; } = string.Empty;
        public string LotNumber { get; set; } = string.Empty;
        public string CellNumber { get; set; } = string.Empty;
        public string Profile { get; set; } = string.Empty;
        public string Score { get; set; } = string.Empty;
        public string Explanation { get; set; } = string.Empty;
    }

    /// <summary>An in-stock selected-cell inventory vial suggested for this analysis.</summary>
    public class InventoryMatchRow
    {
        public InventoryMatchRow(HemoIQ.Services.InventoryMatch m)
        {
            CellLabel = m.Vial.CellLabel;
            Source = string.Join(" ", new[] { m.Vial.Source, m.Vial.LotNumber }.Where(s => !string.IsNullOrWhiteSpace(s)));
            Profile = m.Vial.ProfileDisplay;
            Stock = $"{m.Vial.VialCount} vial(s)" + (string.IsNullOrWhiteSpace(m.Vial.Location) ? "" : $" · {m.Vial.Location}");
            Expires = m.Vial.ExpirationDate ?? "";
            Score = m.Score.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Explanation = m.Explanation;
        }

        public string CellLabel { get; }
        public string Source { get; }
        public string Profile { get; }
        public string Stock { get; }
        public string Expires { get; }
        public string Score { get; }
        public string Explanation { get; }
    }

    public class RuleoutDetailRow
    {
        public string PanelName { get; set; } = string.Empty;
        public string RunLabel { get; set; } = string.Empty;
        public string CellNumber { get; set; } = string.Empty;
        public string Zygosity { get; set; } = string.Empty;
        /// <summary>
        /// "Yes" when the cell counted toward the rule-out ("Yes (reduced: …)" for a reduced-quality cell);
        /// "No (dosage)" when left out for zygosity; "No (check cell)" when the check cell did not react.
        /// </summary>
        public string Counted { get; set; } = string.Empty;
        public string IS { get; set; } = string.Empty;
        public string C37 { get; set; } = string.Empty;
        public string AHG { get; set; } = string.Empty;
        public string CC { get; set; } = string.Empty;

        /// <summary>
        /// Same check-cell warning as the reactions grid: AHG is negative and
        /// the check cell did not react.
        /// </summary>
        public bool IsCcInvalid =>
            ReactionGrade.IsNegative(AHG) && !ReactionGrade.IsPositive(CC);
    }

    public class DosageRow
    {
        public string Antibody { get; set; } = string.Empty;
        public string Antigen { get; set; } = string.Empty;
        public string AvgHomozygous { get; set; } = string.Empty;
        public string AvgHeterozygous { get; set; } = string.Empty;
        public int HomozygousCount { get; set; }
        public int HeterozygousCount { get; set; }
        public string Severity { get; set; } = string.Empty;
    }
}
