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
/// <remarks>
/// Round 3 #18: the lab chooses the rule (<see cref="LabSettings.IdentificationRuleMode"/>): "3+3"
/// (N + N cells), "Fisher" (one-sided Fisher p ≤ 0.05 on distinct donor cells, with at least
/// <see cref="AnalysisRules.FisherRuleMinPositiveCells"/> reactive antigen-positive cells), or "Either".
/// The p used here is computed on distinct donors, unweighted: reactive or not against antigen
/// present or not, over the runs where the antigen is typed, intact and not excluded. Conflicting
/// cells stop the rule in every mode. The variable-expression antigens are the shared list
/// (<see cref="AntigenExpression.VariableExpressionAntigens"/>), and a donor tested in several runs
/// is one conflict (round 3 #4, #5).
/// </remarks>
public sealed class IdentificationRuleStage : IAnalysisStage
{
    public string Name => "IdentificationRule";

    public string Execute(AnalysisContext context)
    {
        ApplyIdentificationChecks(context);
        var stats = context.SuspectedStatistics;
        var met = stats.Count(s => s.Value.MeetsIdentificationRule);
        var byFisher = stats.Count(s => s.Value.MeetsIdentificationRule && s.Value.RuleMetBy == "fisher");
        var conflicted = stats.Count(s => s.Value.ConflictingCells.Count > 0);
        return $"{met} of {stats.Count} suspected meet the identification rule ({AnalysisRules.IdentificationRuleMode(context.Settings)})" +
               (byFisher > 0 ? $", {byFisher} by Fisher p ≤ 0.05" : "") +
               $", {conflicted} with conflicting cells";
    }

    private static void ApplyIdentificationChecks(AnalysisContext context)
    {
        var stats = context.SuspectedStatistics;
        if (stats.Count == 0) return;
        var cellsByPanel = context.CellsByNumberByPanel();
        var panelNames = context.PanelNamesByPanel();
        var mode = AnalysisRules.IdentificationRuleMode(context.Settings);
        foreach (var (antibody, st) in stats)
        {
            var ag = antibody.StartsWith("anti-", StringComparison.Ordinal) ? antibody[5..] : antibody;
            if (!AntigenConstants.IsKnown(ag)) continue;
            st.ConflictingCells.Clear();
            var seenConflict = new HashSet<string>(StringComparer.Ordinal);
            // Distinct donors per 2×2 group, for the Fisher rule.
            var reactivePos = new HashSet<string>(StringComparer.Ordinal);
            var reactiveNeg = new HashSet<string>(StringComparer.Ordinal);
            var nonreactivePos = new HashSet<string>(StringComparer.Ordinal);
            var nonreactiveNeg = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (runId, reactions) in context.ScoringByRun)
            {
                if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
                if (!ctx.TypesAntigen(ag)) continue;
                if (context.ExcludedFromOrdinaryScores(ctx, antibody)) continue;
                var destroyed = AntigenTreatmentEffects.GetCellEffect(ctx.Run.CellTreatment, ag) == AntigenEffect.Destroyed;
                var cells = cellsByPanel[ctx.Run.PanelId];
                foreach (var rxn in reactions)
                {
                    if (rxn.CellNumber == "AC") continue;
                    if (!cells.TryGetValue(rxn.CellNumber, out var cell)) continue;
                    if (!cell.HasTypedAntigen(ag)) continue;
                    var donor = context.DonorKey(ctx.Run.PanelId, cell);
                    var present = ctx.IsAntigenPresent(cell, ag);
                    if (!destroyed)
                    {
                        if (ctx.IsPositive(rxn)) (present ? reactivePos : reactiveNeg).Add(donor);
                        else if (ctx.IsNegative(rxn)) (present ? nonreactivePos : nonreactiveNeg).Add(donor);
                    }
                    if (!present) continue;
                    if (ctx.IsNegative(rxn) && ShouldHaveReacted(cell, ag) && seenConflict.Add(donor))
                    {
                        var where = string.IsNullOrWhiteSpace(ctx.Run.DisplayLabel)
                            ? panelNames[ctx.Run.PanelId]
                            : $"{panelNames[ctx.Run.PanelId]}, {ctx.Run.DisplayLabel}";
                        st.ConflictingCells.Add($"{where} cell {rxn.CellNumber}");
                    }
                }
            }

            // A donor both reactive and nonreactive (runs disagree) counts where it reacted.
            nonreactivePos.ExceptWith(reactivePos);
            nonreactiveNeg.ExceptWith(reactiveNeg);
            double? p = reactivePos.Count > 0
                ? Math.Round(AnalysisRules.FisherExactOneSided(reactivePos.Count, reactiveNeg.Count, nonreactivePos.Count, nonreactiveNeg.Count), 4)
                : null;
            st.IdentificationPValue = p;
            st.RuleMode = mode;
            var metBy = AnalysisRules.IdentificationRuleMetBy(context.Settings,
                st.PositiveAgPositiveCount, st.NegativeAgNegativeCount, p);
            st.MeetsIdentificationRule = metBy.Length > 0 && st.ConflictingCells.Count == 0;
            st.RuleMetBy = st.MeetsIdentificationRule ? metBy : string.Empty;
        }
    }

    /// <summary>
    /// A nonreactive cell positive for the antigen argues against the antibody when the cell is
    /// homozygous for a dosage antigen, or the antigen has no antithetical partner (no dosage),
    /// except antigens of widely variable expression.
    /// </summary>
    private static bool ShouldHaveReacted(PanelCell cell, string ag)
    {
        if (AntigenExpression.IsVariable(ag)) return false;
        if (!AntigenExpression.HasDosage(ag)) return true;
        return cell.IsHomozygousFor(ag);
    }
}
