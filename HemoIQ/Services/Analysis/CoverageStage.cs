using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 15. Names the clinically significant antigens the linked panels do not type, and the
/// specificities the panels cannot type (never imported, or NT on every cell). Gaps are stated,
/// never treated as rule-outs.
/// </summary>
public sealed class CoverageStage : IAnalysisStage
{
    public string Name => "Coverage";

    public string Execute(AnalysisContext context)
    {
        context.UntypedClinicallySignificant = context.Settings.AcsAntigenList()
            .Where(ag => !context.Antigens.Contains(ag))
            .ToList();
        context.UntypeableSpecificities = UntypeableSpecificityClassifier.Classify(
            context.Antigens, AntigensNtOnEveryCell(context), context.Settings);
        return $"{context.UntypedClinicallySignificant.Count} clinically significant antigen(s) untyped, " +
               $"{context.UntypeableSpecificities.Count} untypeable specificities";
    }

    /// <summary>
    /// Antigens on a linked panel that are NT on every cell.
    /// A saved import order is the sheet. A panel with no saved order uses
    /// the antigens stored on its cells. An antigen outside that set was
    /// not on the panel.
    /// </summary>
    private static List<string> AntigensNtOnEveryCell(AnalysisContext context)
    {
        var db = context.Database;
        var nt = new HashSet<string>(StringComparer.Ordinal);
        var seenPanels = new HashSet<int>();
        foreach (var ctx in context.Contexts.Values)
        {
            if (!seenPanels.Add(ctx.Run.PanelId)) continue;
            var cells = context.PanelCells(ctx.Run.PanelId);
            var typed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var cell in cells)
            {
                foreach (var ag in cell.Antigens.Keys)
                {
                    if (cell.HasTypedAntigen(ag))
                        typed.Add(ag);
                }
            }

            var order = db.GetPanelAntigenOrder(ctx.Run.PanelId);
            IEnumerable<string> onPanel = order.Count > 0
                ? order.Concat(db.GetPanelExtraAntigens(ctx.Run.PanelId))
                : cells.SelectMany(c => c.Antigens.Keys);
            foreach (var ag in onPanel)
            {
                if (!AntigenConstants.IsKnown(ag) || typed.Contains(ag)) continue;
                nt.Add(ag);
            }
        }
        return nt.ToList();
    }
}
