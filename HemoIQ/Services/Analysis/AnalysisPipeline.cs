using System.Diagnostics;
using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// The antibody identification pipeline: the stages in the order they run, and the runner
/// that times each one and records the stage trace. The order is documented in
/// docs/fda-510k/architecture.md, and AnalysisPipelineTests checks that the two agree.
/// </summary>
public static class AnalysisPipeline
{
    /// <summary>Every stage, in run order. Stages are stateless; all state is on the context.</summary>
    public static IReadOnlyList<IAnalysisStage> Stages { get; } = new IAnalysisStage[]
    {
        new InputAssemblyStage(),
        new AdsorptionPairingStage(),
        new InterferenceStage(),
        new RuleoutStage(),
        new DosageEvidenceStage(),
        new CandidateScoringStage(),
        new ResidualAntibodyStage(),
        new MultipleAntibodySolverStage(),
        new IdentificationRuleStage(),
        new RuleoutReconsiderationStage(),
        new PatternMatchingStage(),
        new SuspectedEvidenceStage(),
        new AntibodyCombinationStage(),
        new PhaseProbabilityStage(),
        new DosageEffectStage(),
        new TreatmentInferenceStage(),
        new LockCheckStage(),
        new CoverageStage(),
        new AcsEvaluationStage(),
        new ResultAssemblyStage(),
        new PatientHistoryStage(),
        new SpecialReactionNotesStage(),
        new ReactionPatternStage(),
        new SeparationStage(),
        new SelectedCellStage(),
        new WorkupPlanStage(),
        new TreatmentComparisonStage(),
        new LikelihoodScoringStage(),
        new ExplanationStage(),
        new ClinicalWorkupStage(),
        new PersistStage(),
    };

    /// <summary>
    /// Runs the stages in order until one halts the run, recording a trace entry for each, and
    /// returns the result with its <see cref="AnalysisResult.StageTrace"/>.
    /// </summary>
    public static AnalysisResult Run(AnalysisContext context) => Run(context, Stages);

    /// <summary>Runs the given stages in order (tests run a subset on a hand-built context).</summary>
    public static AnalysisResult Run(AnalysisContext context, IEnumerable<IAnalysisStage> stages)
    {
        foreach (var stage in stages)
        {
            if (context.Halted) break;
            RunStage(context, stage);
        }
        var result = context.Result ?? new AnalysisResult { SpecimenId = context.SpecimenId };
        result.StageTrace = context.Trace;
        result.SettingsUsed = context.Settings;
        IdentificationRuleOverrides.Record(result, context.Settings, context.RuleOverride, context.LabIdentificationRule);
        return result;
    }

    /// <summary>Runs one stage and appends its trace entry.</summary>
    public static AnalysisStageTrace RunStage(AnalysisContext context, IAnalysisStage stage)
    {
        var before = SuspectedCount(context);
        var watch = Stopwatch.StartNew();
        var summary = stage.Execute(context);
        watch.Stop();
        var entry = new AnalysisStageTrace
        {
            Order = context.Trace.Count + 1,
            Stage = stage.Name,
            ElapsedMilliseconds = watch.Elapsed.TotalMilliseconds,
            SuspectedBefore = before,
            SuspectedAfter = SuspectedCount(context),
            RuledOutAfter = context.Result?.RuledOut.Count ?? context.RuledOut.Count,
            Summary = summary,
        };
        context.Trace.Add(entry);
        return entry;
    }

    private static int SuspectedCount(AnalysisContext context) =>
        context.Result?.Suspected.Count ?? context.Suspected.Count;
}
