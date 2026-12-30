using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 2. A panreactive untreated run paired with autoadsorption or allogeneic adsorption is
/// not ordinary alloantibody evidence. Marks such runs so every later score leaves them out, and
/// records why in <see cref="AnalysisContext.ScoreExclusions"/>. The adsorbed aliquot stays in the
/// scores except for specificities it is expected to remove.
/// </summary>
public sealed class AdsorptionPairingStage : IAnalysisStage
{
    public string Name => "AdsorptionPairing";

    public string Execute(AnalysisContext context)
    {
        Mark(context.ByRun, context.Contexts, context.PanreactiveUntreatedRunIds, context.ScoreExclusions);
        context.AdsorptionAssessments.Clear();
        context.AdsorptionAssessments.AddRange(Assess(context));
        return (context.PanreactiveUntreatedRunIds.Count == 0
            ? "no panreactive untreated run beside adsorption"
            : $"{context.PanreactiveUntreatedRunIds.Count} panreactive untreated run(s) left out of ordinary scores") +
            (context.AdsorptionAssessments.Count == 0 ? string.Empty : $", {context.AdsorptionAssessments.Count} adsorbed aliquot(s) assessed");
    }

    /// <summary>
    /// Round 3 #27. For each adsorbed aliquot: the antibodies counted as removed (antigens on the adsorbing cells,
    /// or the fixed R1R1/R2R2/rr list), those expected to remain (antigens the adsorbing cells lack), and the
    /// completeness: as recorded, and checked against the aliquot itself (still panreactive, or reactive with
    /// cells carrying only removed specificities, suggests an incomplete adsorption). Evidence for review.
    /// </summary>
    public static List<AdsorptionAssessment> Assess(AnalysisContext context)
    {
        var list = new List<AdsorptionAssessment>();
        foreach (var ctx in context.Contexts.Values.OrderBy(c => c.Run.RunId))
        {
            if (!AnalysisRules.IsAdsorptionRun(ctx)) continue;
            var run = ctx.Run;
            var auto = ctx.IsAutoAdsorbed;
            var removed = ctx.AbsorbedAntibodies.ToList();
            var remain = auto ? new List<string>() : AdsorptionModel.ExpectedToRemain(run, context.Antigens)
                .Where(ab => !removed.Any(r => RuleoutPolicy.SameAntibody(r, ab))).ToList();
            var source = auto ? "autologous"
                : !string.IsNullOrWhiteSpace(run.AdsorbingPhenotype) ? "run"
                : run.SerumTreatment == SerumTreatment.AlloAdsorption ? "not recorded" : "fixed";
            int reactive = 0, evaluated = 0;
            if (context.ByRun.TryGetValue(run.RunId, out var rxns))
                AnalysisRules.IsPanreactive(ctx, rxns, out reactive, out evaluated);
            var stillPanreactive = evaluated >= 4 && reactive * 5 >= evaluated * 4;
            var label = run.DisplayLabel;
            var sb = new System.Text.StringBuilder($"{label}: ");
            if (auto)
                sb.Append("autoadsorption is expected to remove the autoantibody; alloantibodies are expected to remain. ");
            else if (source == "not recorded")
                sb.Append("the adsorbing cells' phenotype is not recorded, so no specificity counts as removed: record it on the run to use this aliquot fully. ");
            else
            {
                sb.Append(source == "run"
                    ? $"adsorbed with cells typed {run.AdsorbingPhenotype.Trim()}. "
                    : "adsorbed with the standard cells of this treatment (no phenotype recorded beyond the Rh type). ");
                sb.Append(removed.Count == 0 ? "No specificity counts as removed. " : $"Counted as removed (antigen on the adsorbing cells): {string.Join(", ", removed)}. ");
                if (remain.Count > 0)
                    sb.Append($"Expected to remain (antigen absent from the adsorbing cells): {string.Join(", ", remain)}. ");
                sb.Append("Antibodies to antigens not typed on the adsorbing cells are neither removed nor expected. ");
            }
            switch (run.AdsorptionCompleteness)
            {
                case AdsorptionCompleteness.Complete:
                    sb.Append("Adsorption recorded as complete. ");
                    break;
                case AdsorptionCompleteness.Incomplete:
                    sb.Append("Adsorption recorded as incomplete: the specificities counted as removed may still react, so repeat the adsorption before relying on this aliquot. ");
                    break;
                default:
                    sb.Append("Completeness not recorded. ");
                    break;
            }
            if (stillPanreactive)
                sb.Append($"The aliquot still reacts with {reactive} of {evaluated} evaluated cells, which suggests an incomplete adsorption (or an antibody the cells cannot remove). ");
            sb.Append("Not a diagnosis.");
            list.Add(new AdsorptionAssessment
            {
                RunId = run.RunId,
                RunLabel = label,
                AdsorbingPhenotype = source == "fixed" ? AntigenTreatmentEffects.GetDisplayName(run.SerumTreatment) : run.AdsorbingPhenotype.Trim(),
                Source = source,
                Removed = removed,
                ExpectedToRemain = remain,
                Completeness = run.AdsorptionCompleteness,
                ReactiveCells = reactive,
                EvaluatedCells = evaluated,
                Explanation = sb.ToString(),
            });
        }
        return list;
    }

    public static void Mark(
        Dictionary<int, List<Reaction>> byRun,
        Dictionary<int, RunContext> contexts,
        ISet<int> panreactiveUntreatedRunIds,
        ISet<string> exclusions)
    {
        panreactiveUntreatedRunIds.Clear();
        var adsorbed = contexts.Values.Where(AnalysisRules.IsAdsorptionRun).ToList();
        if (adsorbed.Count == 0) return;

        foreach (var untreated in contexts.Values.Where(c => c.Run.SerumTreatment == SerumTreatment.None))
        {
            var paired = adsorbed.Where(a =>
                a.Run.PanelId == untreated.Run.PanelId
                && a.Run.CellTreatment == untreated.Run.CellTreatment
                && a.Run.RunId != untreated.Run.RunId
                && byRun.ContainsKey(a.Run.RunId)).ToList();
            if (paired.Count == 0) continue;
            if (!byRun.TryGetValue(untreated.Run.RunId, out var reactions)) continue;
            if (!AnalysisRules.IsPanreactive(untreated, reactions, out var reactive, out var evaluated)) continue;

            panreactiveUntreatedRunIds.Add(untreated.Run.RunId);
            AddExclusion(exclusions, untreated, paired.Where(a => a.IsAutoAdsorbed).ToList(), reactive, evaluated, auto: true);
            AddExclusion(exclusions, untreated, paired.Where(a => !a.IsAutoAdsorbed).ToList(), reactive, evaluated, auto: false);
        }
    }

    private static void AddExclusion(
        ISet<string> exclusions,
        RunContext untreated,
        List<RunContext> paired,
        int reactive,
        int evaluated,
        bool auto)
    {
        if (paired.Count == 0) return;
        var labels = string.Join(", ", paired.Select(a => a.Run.DisplayLabel).Distinct(StringComparer.Ordinal));
        var guidance = auto
            ? "Use the autoadsorbed aliquot for underlying alloantibody evidence."
            : "Use the adsorbed aliquot for specificities it is not expected to remove. " +
              "Removal or survival of the expected specificities stays on the absorption comparison.";
        exclusions.Add(
            $"{untreated.Run.DisplayLabel} is panreactive ({reactive} of {evaluated} evaluated cells) " +
            $"and is paired with {labels}. Reactions on this untreated run were excluded from " +
            $"ordinary probability and pattern scores. {guidance} Not a diagnosis.");
    }
}
