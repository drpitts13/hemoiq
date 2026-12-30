using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 4. Scores every analyzed antigen on all included cells: a one-sided Fisher exact test
/// on the 2×2 table (reactive or not, antigen present or not, treated runs weighted) and a
/// pattern score (share of reactive cells that carry the antigen), averaged into the combined
/// score. Runs that do not type the antigen, destroy it, or are excluded for the antibody are
/// skipped. Antibodies above the probability threshold become suspected; a ruled-out antibody is
/// kept only with a near-perfect pattern. Records the 3 + 3 cell counts for each suspected antibody.
/// </summary>
public sealed class CandidateScoringStage : IAnalysisStage
{
    public string Name => "CandidateScoring";

    public string Execute(AnalysisContext context)
    {
        var (suspected, stats, allScores) = CalculateProbabilities(context);
        context.Suspected = suspected;
        context.SuspectedStatistics = stats;
        context.AllScores = allScores;
        return $"{allScores.Count} scored, {suspected.Count} suspected" +
               (suspected.Count > 0
                   ? ": " + string.Join(", ", suspected.OrderByDescending(kv => kv.Value).Take(3).Select(kv => $"{kv.Key} {kv.Value:0.000}"))
                   : string.Empty);
    }

    private static (Dictionary<string, double>, Dictionary<string, SuspectedStatistics>, Dictionary<string, double>)
        CalculateProbabilities(AnalysisContext context)
    {
        var suspected = new Dictionary<string, double>();
        var stats = new Dictionary<string, SuspectedStatistics>();
        var allScores = new Dictionary<string, double>();

        foreach (var ag in context.Antigens)
        {
            var antibody = $"anti-{ag}";
            double posWithAg = 0, posWithoutAg = 0, negWithAg = 0, negWithoutAg = 0;
            var posAgPosCells = new HashSet<(int PanelId, string CellNumber)>();
            var negAgNegCells = new HashSet<(int PanelId, string CellNumber)>();

            foreach (var (runId, runReactions) in context.ScoringByRun)
            {
                if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
                if (!ctx.TypesAntigen(ag)) continue;
                // Skip this run for this antigen if the treatment destroys it
                if (AntigenTreatmentEffects.GetCellEffect(ctx.Run.CellTreatment, ag)
                        == AntigenEffect.Destroyed)
                    continue;
                if (context.ExcludedFromOrdinaryScores(ctx, antibody))
                    continue;

                var weight = ctx.EvidenceWeight;
                var cellDict = context.CellsByNumber(ctx.Run.PanelId);

                foreach (var rxn in runReactions)
                {
                    if (rxn.CellNumber == "AC") continue;
                    if (!cellDict.TryGetValue(rxn.CellNumber, out var cell)) continue;
                    if (!cell.HasTypedAntigen(ag)) continue;
                    bool agPresent = ctx.IsAntigenPresent(cell, ag);
                    bool isPos = ctx.IsPositive(rxn);
                    if (isPos && agPresent)
                    {
                        posWithAg += weight;
                        posAgPosCells.Add((ctx.Run.PanelId, rxn.CellNumber));
                    }
                    else if (isPos && !agPresent) posWithoutAg += weight;
                    else if (!isPos && agPresent) negWithAg += weight;
                    else negWithoutAg += weight;

                    if (!isPos && !agPresent && ctx.IsNegative(rxn))
                        negAgNegCells.Add((ctx.Run.PanelId, rxn.CellNumber));
                }
            }

            double total = posWithAg + posWithoutAg + negWithAg + negWithoutAg;
            if (total == 0 || posWithAg == 0) continue;

            try
            {
                var pvalue = AnalysisRules.FisherExactOneSided(
                    (int)Math.Round(posWithAg), (int)Math.Round(posWithoutAg),
                    (int)Math.Round(negWithAg), (int)Math.Round(negWithoutAg));
                double fisherComp = pvalue < 0.5 ? 1 - pvalue : 0.0;
                double patternScore = (posWithAg + posWithoutAg) > 0
                    ? posWithAg / (posWithAg + posWithoutAg) : 0;
                double combined = posWithAg > 0
                    ? (fisherComp + patternScore) / 2 : fisherComp;
                allScores[antibody] = Math.Round(combined, 3);

                if (combined <= context.Settings.ProbabilityThreshold) continue;

                bool include;
                if (context.RuledOut.TryGetValue(antibody, out var ruleoutCnt))
                    include = combined > 0.95 && posWithoutAg == 0 && ruleoutCnt <= 2 && posWithAg >= 3;
                else
                    include = true;

                if (!include) continue;
                double rounded = Math.Round(combined, 3);
                int required = AnalysisRules.IdentificationCellCount(context.Settings);
                int posCount = posAgPosCells.Count;
                int negCount = negAgNegCells.Count;
                suspected[antibody] = rounded;
                stats[antibody] = new SuspectedStatistics
                {
                    FisherPValue = Math.Round(pvalue, 4),
                    PatternScore = Math.Round(patternScore, 4),
                    FisherComponent = Math.Round(fisherComp, 4),
                    CombinedScore = rounded,
                    PositiveAgPositiveCount = posCount,
                    NegativeAgNegativeCount = negCount,
                    IdentificationRequired = required,
                    MeetsIdentificationRule = posCount >= required && negCount >= required
                };
            }
            catch { /* skip */ }
        }
        return (suspected, stats, allScores);
    }
}
