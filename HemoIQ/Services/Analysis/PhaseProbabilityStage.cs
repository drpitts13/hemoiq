using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 10. Repeats the Fisher and pattern score separately for each interpretable phase
/// (IS, 37 °C, AHG and configured extra phases), unweighted, keeping antibodies above 0.3.
/// The check cell (CC) is a control, not a reactivity phase.
/// </summary>
public sealed class PhaseProbabilityStage : IAnalysisStage
{
    public string Name => "PhaseProbabilities";

    public string Execute(AnalysisContext context)
    {
        context.PhaseProbabilities = CalculatePhaseSpecificProbabilities(context);
        return $"{context.PhaseProbabilities.Count} phase(s), {context.PhaseProbabilities.Sum(p => p.Value.Count)} phase scores";
    }

    private static Dictionary<string, Dictionary<string, double>> CalculatePhaseSpecificProbabilities(AnalysisContext context)
    {
        var result = new Dictionary<string, Dictionary<string, double>>();
        // CC is a check-cell control, not an antibody reactivity phase
        var phases = ExtraPhaseParser.AllInterpretableNames(context.Settings.ExtraPhases);

        foreach (var phase in phases)
        {
            result[phase] = new();
            foreach (var ag in context.Antigens)
            {
                var antibody = $"anti-{ag}";
                double posWithAg = 0, posWithoutAg = 0, negWithAg = 0, negWithoutAg = 0;

                foreach (var (runId, runReactions) in context.ByRun)
                {
                    if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
                    if (!ctx.IsPhaseInterpretable(phase)) continue;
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
                        bool agPresent = ctx.IsAntigenPresent(cell, ag);
                        var phaseVal = ctx.GetInterpretedPhaseValue(rxn, phase);
                        bool phasePos = ReactionGrade.IsPositive(phaseVal);
                        if (phasePos && agPresent) posWithAg++;
                        else if (phasePos && !agPresent) posWithoutAg++;
                        else if (!phasePos && agPresent) negWithAg++;
                        else negWithoutAg++;
                    }
                }

                double total = posWithAg + posWithoutAg + negWithAg + negWithoutAg;
                if (total == 0 || posWithAg == 0) continue;

                try
                {
                    var pvalue = AnalysisRules.FisherExactOneSided(
                        (int)posWithAg, (int)posWithoutAg,
                        (int)negWithAg, (int)negWithoutAg);
                    double prob = pvalue < 0.5 ? 1 - pvalue : 0.0;
                    if (posWithAg > 0 && (posWithAg + posWithoutAg) > 0)
                    {
                        double ps = posWithAg / (posWithAg + posWithoutAg);
                        prob = (prob + ps) / 2;
                    }
                    if (prob > 0.3 && posWithAg > 0)
                        result[phase][antibody] = Math.Round(prob, 3);
                }
                catch { }
            }
        }
        return result;
    }
}
