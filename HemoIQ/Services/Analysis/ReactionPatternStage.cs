using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 19. Special reaction patterns: panreactivity, warm and cold autoantibody, HTLA,
/// daratumumab-like interference and similar pictures from the reactions and the DAT (adsorbed
/// aliquots are left out so an all-negative adsorbed run cannot cancel a panreactive one), plus
/// HTLA titration and neutralization notes.
/// </summary>
public sealed class ReactionPatternStage : IAnalysisStage
{
    public string Name => "ReactionPatterns";

    public string Execute(AnalysisContext context)
    {
        var db = context.Database;
        var result = context.RequireResult();
        result.ReactionPatterns = ClassifyReactionPatterns(context);
        var specimen = db.GetSpecimen(context.SpecimenId);
        var extras = context.Reactions.SelectMany(r => r.ExtraPhases);
        HtlaTitrationNotes.Apply(result, TiterParser.Highest(specimen?.Notes, extras));
        specimen = db.GetSpecimen(context.SpecimenId);
        NeutralizationNotes.Apply(result, specimen?.Notes, context.Reactions, context.Runs);
        return result.ReactionPatterns.Count == 0
            ? "no special pattern"
            : "patterns: " + string.Join(", ", result.ReactionPatterns.Select(p => p.Kind).Distinct(StringComparer.Ordinal));
    }

    private static List<ReactionPatternNote> ClassifyReactionPatterns(AnalysisContext context)
    {
        // An all-negative adsorbed aliquot must not cancel a panreactive
        // untreated run. Adsorption evidence stays in the absorption notes.
        var observations = new List<PatternCellObservation>();
        foreach (var (runId, rxns) in context.ByRun)
        {
            context.Contexts.TryGetValue(runId, out var ctx);
            if (ctx != null && AnalysisRules.IsAdsorptionRun(ctx))
                continue;
            foreach (var rxn in rxns)
                observations.Add(ReactionPatternClassifier.Observe(rxn, ctx));
        }
        var dat = context.Database.GetSpecimen(context.SpecimenId)?.Dat ?? new DatProfile();
        return ReactionPatternClassifier.Classify(observations, dat);
    }
}
