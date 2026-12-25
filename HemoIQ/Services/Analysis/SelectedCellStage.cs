using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 21. Recommends untested inventory cells (active panels, or every panel when none is
/// active) that would resolve the remaining candidates, fill a separation shortfall, or supply
/// a rare antigen-negative cell.
/// </summary>
public sealed class SelectedCellStage : IAnalysisStage
{
    public string Name => "SelectedCells";

    public string Execute(AnalysisContext context)
    {
        var result = context.RequireResult();
        result.SelectedCellRecommendations = RecommendSelectedCells(context, result);
        return $"{result.SelectedCellRecommendations.Count} selected cell(s) recommended";
    }

    private static List<SelectedCellRecommendation> RecommendSelectedCells(AnalysisContext context, AnalysisResult result)
    {
        var db = context.Database;
        var tested = context.Reactions
            .Where(r => r.CellNumber != "AC")
            .Select(r => (r.PanelId, r.CellNumber))
            .Distinct()
            .ToList();
        var inventory = new List<(Panel Panel, PanelCell Cell)>();
        foreach (var panel in db.GetActivePanels())
        {
            foreach (var cell in db.GetPanelCells(panel.PanelId))
                inventory.Add((panel, cell));
        }
        if (inventory.Count == 0)
        {
            foreach (var panel in db.GetAllPanels())
            {
                foreach (var cell in db.GetPanelCells(panel.PanelId))
                    inventory.Add((panel, cell));
            }
        }
        return SelectedCellRecommender.Recommend(result, tested, inventory);
    }
}
