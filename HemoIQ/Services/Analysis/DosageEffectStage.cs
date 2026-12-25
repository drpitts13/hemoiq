using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 11. For suspected antibodies (score at least 0.6) to an antigen with an antithetical
/// partner, compares the average reaction strength on homozygous and heterozygous cells. A
/// homozygous average more than half a grade stronger is reported as a dosage effect.
/// </summary>
public sealed class DosageEffectStage : IAnalysisStage
{
    public string Name => "DosageEffects";

    public string Execute(AnalysisContext context)
    {
        context.DosageEffects = DetectDosageEffects(context);
        return context.DosageEffects.Count == 0
            ? "no dosage effect"
            : "dosage effect for " + string.Join(", ", context.DosageEffects.Select(d => d.Antibody));
    }

    private static List<DosageEffect> DetectDosageEffects(AnalysisContext context)
    {
        var warnings = new List<DosageEffect>();

        foreach (var (antibody, prob) in context.Suspected)
        {
            if (prob < 0.6) continue;
            var ag = antibody.Replace("anti-", "");
            if (!AntigenConstants.AntitheticalPairs.TryGetValue(ag, out var antithetical)) continue;

            var homoRxns = new List<double>();
            var hetRxns = new List<double>();

            foreach (var (runId, runReactions) in context.ByRun)
            {
                if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
                if (!ctx.TypesAntigen(ag)) continue;
                // Use only untreated (or enhanced) runs for dosage analysis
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
                    bool isHomo = cell.IsHomozygousFor(ag);
                    bool isHet = cell.GetAntigen(ag) == "+" &&
                                 cell.HasTypedAntigen(antithetical) &&
                                 cell.GetAntigen(antithetical) == "+";
                    if (!isHomo && !isHet) continue;
                    var (_, sv) = ctx.GetStrongestPhase(rxn);
                    double str = RunContext.ReactionToNumeric(sv);
                    if (isHomo) homoRxns.Add(str); else hetRxns.Add(str);
                }
            }

            if (homoRxns.Count > 0 && hetRxns.Count > 0)
            {
                double avgH = homoRxns.Average(), avgT = hetRxns.Average();
                if (avgH > avgT + 0.5)
                    warnings.Add(new DosageEffect
                    {
                        Antibody = antibody,
                        Antigen = ag,
                        AvgHomozygous = Math.Round(avgH, 2),
                        AvgHeterozygous = Math.Round(avgT, 2),
                        HomozygousCount = homoRxns.Count,
                        HeterozygousCount = hetRxns.Count,
                        Severity = (avgH - avgT) > 1.0 ? "high" : "medium"
                    });
            }
        }
        return warnings;
    }
}
