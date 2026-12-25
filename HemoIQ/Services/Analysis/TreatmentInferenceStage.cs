using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 12. Compares each treated run with the untreated run of the same panel. A cell reactive
/// untreated and nonreactive treated, positive for a suspected antibody's antigen that the
/// treatment destroys, is reported as consistent with that antibody. A treated run with no untreated
/// run on its own panel is compared with an untreated run on another panel, cells matched by antigen
/// profile (<see cref="CrossPanelTreatmentPairing"/>).
/// </summary>
public sealed class TreatmentInferenceStage : IAnalysisStage
{
    public string Name => "TreatmentInferences";

    public string Execute(AnalysisContext context)
    {
        context.CrossPanelComparisons = CrossPanelTreatmentPairing.Build(context);
        context.TreatmentInferences = BuildTreatmentInferences(context);
        return $"{context.TreatmentInferences.Count} treatment inference(s)" +
               (context.CrossPanelComparisons.Count > 0 ? $", {context.CrossPanelComparisons.Count} cross-panel comparison(s)" : "");
    }

    private static List<TreatmentInference> BuildTreatmentInferences(AnalysisContext context)
    {
        var inferences = new List<TreatmentInference>();
        var byRun = context.ByRun;

        // Find untreated runs for comparison
        var untreatedRuns = context.Contexts.Values
            .Where(c => c.Run.IsUntreated)
            .ToList();
        var treatedRuns = context.Contexts.Values
            .Where(c => !c.Run.IsUntreated)
            .ToList();

        if (!untreatedRuns.Any() || !treatedRuns.Any()) return inferences;

        foreach (var treatedCtx in treatedRuns)
        {
            if (!byRun.TryGetValue(treatedCtx.Run.RunId, out var treatedRxns)) continue;

            // Find the untreated run for the same panel
            var untreatedCtx = untreatedRuns
                .FirstOrDefault(c => c.Run.PanelId == treatedCtx.Run.PanelId);
            Dictionary<string, Reaction> untreatedByCell;
            CrossPanelTreatmentComparison? cross = null;
            if (untreatedCtx != null)
            {
                if (!byRun.TryGetValue(untreatedCtx.Run.RunId, out var untreatedRxns)) continue;
                untreatedByCell = untreatedRxns.ToDictionary(r => r.CellNumber);
            }
            else if (context.CrossPanelComparisons.TryGetValue(treatedCtx.Run.RunId, out cross)
                     && context.Contexts.TryGetValue(cross.UntreatedRunId, out untreatedCtx)
                     && byRun.TryGetValue(cross.UntreatedRunId, out var crossRxns))
            {
                untreatedByCell = CrossPanelTreatmentPairing.UntreatedByTreatedCell(cross, crossRxns);
            }
            else continue;

            var treatedByCell = treatedRxns.ToDictionary(r => r.CellNumber);

            foreach (var (cellNum, treatedRxn) in treatedByCell)
            {
                if (cellNum == "AC") continue;
                if (!untreatedByCell.TryGetValue(cellNum, out var untreatedRxn)) continue;

                bool treatedPos = treatedCtx.IsPositive(treatedRxn);
                bool untreatedPos = untreatedCtx.IsPositive(untreatedRxn);

                if (untreatedPos && !treatedPos)
                {
                    // Reactivity lost on treated cells
                    var type = treatedCtx.Run.CellTreatment switch
                    {
                        CellTreatment.DTT    => TreatmentInferenceType.ReactivityLostOnDTT,
                        CellTreatment.Ficin  => TreatmentInferenceType.ReactivityLostOnEnzyme,
                        CellTreatment.Papain => TreatmentInferenceType.ReactivityLostOnEnzyme,
                        _                    => TreatmentInferenceType.ReactivityLostOnEnzyme,
                    };
                    var matched = cross == null
                        ? string.Empty
                        : $" (untreated: {cross.UntreatedPanelName} cell " +
                          $"{cross.Pairs.First(pair => string.Equals(pair.TreatedCell, cellNum, StringComparison.OrdinalIgnoreCase)).UntreatedCell}, " +
                          "matched by antigen profile)";
                    // Which suspected antibodies does this cell support?
                    var cellDict = context.CellsByNumber(treatedCtx.Run.PanelId);
                    if (!cellDict.TryGetValue(cellNum, out var cell)) continue;

                    foreach (var (ab, _) in context.Suspected)
                    {
                        var ag = ab.Replace("anti-", "");
                        var effect = AntigenTreatmentEffects.GetCellEffect(
                            treatedCtx.Run.CellTreatment, ag);
                        if (effect == AntigenEffect.Destroyed && cell.GetAntigen(ag) == "+")
                        {
                            inferences.Add(new TreatmentInference
                            {
                                RunLabel = treatedCtx.Run.DisplayLabel,
                                Antibody = ab,
                                InferenceType = type,
                                Observation =
                                    $"Cell {cellNum}: reactive untreated{matched}, non-reactive on " +
                                    $"{treatedCtx.Run.DisplayLabel} — consistent with {ab} " +
                                    $"(antigen {ag} destroyed by {treatedCtx.Run.CellTreatment}).",
                            });
                        }
                    }
                }
            }
        }

        return inferences.DistinctBy(i => i.Observation).ToList();
    }
}
