using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 12. Lists, for each suspected antibody, the reactive cells that carry its antigen
/// (supporting) and the reactive cells that lack it (conflicting), with phase grades, and the
/// pattern quality (supporting / all reactive).
/// </summary>
public sealed class SuspectedEvidenceStage : IAnalysisStage
{
    public string Name => "SuspectedEvidence";

    public string Execute(AnalysisContext context)
    {
        context.SuspectedEvidence = GetSuspectedAntibodyEvidence(context);
        var conflicting = context.SuspectedEvidence.Count(e => e.Value.TotalConflicting > 0);
        return $"evidence for {context.SuspectedEvidence.Count} suspected, {conflicting} with conflicting reactive cells";
    }

    private static Dictionary<string, SuspectedEvidence> GetSuspectedAntibodyEvidence(AnalysisContext context)
    {
        var evidence = new Dictionary<string, SuspectedEvidence>();

        foreach (var (antibody, probability) in context.Suspected)
        {
            var ag = antibody.Replace("anti-", "");
            if (!AntigenConstants.IsKnown(ag)) continue;

            var supporting = new List<EvidenceCell>();
            var conflicting = new List<EvidenceCell>();

            foreach (var (runId, runReactions) in context.ByRun)
            {
                if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
                if (!ctx.TypesAntigen(ag)) continue;
                if (AntigenTreatmentEffects.GetCellEffect(ctx.Run.CellTreatment, ag)
                        == AntigenEffect.Destroyed)
                    continue;
                if (context.ExcludedFromOrdinaryScores(ctx, antibody))
                    continue;

                var panelName = context.PanelName(ctx.Run.PanelId);
                var cellDict = context.CellsByNumber(ctx.Run.PanelId);

                foreach (var rxn in runReactions)
                {
                    if (rxn.CellNumber == "AC") continue;
                    if (!cellDict.TryGetValue(rxn.CellNumber, out var cell)) continue;
                    if (!cell.HasTypedAntigen(ag)) continue;
                    bool agPresent = ctx.IsAntigenPresent(cell, ag);
                    bool isPos = ctx.IsPositive(rxn);
                    if (!isPos) continue;

                    var (sp, sv) = ctx.GetStrongestPhase(rxn);
                    var ec = new EvidenceCell
                    {
                        RunId = runId,
                        RunLabel = ctx.Run.DisplayLabel,
                        PanelId = ctx.Run.PanelId,
                        PanelName = panelName,
                        CellNumber = rxn.CellNumber,
                        IS = rxn.IS,
                        C37 = rxn.C37,
                        AHG = rxn.AHG,
                        CC = rxn.CC,
                        StrongestPhase = sp,
                        StrongestValue = sv,
                    };
                    if (agPresent) supporting.Add(ec); else conflicting.Add(ec);
                }
            }
            int totalPos = supporting.Count + conflicting.Count;
            evidence[antibody] = new SuspectedEvidence
            {
                Probability = probability,
                SupportingCells = supporting,
                ConflictingCells = conflicting,
                PatternQuality = totalPos > 0
                    ? Math.Round((double)supporting.Count / totalPos, 3) : 0,
                TotalSupporting = supporting.Count,
                TotalConflicting = conflicting.Count
            };
        }
        return evidence;
    }
}
