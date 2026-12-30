using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 11. For each antibody that is not ruled out, counts reactive cells that carry the
/// antigen (matches) and reactive cells that lack it (mismatches), with the same run gating as
/// the ordinary scores. Sorted by confidence (matches / reactive cells), highest first.
/// </summary>
public sealed class PatternMatchingStage : IAnalysisStage
{
    public string Name => "PatternMatching";

    public string Execute(AnalysisContext context)
    {
        context.PatternMatches = PatternMatching(context);
        var best = context.PatternMatches.FirstOrDefault();
        return best == null
            ? "no pattern match"
            : $"{context.PatternMatches.Count} patterns; best {best.Antibody} ({best.Matches} matches, {best.Mismatches} mismatches)";
    }

    private static List<PatternMatch> PatternMatching(AnalysisContext context)
    {
        var patterns = new List<PatternMatch>();

        foreach (var ag in context.Antigens)
        {
            var antibody = $"anti-{ag}";
            // A reconsidered rule-out (round 3 #1) is matched like a suspect.
            if (context.SkipsAsRuledOut(antibody)) continue;

            int matches = 0, mismatches = 0;
            foreach (var (runId, runReactions) in context.ByRun)
            {
                if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
                if (!ctx.TypesAntigen(ag)) continue;
                if (AntigenTreatmentEffects.GetCellEffect(ctx.Run.CellTreatment, ag)
                        == AntigenEffect.Destroyed)
                    continue;
                if (context.ExcludedFromOrdinaryScores(ctx, antibody))
                    continue;

                var cellDict = context.CellsByNumber(ctx.Run.PanelId);
                foreach (var rxn in runReactions)
                {
                    if (rxn.CellNumber == "AC") continue;
                    if (!cellDict.TryGetValue(rxn.CellNumber, out var cell)) continue;
                    if (!cell.HasTypedAntigen(ag)) continue;
                    if (!ctx.IsPositive(rxn)) continue;
                    if (ctx.IsAntigenPresent(cell, ag)) matches++; else mismatches++;
                }
            }
            if (matches <= 0) continue;
            double confidence = (matches + mismatches) > 0
                ? Math.Round((double)matches / (matches + mismatches), 3) : 0;
            patterns.Add(new PatternMatch
            {
                Antibody = antibody,
                Matches = matches,
                Mismatches = mismatches,
                Confidence = confidence
            });
        }
        patterns.Sort((a, b) => b.Confidence.CompareTo(a.Confidence));
        return patterns;
    }
}
