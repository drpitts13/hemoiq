using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace HemoIQ.Models
{
    public class AnalysisResult
    {
        public string SpecimenId { get; set; } = string.Empty;
        public Dictionary<string, int> RuledOut { get; set; } = new();
        public List<RuleoutEvaluation> RuleoutEvaluations { get; set; } = new();
        public Dictionary<string, double> Suspected { get; set; } = new();
        public Dictionary<string, SuspectedStatistics> SuspectedStatistics { get; set; } = new();
        public List<PatternMatch> PatternMatches { get; set; } = new();
        public Dictionary<string, List<RuleoutDetail>> DetailedRuleouts { get; set; } = new();
        public Dictionary<string, SuspectedEvidence> SuspectedEvidence { get; set; } = new();
        public List<AntibodyCombination> Combinations { get; set; } = new();
        public Dictionary<string, Dictionary<string, double>> PhraseProbabilities { get; set; } = new();
        public List<DosageEffect> DosageEffects { get; set; } = new();
        public List<string> Suggestions { get; set; } = new();
        /// <summary>Suggested separation criterion for antibodies called together; empty with fewer than two.</summary>
        public List<SeparationEvaluation> SeparationEvaluations { get; set; } = new();
        public List<string> UntypedClinicallySignificant { get; set; } = new();
        public List<UntypeableSpecificity> UntypeableSpecificities { get; set; } = new();
        public List<SelectedCellRecommendation> SelectedCellRecommendations { get; set; } = new();
        public List<PatientTypingConsideration> PatientTypingConsiderations { get; set; } = new();
        public bool PatientPhenotypeUnreliable { get; set; }
        /// <summary>Why patient typing was or was not usable, from the specimen transfusion record.</summary>
        public string TransfusionContextNote { get; set; } = string.Empty;
        /// <summary>Known antibodies whose antigen-negative requirement is not on the patient record.</summary>
        public List<string> TransfusionRequirementNotes { get; set; } = new();
        public List<CandidateExplanation> CandidateExplanations { get; set; } = new();
        public List<string> SpecialReactionNotes { get; set; } = new();
        /// <summary>
        /// Clinical workflow notes (round 2): anti-CD38 and DTT guidance, warm-autoantibody adsorption plan and
        /// aliquot rule-outs, eluate interpretation, evanescent history, specimen age. Evidence, not a diagnosis.
        /// </summary>
        public List<string> ClinicalWorkupNotes { get; set; } = new();
        public List<ReactionPatternNote> ReactionPatterns { get; set; } = new();
        /// <summary>
        /// Antibodies found by the second pass: scored only on the cells the leading antibody
        /// cannot explain. Each one is also in <see cref="Suspected"/>. Analytical evidence, not a diagnosis.
        /// </summary>
        public List<ResidualFinding> ResidualFindings { get; set; } = new();
        public string RuleEngineVersion { get; set; } = string.Empty;
        public string RuleConfigurationNote { get; set; } = string.Empty;
        public string AnalyzedBy { get; set; } = string.Empty;
        public string OperatorNote { get; set; } = string.Empty;

        // ── Identification rule in force (round 3 #31) ────────────────────────

        /// <summary>
        /// The identification rule this analysis used, in words ("1 + 1", "Fisher p ≤ 0.05", "3 + 3 or Fisher p ≤ 0.05"):
        /// the lab's rule, or the specimen's per-analysis override. Empty for a result not made by the analyzer.
        /// </summary>
        public string IdentificationRuleUsed { get; set; } = string.Empty;
        /// <summary>N of the rule used (1 to 3); 0 when not recorded.</summary>
        public int IdentificationRuleCellCount { get; set; }
        /// <summary>The method used: "3+3" (cell count), "Fisher" or "Either"; empty when not recorded.</summary>
        public string IdentificationRuleMethod { get; set; } = string.Empty;
        /// <summary>The lab-wide rule from Preferences, in words, for comparison with an override.</summary>
        public string LabIdentificationRule { get; set; } = string.Empty;
        /// <summary>True when the rule was overridden for this analysis only.</summary>
        public bool IdentificationRuleOverridden { get; set; }
        /// <summary>The override (values, who, when and why) when <see cref="IdentificationRuleOverridden"/>; null otherwise.</summary>
        public IdentificationRuleOverride? IdentificationRuleOverride { get; set; }

        // ── Special-panel inference outputs ───────────────────────────────────

        /// <summary>
        /// Antibodies whose rule-outs were suppressed because the relevant antigen
        /// was destroyed on the treated cells used to generate the negative reactions.
        /// e.g. anti-Fya cannot be ruled out from ficin-treated cells.
        /// </summary>
        public List<GatedRuleout> GatedRuleouts { get; set; } = new();

        /// <summary>
        /// Clinical inferences drawn by comparing treated vs untreated runs,
        /// e.g. "Reactivity lost on ficin cells → Fya system suspect".
        /// </summary>
        public List<TreatmentInference> TreatmentInferences { get; set; } = new();

        /// <summary>
        /// Conclusions about which antibodies survived each allogeneic absorption step.
        /// </summary>
        public List<AbsorptionConclusion> AbsorptionConclusions { get; set; } = new();

        /// <summary>
        /// Sentences naming specificities whose ordinary probability and pattern
        /// scores ignored an adsorbed aliquot because that aliquot is expected
        /// to remove them. Analytical exclusion, not a diagnosis.
        /// </summary>
        public List<string> AdsorptionScoreExclusions { get; set; } = new();

        /// <summary>
        /// Whether the specimen can result as All Clinically Significant Antibodies Ruled Out.
        /// </summary>
        public AcsEvaluation Acs { get; set; } = new();

        /// <summary>
        /// Supporting likelihood-ratio and posterior evidence for each suspected antibody, keyed by
        /// antibody. Shown beside the Fisher score; it changes no verdict. Not a diagnosis.
        /// </summary>
        public Dictionary<string, CandidateLikelihood> Likelihoods { get; set; } = new();

        /// <summary>
        /// Treated runs compared with an untreated run on a different panel, cells matched by
        /// antigen profile. Evidence for review, not a diagnosis.
        /// </summary>
        public List<CrossPanelTreatmentComparison> CrossPanelTreatmentComparisons { get; set; } = new();

        /// <summary>
        /// The smallest antibody set that explains the reactive cells (multiple-antibody solver), or
        /// null when the solver does not apply (no reactive cells, reactive autocontrol). Evidence only.
        /// </summary>
        public AntibodySetSolution? AntibodySolution { get; set; }

        /// <summary>Per candidate short of the identification rule: the cells still needed and where to find them.</summary>
        public List<IdentificationGapPlan> IdentificationGapPlans { get; set; } = new();

        /// <summary>Guided workups (high-prevalence antibody, low-incidence antibody). Decision support only.</summary>
        public List<WorkupRecommendation> WorkupRecommendations { get; set; } = new();

        /// <summary>
        /// Interference found before rule-outs and scoring (cold autoantibody, HTLA, rouleaux, anti-CD38) and the
        /// cells or runs those stages read as not read because of it (round 3 #23–#25). Evidence for review.
        /// </summary>
        public List<InterferenceAdjustment> InterferenceAdjustments { get; set; } = new();

        /// <summary>The passive anti-D assessment when anti-D is suspected within the RhIG window (round 3 #26), else null.</summary>
        public PassiveAntiDFinding? PassiveAntiD { get; set; }

        /// <summary>Per adsorbed aliquot: antibodies removed, expected to remain, and completeness (round 3 #27).</summary>
        public List<AdsorptionAssessment> AdsorptionAssessments { get; set; } = new();

        /// <summary>
        /// The pipeline stages that produced this result, in order, with elapsed time and a short
        /// summary for each. Diagnostic only: not serialized and not part of the stored snapshot.
        /// </summary>
        [JsonIgnore]
        public List<AnalysisStageTrace> StageTrace { get; set; } = new();

        /// <summary>
        /// The run's own copy of the lab settings, the values every stage used (the stored snapshot
        /// records these). Lets a caller score or display the result, or re-run the analysis, with the
        /// same settings. Not serialized; null for a result not made by the pipeline.
        /// </summary>
        [JsonIgnore]
        public LabSettings? SettingsUsed { get; set; }

        // ── Evidence foundations (round 3) ────────────────────────────────────

        /// <summary>
        /// How firmly each evaluated antibody is excluded (round 3 #3): Excluded, ProbablyExcluded or
        /// NotExcluded. An antibody missing here is not excluded (see <see cref="RuleoutStrengthOf"/>).
        /// </summary>
        public Dictionary<string, RuleoutStrength> RuleoutStrengths { get; set; } = new();

        /// <summary>The rule-out strength of an antibody; NotExcluded when it was not evaluated.</summary>
        public RuleoutStrength RuleoutStrengthOf(string antibody)
        {
            foreach (var (key, value) in RuleoutStrengths)
                if (Services.RuleoutPolicy.SameAntibody(key, antibody)) return value;
            foreach (var e in RuleoutEvaluations)
                if (Services.RuleoutPolicy.SameAntibody(e.Antibody, antibody)) return RuleoutStrengthText.Of(e);
            return RuleoutStrength.NotExcluded;
        }

        /// <summary>The weak-reactivity (weak batch) assessment of round 3 #9; null on older results.</summary>
        public WeakReactivityAssessment? WeakReactivity { get; set; }

        /// <summary>The patient's typing as used in the main score, per antibody (round 3 #21).</summary>
        public Dictionary<string, PhenotypeScoreEvidence> PhenotypeEvidence { get; set; } = new();

        /// <summary>The prevalence priors this analysis used for the suspected antibodies (round 3 #22).</summary>
        public List<PrevalencePriorUse> PrevalencePriors { get; set; } = new();

        // ── Preponderance of evidence (round 3 #1, #6-#8, #19) ────────────────

        /// <summary>
        /// The grade-aware (ordinal) likelihood of every candidate antibody, ruled-out ones included
        /// (round 3 #19): the "preponderance of evidence" figure, with the panel's dosage rates, enzyme
        /// enhancement and each donor counted once. Keyed by antibody. Evidence for review, not a diagnosis.
        /// </summary>
        public Dictionary<string, CandidateLikelihood> EvidenceLikelihoods { get; set; } = new();

        /// <summary>
        /// Ruled-out antibodies whose evidence strongly favours them on the cells the best explaining set
        /// leaves unexplained (round 3 #1): "ruled out, but evidence suggests a false-negative rule-out".
        /// Each is also in <see cref="Suspected"/> (ranked below every antibody that is not ruled out) and
        /// stays in <see cref="RuledOut"/>; none meets the identification rule on this alone.
        /// </summary>
        public List<ReconsideredRuleout> ReconsideredRuleouts { get; set; } = new();

        /// <summary>The dosage evidence per antibody and run group (round 3 #6, #7).</summary>
        public List<DosageAssessment> DosageAssessments { get; set; } = new();

        /// <summary>Enzyme comparisons of enzyme-enhanced antigens (round 3 #8).</summary>
        public List<EnzymeEnhancementObservation> EnzymeEnhancements { get; set; } = new();

        /// <summary>The reconsideration of <paramref name="antibody"/>, or null when it was not reconsidered.</summary>
        public ReconsideredRuleout? ReconsideredRuleoutFor(string antibody)
        {
            foreach (var r in ReconsideredRuleouts ?? new List<ReconsideredRuleout>())
                if (string.Equals(r.Antibody, antibody, System.StringComparison.Ordinal)) return r;
            return null;
        }
    }

    /// <summary>
    /// An antibody whose antigen was never imported or typed on the current
    /// panels. Analytical gap evidence, not a rule-out or identification.
    /// </summary>
    public class UntypeableSpecificity
    {
        public string Antibody { get; set; } = string.Empty;
        public string Antigen { get; set; } = string.Empty;
        public bool IsClinicallySignificant { get; set; }
        /// <summary>
        /// The antigen is on the linked panel and NT on every cell.
        /// False means the antigen was not on the panel.
        /// </summary>
        public bool NotTestedOnEveryCell { get; set; }
        public string Explanation { get; set; } = string.Empty;
    }

    /// <summary>
    /// A specificity found in reactivity left over once other antibodies account for their
    /// antigen-positive cells, e.g. anti-K among the Fya-negative cells of an anti-Fya panel.
    /// </summary>
    public class ResidualFinding
    {
        public string Antibody { get; set; } = string.Empty;
        public string Antigen { get; set; } = string.Empty;
        /// <summary>The antibodies whose antigen-positive cells were set aside first.</summary>
        public List<string> ExplainedBy { get; set; } = new();
        /// <summary>Analytical evidence 0–1 on the remaining cells, not a diagnosis.</summary>
        public double Score { get; set; }
        /// <summary>Remaining cells that were reactive and carry the antigen.</summary>
        public List<string> SupportingCells { get; set; } = new();
        /// <summary>Remaining cells that were reactive without the antigen, or nonreactive with it.</summary>
        public List<string> ConflictingCells { get; set; } = new();
        public int RemainingCells { get; set; }
        /// <summary>
        /// Other specificities that fit the remaining cells exactly as well; the explanation names
        /// them and the cells that would separate them.
        /// </summary>
        public List<string> Alternatives { get; set; } = new();
        public bool IsAmbiguous => Alternatives.Count > 0;
        /// <summary>
        /// True when the finding was added to the suspected list (round 3 #12: the multiple-antibody solver
        /// applies the findings its best set uses, or every finding when it does not apply).
        /// </summary>
        public bool Applied { get; set; } = true;
        /// <summary>Why the solver did not apply the finding; empty when applied.</summary>
        public string SolverNote { get; set; } = string.Empty;
        public string Explanation { get; set; } = string.Empty;
    }

    public class ReactionPatternNote
    {
        public string Kind { get; set; } = "";
        public int MatchingCells { get; set; }
        public int EvaluatedCells { get; set; }
        public string Explanation { get; set; } = "";
        /// <summary>Analytical evidence 0–1, not a diagnosis.</summary>
        public double EvidenceScore { get; set; }
        public List<string> SupportingCells { get; set; } = new();
        public List<string> ConflictingCells { get; set; } = new();
    }

    public class AcsExceptionAntibody
    {
        public string Antibody { get; set; } = string.Empty;
        public double CombinedScore { get; set; }
        public int RuleoutCount { get; set; }
    }

    public class AcsEvaluation
    {
        public bool IsEligible { get; set; }
        public bool IsEligibleWithException { get; set; }
        public int RequiredRuleoutCount { get; set; }
        /// <summary>The antigens evaluated: the fixed core plus the lab's configured additions.</summary>
        public List<string> Antigens { get; set; } = new();
        public List<AcsShortfall> Shortfalls { get; set; } = new();
        public List<AcsExceptionAntibody> Exceptions { get; set; } = new();
        public string SuggestedCombinedResult { get; set; } = string.Empty;
        public string SuggestedComment { get; set; } = string.Empty;
    }

    public class AcsShortfall
    {
        public string Antibody { get; set; } = string.Empty;
        public int Count { get; set; }
        public int Required { get; set; }
    }

    /// <summary>
    /// An antibody rule-out that could not be counted because the relevant
    /// antigen was destroyed by the cell treatment on the reacting run.
    /// </summary>
    public class GatedRuleout
    {
        public string Antibody { get; set; } = string.Empty;
        public string Antigen { get; set; } = string.Empty;
        public string CellTreatmentLabel { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
    }

    /// <summary>
    /// A clinical interpretation derived from the difference in reactivity
    /// between a treated and the corresponding untreated run.
    /// </summary>
    public class TreatmentInference
    {
        public string RunLabel { get; set; } = string.Empty;
        public string Antibody { get; set; } = string.Empty;
        public string Observation { get; set; } = string.Empty;
        public TreatmentInferenceType InferenceType { get; set; }
    }

    public enum TreatmentInferenceType
    {
        ReactivityLostOnEnzyme,    // supports IgM or antigen destroyed by enzyme
        ReactivityGainedOnEnzyme,  // antigen enhanced by enzyme
        ReactivityLostOnDTT,       // supports Kell/Lutheran system
        ReactivitySurvivedAbsorption,  // antibody not removed by absorbing cells
        ReactivityRemovedByAbsorption, // antibody removed by absorbing cells
    }

    /// <summary>
    /// Summary of which antibodies survived or were absorbed out in a
    /// differential absorption aliquot.
    /// </summary>
    public class AbsorptionConclusion
    {
        public string AbsorptionLabel { get; set; } = string.Empty;
        public string Antibody { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public string Explanation { get; set; } = string.Empty;
        /// <summary>Analytical evidence 0–1, not a diagnosis.</summary>
        public double EvidenceScore { get; set; }
        public List<string> SupportingCells { get; set; } = new();
        public List<string> ConflictingCells { get; set; } = new();
        public List<string> AbsorbedOut { get; set; } = new();
        public List<string> Surviving { get; set; } = new();
    }

    public class SeparationEvaluation
    {
        public string Antibody { get; set; } = string.Empty;
        public string Antigen { get; set; } = string.Empty;
        public List<string> Partners { get; set; } = new();
        public List<string> RuleExemptPartners { get; set; } = new();
        public int IsolatedCount { get; set; }
        public int Required { get; set; }
        /// <summary>"patient history", "rule", or null when the cells were counted.</summary>
        public string? ExemptReason { get; set; }
        public List<string> Cells { get; set; } = new();
        public string Explanation { get; set; } = string.Empty;

        public bool MeetsCriterion => ExemptReason != null || IsolatedCount >= Required;

        public string Display => ExemptReason switch
        {
            "patient history" => "Exempt (history)",
            "rule" => "Exempt (rule)",
            _ => $"{IsolatedCount} / {Required}"
        };
    }

    public class SuspectedStatistics
    {
        public double FisherPValue { get; set; }
        public double PatternScore { get; set; }
        public double FisherComponent { get; set; }
        public double CombinedScore { get; set; }
        public int PositiveAgPositiveCount { get; set; }
        public int NegativeAgNegativeCount { get; set; }
        public int IdentificationRequired { get; set; }
        public bool MeetsIdentificationRule { get; set; }

        /// <summary>
        /// Antigen-positive cells that did not react although they should have: homozygous for a
        /// dosage antigen, or positive for an antigen without dosage. Any one stops the rule being met.
        /// Nonreactive heterozygous cells are not listed: weak antibodies show dosage.
        /// </summary>
        public List<string> ConflictingCells { get; set; } = new();

        /// <summary>The score before the multiple-antibody solver ranked this candidate below the explaining set; null when unchanged.</summary>
        public double? UnadjustedScore { get; set; }

        /// <summary>Why the ranking was changed (solver, compound Rh antigen), or how the candidate was added; empty otherwise.</summary>
        public string RankNote { get; set; } = string.Empty;

        /// <summary>Possible, probable (short of the rule) or meets the rule. Never confirmed: the technologist confirms.</summary>
        public IdentificationTier Tier { get; set; }

        /// <summary>Why the candidate is in its tier.</summary>
        public string TierReason { get; set; } = string.Empty;

        /// <summary>
        /// One-sided Fisher p on distinct donor cells (reactive or not, antigen present or not), used by
        /// the "Fisher p ≤ 0.05" identification rule (round 3 #18); null when not computed.
        /// </summary>
        public double? IdentificationPValue { get; set; }
        /// <summary>"cells" (N + N), "fisher" (p ≤ 0.05), or empty when the rule is not met.</summary>
        public string RuleMetBy { get; set; } = string.Empty;
        /// <summary>The identification rule method for this analysis: "3+3" (cell count), "Fisher" or "Either" (round 3 #18).</summary>
        public string RuleMode { get; set; } = string.Empty;
        /// <summary>The change the patient's own typing made to the combined score (round 3 #21); 0 when none.</summary>
        public double PhenotypeAdjustment { get; set; }
        /// <summary>The patient-typing sentence for this antibody's score; empty when the typing was not used.</summary>
        public string PhenotypeNote { get; set; } = string.Empty;

        /// <summary>
        /// The set members that mask this antibody (round 3 #10): every reactive antigen-positive cell also
        /// carries one of their antigens, and only reaction strength points to it. A masked antibody does not
        /// meet the identification rule until it is shown on cells without those antigens. Empty otherwise.
        /// </summary>
        public List<string> MaskedBy { get; set; } = new();
        /// <summary>
        /// The set members that explain every reactive cell carrying this antibody's antigen (round 3 #15,
        /// "anti-f explained by anti-c"), when the solver ranks it below the set. Empty otherwise.
        /// </summary>
        public List<string> ExplainedBy { get; set; } = new();
        /// <summary>
        /// The members of <see cref="ExplainedBy"/> whose antigen this one usually travels with (round 3 #15:
        /// C with D on R1, S with M, P1/Xga/Leb on most cells): a linked passenger, ranked below the rest.
        /// </summary>
        public List<string> LinkedTo { get; set; } = new();
        /// <summary>
        /// Combination-aware identification rule (round 3 #17): antigen-negative cells that react because of
        /// another antibody of the solved set; they count as unavailable rather than as failures. 0 when none.
        /// </summary>
        public int UnavailableNegativeCount { get; set; }
        /// <summary>
        /// The cells still needed for this antibody alone (round 3 #17), such as "2 more nonreactive E- cells,
        /// also c-"; empty when the rule is met.
        /// </summary>
        public string CellsStillNeeded { get; set; } = string.Empty;
        /// <summary>Antigens the cells still needed should also lack: those of the other antibodies of the solved set (#17).</summary>
        public List<string> AvoidAntigens { get; set; } = new();
        /// <summary>Reactive antigen-positive cells still needed for the lab's N + N rule (#17).</summary>
        public int NeedPositiveCells { get; set; }
        /// <summary>Nonreactive antigen-negative cells still needed for the lab's N + N rule (#17).</summary>
        public int NeedNegativeCells { get; set; }
        /// <summary>
        /// Round 3 (clinical safety): the antibodies that explain every reactive cell carrying this antibody's
        /// antigen, each shown on reactive cells of its own without this antigen, while the cells carrying this
        /// antigen and none of theirs did not react (<see cref="NotSeparatelyDemonstratedCells"/>). The cell
        /// counts would meet the rule, but no reaction is this antibody's own: it is "not separately
        /// demonstrated" and does not meet the identification rule. It is not ruled out. Empty otherwise.
        /// </summary>
        public List<string> NotSeparatelyDemonstratedBy { get; set; } = new();
        /// <summary>
        /// The nonreactive cells carrying this antigen and none of the explaining antibodies' antigens; 0 when not flagged,
        /// or when a passenger outside the solver's set is flagged with no such cell tested.
        /// </summary>
        public int NotSeparatelyDemonstratedCells { get; set; }

        /// <summary>The tier as shown: meeting the rule always shows as such, and a stored "meets" without the rule does not.</summary>
        [JsonIgnore]
        public IdentificationTier EffectiveTier =>
            MeetsIdentificationRule ? IdentificationTier.MeetsRule
            : Tier == IdentificationTier.MeetsRule ? IdentificationTier.Possible : Tier;

        public string TierDisplay => EffectiveTier switch
        {
            IdentificationTier.MeetsRule => "Meets rule, not confirmed",
            IdentificationTier.Probable => "Probable, needs selected cells",
            _ => "Possible, not excluded",
        };

        public string IdentificationRuleLabel =>
            $"{IdentificationRequired} + {IdentificationRequired}";

        public string IdentificationStatus =>
            MeetsIdentificationRule && RuleMetBy == "fisher" && IdentificationPValue is double p
                ? $"Meets Fisher p ≤ 0.05 (p = {p.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)})"
            : MeetsIdentificationRule ? $"Meets {IdentificationRuleLabel}"
            : NotSeparatelyDemonstratedBy is { Count: > 0 } ? "Not separately demonstrated"
            : EffectiveTier == IdentificationTier.Probable ? "Incomplete (probable)" : "Incomplete";

        /// <summary>Why the rule is not met although the cell counts are; empty otherwise.</summary>
        public string NotMetReason
        {
            get
            {
                if (MeetsIdentificationRule) return string.Empty;
                var parts = new List<string>();
                if (ConflictingCells.Count > 0)
                    parts.Add($"{ConflictingCells.Count} antigen-positive cell(s) did not react ({string.Join("; ", ConflictingCells)})");
                // Round 3 #10, #17: a possibly masked antibody, cells unavailable because of a co-antibody, and the cells still needed.
                if (MaskedBy.Count > 0)
                    parts.Add($"possibly masked by {string.Join(" + ", MaskedBy)}");
                if (NotSeparatelyDemonstratedBy is { Count: > 0 })
                    parts.Add($"not separately demonstrated: every reactive antigen-positive cell is explained by " +
                              $"{string.Join(" + ", NotSeparatelyDemonstratedBy)}, and " +
                              (NotSeparatelyDemonstratedCells > 0
                                  ? $"the {NotSeparatelyDemonstratedCells} antigen-positive cell(s) without their antigens did not react (not ruled out)"
                                  : "no antigen-positive cell without their antigens has been tested (not ruled out)"));
                if (UnavailableNegativeCount > 0)
                    parts.Add($"{UnavailableNegativeCount} antigen-negative cell(s) reacted because of another antibody (not counted)");
                if (CellsStillNeeded.Length > 0)
                    parts.Add(CellsStillNeeded.TrimEnd('.'));
                return string.Join("; ", parts);
            }
        }

        public string IdentificationDetail =>
            $"{TierDisplay}: {IdentificationStatus} ({PositiveAgPositiveCount}/{IdentificationRequired} Ag+ reactive, " +
            $"{NegativeAgNegativeCount}/{IdentificationRequired} Ag- nonreactive" +
            (NotMetReason.Length > 0 ? $"; {NotMetReason}" : string.Empty) + ")";
    }

    public class PatternMatch
    {
        public string Antibody { get; set; } = string.Empty;
        public int Matches { get; set; }
        public int Mismatches { get; set; }
        public double Confidence { get; set; }
    }

    /// <summary>
    /// Per-antibody rule-out evidence: observed qualifying cells versus the
    /// configured requirement. <see cref="MeetsCriteria"/> is analytical
    /// evidence, not a confirmed identification.
    /// </summary>
    public class RuleoutEvaluation
    {
        public string Antibody { get; set; } = string.Empty;
        public string Antigen { get; set; } = string.Empty;
        public int ObservedCount { get; set; }
        public int RequiredCount { get; set; }
        public int HomozygousCount { get; set; }
        public int HeterozygousCount { get; set; }
        public bool HeterozygousAllowed { get; set; }
        public bool MeetsCriteria { get; set; }
        public string PolicySource { get; set; } = "lab default";
        public string Explanation { get; set; } = string.Empty;
        public List<RuleoutDetail> Cells { get; set; } = new();
        /// <summary>
        /// Nonreactive antigen-positive cells not counted because heterozygous cells are not allowed for this
        /// antibody: heterozygous (antithetical antigen typed +) or zygosity unknown (antithetical not typed).
        /// </summary>
        public List<RuleoutDetail> DosageExcludedCells { get; set; } = new();
        public List<ReactiveConflictCell> ConflictingReactiveCells { get; set; } = new();

        /// <summary>
        /// How firmly the antibody is excluded (round 3 #3); null on results saved before it existed
        /// (read those through <see cref="RuleoutStrengthText.Of"/>).
        /// </summary>
        public RuleoutStrength? Strength { get; set; }
        /// <summary>Why the antibody has its strength, in one sentence.</summary>
        public string StrengthReason { get; set; } = string.Empty;
        /// <summary>Distinct donor cells counted that are good quality and of full expression.</summary>
        public int StrongCellCount { get; set; }
        /// <summary>Nonreactive antigen-positive cells not counted because their result is invalid (failed check cell).</summary>
        public List<RuleoutDetail> InvalidCells { get; set; } = new();
    }

    /// <summary>
    /// An antigen-positive cell that reacted, so it cannot rule the antibody out.
    /// The run is part of the citation.
    /// </summary>
    public class ReactiveConflictCell
    {
        public string PanelName { get; set; } = string.Empty;
        public string CellNumber { get; set; } = string.Empty;
        public string RunLabel { get; set; } = string.Empty;
        public string StrongestPhase { get; set; } = string.Empty;
        public string StrongestValue { get; set; } = string.Empty;
        public string CC { get; set; } = string.Empty;
    }

    public class RuleoutDetail
    {
        public int RunId { get; set; }
        public string RunLabel { get; set; } = string.Empty;
        public int PanelId { get; set; }
        public string PanelName { get; set; } = string.Empty;
        public string CellNumber { get; set; } = string.Empty;
        public string Antigen { get; set; } = string.Empty;
        public string AntigenValue { get; set; } = string.Empty;
        public string? Antithetical { get; set; }
        public string? AntitheticalValue { get; set; }
        public bool IsHomozygous { get; set; }
        public string IS { get; set; } = "NT";
        public string C37 { get; set; } = "NT";
        public string AHG { get; set; } = "NT";
        public string CC { get; set; } = "NT";

        /// <summary>The rule-out quality of this cell (round 3 #2); Good on results saved before it existed.</summary>
        public RuleoutQuality Quality { get; set; }
        /// <summary>Why the quality is reduced or invalid; empty when good.</summary>
        public List<string> QualityReasons { get; set; } = new();
        /// <summary>
        /// The donor this cell comes from (round 3 #4): the donor id, or lot and cell number, or panel and
        /// cell number. The same donor tested in several runs or panels counts once.
        /// </summary>
        public string DonorKey { get; set; } = string.Empty;
        /// <summary>True when the cell has full expression: homozygous for a dosage antigen, or an antigen without dosage, and not of variable expression.</summary>
        public bool FullExpression { get; set; }
    }

    public class SuspectedEvidence
    {
        public double Probability { get; set; }
        public List<EvidenceCell> SupportingCells { get; set; } = new();
        public List<EvidenceCell> ConflictingCells { get; set; } = new();
        public double PatternQuality { get; set; }
        public int TotalSupporting { get; set; }
        public int TotalConflicting { get; set; }
    }

    public class EvidenceCell
    {
        public int RunId { get; set; }
        public string RunLabel { get; set; } = string.Empty;
        public int PanelId { get; set; }
        public string PanelName { get; set; } = string.Empty;
        public string CellNumber { get; set; } = string.Empty;
        public string IS { get; set; } = "NT";
        public string C37 { get; set; } = "NT";
        public string AHG { get; set; } = "NT";
        public string CC { get; set; } = "NT";
        public string StrongestPhase { get; set; } = string.Empty;
        public string StrongestValue { get; set; } = "0";
    }

    public class AntibodyCombination
    {
        public List<string> Antibodies { get; set; } = new();
        public List<double> Probabilities { get; set; } = new();
        public int BothSupport { get; set; }
        public int Ab1Only { get; set; }
        public int Ab2Only { get; set; }
        public int Neither { get; set; }
        public double CombinationScore { get; set; }
        /// <summary>One of the common combinations of round 3 #16 (anti-D + anti-C, c + E, Fya + Fyb, ...).</summary>
        public bool CommonPattern { get; set; }
        /// <summary>For a common combination: every reactive cell carries one of the antigens and every nonreactive cell lacks both.</summary>
        public bool PatternFits { get; set; }
        /// <summary>For a common combination: how well the pattern fits and how to tell the pair apart; empty otherwise.</summary>
        public string SeparationNote { get; set; } = string.Empty;
    }

    /// <summary>
    /// An unused inventory cell that may help discriminate remaining
    /// candidate antibodies. The score is analytical evidence, not a diagnosis.
    /// </summary>
    public enum PatientTypingKind
    {
        Supporting,
        Against,
        Uninterpretable,
        Historical,
        Predicted,
        Variant
    }

    public class CandidateExplanation
    {
        public string Antibody { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string Narrative { get; set; } = string.Empty;
        public string RuleoutCriteria { get; set; } = string.Empty;
        public List<string> RuleoutCells { get; set; } = new();
        public List<string> SupportingCells { get; set; } = new();
        public List<string> ConflictingCells { get; set; } = new();
        public string DosageNote { get; set; } = string.Empty;
        public string PhaseNote { get; set; } = string.Empty;
        public string PhenotypeNote { get; set; } = string.Empty;
        public string AbsorptionNote { get; set; } = string.Empty;
        public string AdditionalTesting { get; set; } = string.Empty;
        public string IdentificationNote { get; set; } = string.Empty;
        /// <summary>The identification-rule status in words (met as 3 + 3, by the lab rule, or what is missing).</summary>
        public string RuleStatusNote { get; set; } = string.Empty;
        /// <summary>Supporting likelihood-ratio sentence for a suspected antibody; empty otherwise.</summary>
        public string LikelihoodNote { get; set; } = string.Empty;
        /// <summary>Why the second pass over unexplained cells added this antibody; empty otherwise.</summary>
        public string ResidualNote { get; set; } = string.Empty;
        /// <summary>
        /// Plain-language reasoning in one line (round 3 #29), such as "anti-Jka: ruled out on 1 heterozygous cell
        /// (probably excluded); dosage pattern present; evidence favours anti-Jka 14:1; next: retest with a
        /// homozygous Jka+ Jkb- cell." Empty on analyses saved before it existed.
        /// </summary>
        public string Reasoning { get; set; } = string.Empty;
    }

    public class PatientTypingConsideration
    {
        public string Antibody { get; set; } = string.Empty;
        public string Antigen { get; set; } = string.Empty;
        public PatientTypingKind Kind { get; set; }
        public string PatientValue { get; set; } = string.Empty;
        public string Explanation { get; set; } = string.Empty;
    }

    public class SelectedCellRecommendation
    {
        public int PanelId { get; set; }
        public string PanelName { get; set; } = string.Empty;
        public string? LotNumber { get; set; }
        public string CellNumber { get; set; } = string.Empty;
        public int Score { get; set; }
        public string Explanation { get; set; } = string.Empty;
        public string AntigenProfile { get; set; } = string.Empty;
        public List<string> Distinguishes { get; set; } = new();
        /// <summary>True when the cell could add an isolated reactive cell for a separation shortfall.</summary>
        public bool FillsSeparation { get; set; }
        /// <summary>True when the cell is homozygous for an antigen whose rule-out is held up by dosage.</summary>
        public bool CompletesRuleout { get; set; }
        /// <summary>
        /// Round 3 #28: true when the cell is a full-expression cell for a doubtful rule-out (reconsidered, or
        /// probably excluded on heterozygous or reduced-quality cells): nonreactive it confirms, reactive it overturns.
        /// </summary>
        public bool TestsDoubtfulRuleout { get; set; }
        /// <summary>Round 3 #28: true when the cell carries a masked (or not separately demonstrated) antibody's antigen and none of the antigens hiding it.</summary>
        public bool SeparatesHiddenAntibody { get; set; }
        public bool IsExpired { get; set; }
        public bool IsExpiringSoon { get; set; }
        public string? ExpirationDate { get; set; }
    }

    public class DosageEffect
    {
        public string Antibody { get; set; } = string.Empty;
        public string Antigen { get; set; } = string.Empty;
        public double AvgHomozygous { get; set; }
        public double AvgHeterozygous { get; set; }
        public int HomozygousCount { get; set; }
        public int HeterozygousCount { get; set; }
        public string Severity { get; set; } = "medium";
        /// <summary>"untreated" or "enzyme" (round 3 #7); empty on older results.</summary>
        public string Group { get; set; } = string.Empty;
        /// <summary>The phase of the strongest grade trend (round 3 #7); empty on older results.</summary>
        public string Phase { get; set; } = string.Empty;
        /// <summary>One-sided Mann–Whitney p of the grade trend (round 3 #7); null on older results.</summary>
        public double? TrendPValue { get; set; }
        /// <summary>The dosage signature (round 3 #6): reactive cells all homozygous, nonreactive cells all heterozygous.</summary>
        public bool Signature { get; set; }
        /// <summary>The heterozygous false-negative rate estimated for the antibody from this panel (round 3 #7); null when none.</summary>
        public double? HeterozygousFalseNegativeRate { get; set; }
        /// <summary>One sentence for the result and the report (round 3 #6, #7); empty on older results.</summary>
        public string Explanation { get; set; } = string.Empty;
    }
}
