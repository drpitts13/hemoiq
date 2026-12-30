using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 7. The cell counts alone (Ag+ reactive, Ag- nonreactive) are not enough for the
/// identification rule: it is also not met when an antigen-positive cell that should react
/// did not (homozygous for a dosage antigen, or positive for an antigen without dosage), on a
/// run where the antigen is intact. Reactivity another antibody can explain is the separate
/// multiple-antibody separation criterion, with its own rule and history exemptions.
/// Scores and the suspected list are unchanged.
/// </summary>
public sealed class IdentificationRuleStage : IAnalysisStage
{
    /// <summary>
    /// Antigens whose expression varies so much between donors that a nonreactive positive cell
    /// is expected with a genuine antibody; their nonreactive cells are not conflicts.
    /// </summary>
    private static readonly HashSet<string> VariableExpressionAntigens = new(StringComparer.Ordinal)
    {
        "P1", "Xga"
    };

    public string Name => "IdentificationRule";

    public string Execute(AnalysisContext context)
    {
        ApplyIdentificationChecks(context);
        var stats = context.SuspectedStatistics;
        var met = stats.Count(s => s.Value.MeetsIdentificationRule);
        var conflicted = stats.Count(s => s.Value.ConflictingCells.Count > 0);
        return $"{met} of {stats.Count} suspected meet the identification rule, {conflicted} with conflicting cells";
    }

    private static void ApplyIdentificationChecks(AnalysisContext context)
    {
        var stats = context.SuspectedStatistics;
        if (stats.Count == 0) return;
        var cellsByPanel = context.CellsByNumberByPanel();
        var panelNames = context.PanelNamesByPanel();
        foreach (var (antibody, st) in stats)
        {
            var ag = antibody.StartsWith("anti-", StringComparison.Ordinal) ? antibody[5..] : antibody;
            if (!AntigenConstants.IsKnown(ag)) continue;
            st.ConflictingCells.Clear();
            var seenConflict = new HashSet<(int, string)>();
            foreach (var (runId, reactions) in context.ScoringByRun)
            {
                if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
                if (!ctx.TypesAntigen(ag)) continue;
                if (context.ExcludedFromOrdinaryScores(ctx, antibody)) continue;
                var cells = cellsByPanel[ctx.Run.PanelId];
                foreach (var rxn in reactions)
                {
                    if (rxn.CellNumber == "AC") continue;
                    if (!cells.TryGetValue(rxn.CellNumber, out var cell)) continue;
                    if (!cell.HasTypedAntigen(ag) || !ctx.IsAntigenPresent(cell, ag)) continue;
                    if (ctx.IsNegative(rxn) && ShouldHaveReacted(cell, ag)
                             && seenConflict.Add((ctx.Run.PanelId, rxn.CellNumber)))
                    {
                        var where = string.IsNullOrWhiteSpace(ctx.Run.DisplayLabel)
                            ? panelNames[ctx.Run.PanelId]
                            : $"{panelNames[ctx.Run.PanelId]}, {ctx.Run.DisplayLabel}";
                        st.ConflictingCells.Add($"{where} cell {rxn.CellNumber}");
                    }
                }
            }

            var countsMet = st.PositiveAgPositiveCount >= st.IdentificationRequired
                            && st.NegativeAgNegativeCount >= st.IdentificationRequired;
            st.MeetsIdentificationRule = countsMet && st.ConflictingCells.Count == 0;
        }
    }

    /// <summary>
    /// A nonreactive cell positive for the antigen argues against the antibody when the cell is
    /// homozygous for a dosage antigen, or the antigen has no antithetical partner (no dosage),
    /// except antigens of widely variable expression.
    /// </summary>
    private static bool ShouldHaveReacted(PanelCell cell, string ag)
    {
        if (VariableExpressionAntigens.Contains(ag)) return false;
        if (!AntigenConstants.AntitheticalPairs.ContainsKey(ag)) return true;
        return cell.IsHomozygousFor(ag);
    }
}
