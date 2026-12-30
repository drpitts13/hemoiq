using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 23. Special reaction patterns: panreactivity, warm and cold autoantibody, HTLA,
/// daratumumab-like interference and similar pictures from the reactions and the DAT (adsorbed
/// aliquots are left out so an all-negative adsorbed run cannot cancel a panreactive one), plus
/// HTLA titration and neutralization notes. The pictures the interference stage found before
/// scoring (rouleaux, anti-CD38, and cold or HTLA pictures the classifier does not report) are
/// added with the adjustments they caused, and a single reactive cell that no suspected antibody
/// explains is flagged as a possible random false positive (round 3 #23–#25).
/// </summary>
public sealed class ReactionPatternStage : IAnalysisStage
{
    /// <summary>Fewest reactive cells the suspected antibodies must explain before one unexplained cell is flagged.</summary>
    public const int MinExplainedForFalsePositive = 3;

    public string Name => "ReactionPatterns";

    public string Execute(AnalysisContext context)
    {
        var db = context.Database;
        var result = context.RequireResult();
        result.ReactionPatterns = ClassifyReactionPatterns(context);
        AddInterference(context, result);
        if (PossibleFalsePositive(context, result.Suspected.Keys) is { } single)
            result.ReactionPatterns.Add(single);
        var specimen = db.GetSpecimen(context.SpecimenId);
        var extras = context.Reactions.SelectMany(r => r.ExtraPhases);
        HtlaTitrationNotes.Apply(result, TiterParser.Highest(specimen?.Notes, extras));
        specimen = db.GetSpecimen(context.SpecimenId);
        NeutralizationNotes.Apply(result, specimen?.Notes, context.Reactions, context.Runs);
        return result.ReactionPatterns.Count == 0
            ? "no special pattern"
            : "patterns: " + string.Join(", ", result.ReactionPatterns.Select(p => p.Kind).Distinct(StringComparer.Ordinal));
    }

    /// <summary>
    /// Copies the interference adjustments to the result and adds each interference pattern note whose kind the
    /// classifier did not already report, so the stage-20 report is unchanged where it already saw the picture.
    /// </summary>
    public static void AddInterference(AnalysisContext context, AnalysisResult result)
    {
        result.InterferenceAdjustments = context.Interference.Adjustments.ToList();
        result.AdsorptionAssessments = context.AdsorptionAssessments.ToList();
        // With anti-CD38 therapy recorded and the anti-CD38 picture found, the drug explains weak IAT panreactivity:
        // the anti-CD38 note takes precedence over the classifier's HTLA note, which is dropped and mentioned instead.
        if (context.Interference.AntiCd38TherapyRunIds.Count > 0
            && context.Interference.PatternNotes.FirstOrDefault(n => n.Kind == InterferenceKind.AntiCd38) is { } cd38
            && result.ReactionPatterns.RemoveAll(p => string.Equals(p.Kind, ReactionPatternClassifier.Htla, StringComparison.Ordinal)) > 0)
            cd38.Explanation = cd38.Explanation.Replace(" Not a diagnosis.", string.Empty, StringComparison.Ordinal) +
                               " The weak IAT reactivity also resembles an HTLA antibody; with anti-CD38 therapy recorded, anti-CD38 interference " +
                               "is the more likely cause and is reported instead. Not a diagnosis.";
        foreach (var note in context.Interference.PatternNotes)
        {
            if (result.ReactionPatterns.Any(p => string.Equals(p.Kind, note.Kind, StringComparison.Ordinal))) continue;
            result.ReactionPatterns.Add(note);
        }
    }

    /// <summary>
    /// Exactly one reactive cell (scoring view, autocontrol excluded) carrying none of the suspected antigens,
    /// while those antibodies explain at least <see cref="MinExplainedForFalsePositive"/> other reactive cells:
    /// a possible random false-positive reaction (round 3 #24). Reported only; nothing is added or removed.
    /// </summary>
    public static ReactionPatternNote? PossibleFalsePositive(AnalysisContext context, IEnumerable<string> suspected)
    {
        var antigens = suspected.Select(a => a.StartsWith("anti-", StringComparison.Ordinal) ? a[5..] : a)
            .Where(AntigenConstants.IsKnown).Distinct(StringComparer.Ordinal).ToList();
        if (antigens.Count == 0) return null;
        var unexplained = new List<(string Where, string Grade, string Cell)>();
        int explained = 0, evaluated = 0;
        foreach (var (runId, reactions) in context.ScoringByRun)
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
            if (AnalysisRules.IsAdsorptionRun(ctx)) continue;
            var cells = context.CellsByNumber(ctx.Run.PanelId);
            foreach (var rxn in reactions)
            {
                if (string.Equals(rxn.CellNumber, "AC", StringComparison.OrdinalIgnoreCase)) continue;
                if (!cells.TryGetValue(rxn.CellNumber, out var cell)) continue;
                var positive = ctx.IsPositive(rxn);
                if (positive || ctx.IsNegative(rxn)) evaluated++;
                if (!positive) continue;
                // A cell whose typing for a suspected antigen is unknown could carry it: not unexplained.
                if (antigens.Any(ag => !ctx.TypesAntigen(ag) || !cell.HasTypedAntigen(ag) || ctx.IsAntigenPresent(cell, ag)))
                {
                    explained++;
                    continue;
                }
                var (phase, value) = ctx.GetStrongestPhase(rxn);
                unexplained.Add(($"{context.PanelName(ctx.Run.PanelId)}, {ctx.Run.DisplayLabel}", $"{value} at {phase}", rxn.CellNumber));
            }
        }
        if (unexplained.Count != 1 || explained < MinExplainedForFalsePositive) return null;
        var (where, grade, cellNumber) = unexplained[0];
        var names = string.Join(", ", antigens.Select(a => "anti-" + a));
        return new ReactionPatternNote
        {
            Kind = InterferenceKind.PossibleFalsePositive,
            MatchingCells = 1,
            EvaluatedCells = evaluated,
            SupportingCells = new List<string> { cellNumber },
            EvidenceScore = 0.5,
            Explanation =
                $"{where} cell {cellNumber} reacts ({grade}) but carries none of the suspected antigens ({names}), which explain the other " +
                $"{explained} reactive cell(s). A single unexplained reaction may be a random false positive (cell or tube problem), an antibody " +
                "to a low-frequency antigen on that cell, or a mistype: repeat the cell before naming another specificity for it. Not a diagnosis.",
        };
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
