using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 20. Creates the <see cref="AnalysisResult"/> from the rule-out, scoring and evidence
/// outputs, with the rule engine version, the rule configuration note and the operator. Later
/// stages add review notes, patterns, separation, recommendations and suggestions to it.
/// </summary>
public sealed class ResultAssemblyStage : IAnalysisStage
{
    public string Name => "ResultAssembly";

    public string Execute(AnalysisContext context)
    {
        var settings = context.Settings;
        context.Result = new AnalysisResult
        {
            SpecimenId = context.SpecimenId,
            RuledOut = context.RuledOut,
            RuleoutEvaluations = context.RuleoutEvaluations,
            UntypedClinicallySignificant = context.UntypedClinicallySignificant,
            UntypeableSpecificities = context.UntypeableSpecificities,
            Suspected = context.Suspected,
            SuspectedStatistics = context.SuspectedStatistics,
            PatternMatches = context.PatternMatches,
            DetailedRuleouts = context.DetailedRuleouts,
            SuspectedEvidence = context.SuspectedEvidence,
            Combinations = context.Combinations,
            PhraseProbabilities = context.PhaseProbabilities,
            DosageEffects = context.DosageEffects,
            GatedRuleouts = context.GatedRuleouts,
            TreatmentInferences = context.TreatmentInferences,
            ResidualFindings = context.ResidualFindings,
            AntibodySolution = context.AntibodySolution,
            Acs = context.Acs,
            RuleEngineVersion = AnalysisRuleTrace.EngineVersion,
            RuleConfigurationNote = AnalysisRuleTrace.Explain(context.Rules, settings),
            AnalyzedBy = AnalysisRuleTrace.ResolveOperator(settings),
            OperatorNote = AnalysisRuleTrace.FormatOperatorNote(settings),
            RuleoutStrengths = context.RuleoutStrengths,
            WeakReactivity = context.WeakReactivity,
            PhenotypeEvidence = context.PhenotypeEvidence,
            ReconsideredRuleouts = context.ReconsideredRuleouts.Values.OrderBy(r => r.Antibody, StringComparer.Ordinal).ToList(),
            DosageAssessments = context.DosageAssessments.ToList(),
            EnzymeEnhancements = context.Antigens.Where(EnzymeEnhancementEvidence.IsEnhanced)
                .SelectMany(context.EnzymeEnhancementsFor).ToList(),
        };
        return $"result for {context.SpecimenId}: {context.Suspected.Count} suspected, {context.RuledOut.Count} ruled out";
    }
}
