using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 10. For pairs among the top five suspected antibodies, counts reactive cells explained
/// by both antigens, by one, or by neither. A pair with shared support whose explained share
/// exceeds 0.5 is reported as a possible combination, highest score first.
/// </summary>
public sealed class AntibodyCombinationStage : IAnalysisStage
{
    public string Name => "AntibodyCombinations";

    public string Execute(AnalysisContext context)
    {
        context.Combinations = DetectAntibodyCombinations(context);
        return context.Combinations.Count == 0
            ? "no combination"
            : $"{context.Combinations.Count} combination(s); best {string.Join(" + ", context.Combinations[0].Antibodies)}";
    }

    private static List<AntibodyCombination> DetectAntibodyCombinations(AnalysisContext context)
    {
        var combos = new List<AntibodyCombination>();
        var suspected = context.Suspected;
        if (suspected.Count < 2) return combos;

        var top = suspected.OrderByDescending(x => x.Value).Take(5).ToList();

        for (int i = 0; i < top.Count; i++)
        {
            for (int j = i + 1; j < top.Count; j++)
            {
                var (ab1, p1) = top[i];
                var (ab2, p2) = top[j];
                var ag1 = ab1.Replace("anti-", "");
                var ag2 = ab2.Replace("anti-", "");
                if (!AntigenConstants.IsKnown(ag1) ||
                    !AntigenConstants.IsKnown(ag2)) continue;

                int both = 0, ab1only = 0, ab2only = 0, neither = 0;
                foreach (var (runId, runReactions) in context.ByRun)
                {
                    if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
                    if (!ctx.TypesAntigen(ag1) || !ctx.TypesAntigen(ag2)) continue;
                    if (context.ExcludedFromOrdinaryScores(ctx, ab1)
                        || context.ExcludedFromOrdinaryScores(ctx, ab2))
                        continue;
                    var cellDict = context.CellsByNumber(ctx.Run.PanelId);
                    foreach (var rxn in runReactions)
                    {
                        if (rxn.CellNumber == "AC") continue;
                        if (!cellDict.TryGetValue(rxn.CellNumber, out var cell)) continue;
                        if (!ctx.IsPositive(rxn)) continue;
                        bool h1 = ctx.IsAntigenPresent(cell, ag1);
                        bool h2 = ctx.IsAntigenPresent(cell, ag2);
                        if (h1 && h2) both++;
                        else if (h1) ab1only++;
                        else if (h2) ab2only++;
                        else neither++;
                    }
                }
                int totalPos = both + ab1only + ab2only + neither;
                if (totalPos <= 0 || both == 0) continue;
                double score = Math.Round((double)(both + ab1only + ab2only) / totalPos, 3);
                if (score > 0.5)
                    combos.Add(new AntibodyCombination
                    {
                        Antibodies = new() { ab1, ab2 },
                        Probabilities = new() { p1, p2 },
                        BothSupport = both,
                        Ab1Only = ab1only,
                        Ab2Only = ab2only,
                        Neither = neither,
                        CombinationScore = score
                    });
            }
        }
        combos.Sort((a, b) => b.CombinationScore.CompareTo(a.CombinationScore));
        return combos;
    }
}
