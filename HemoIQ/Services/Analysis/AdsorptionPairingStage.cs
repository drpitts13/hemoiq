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
        return context.PanreactiveUntreatedRunIds.Count == 0
            ? "no panreactive untreated run beside adsorption"
            : $"{context.PanreactiveUntreatedRunIds.Count} panreactive untreated run(s) left out of ordinary scores";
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
