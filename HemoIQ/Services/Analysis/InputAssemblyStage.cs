using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 1. Reads the specimen's reactions and runs, builds each run's treatment context, the
/// analyzed antigen list (known antigens typed on the linked panels) and the rules. With no
/// reactions it returns an empty result and halts the pipeline.
/// </summary>
public sealed class InputAssemblyStage : IAnalysisStage
{
    public string Name => "InputAssembly";

    public string Execute(AnalysisContext context)
    {
        var db = context.Database;
        context.Reactions = db.GetAllSpecimenReactions(context.SpecimenId);
        if (context.Reactions.Count == 0)
        {
            context.Result = new AnalysisResult { SpecimenId = context.SpecimenId };
            context.Halted = true;
            return "no reactions; empty result";
        }

        context.Runs = db.GetAllSpecimenRuns(context.SpecimenId);
        context.Contexts = BuildContexts(context, context.Runs);
        context.Antigens = RelevantAntigens(context.Contexts);
        context.ByRun = GroupByRun(context.Reactions);
        context.Rules = db.GetAllRules();
        return $"{context.Reactions.Count} reactions, {context.Runs.Count} runs, " +
               $"{context.PanelIds.Count()} panels, {context.Antigens.Count} antigens, {context.Rules.Count} rules";
    }

    /// <summary>Treatment context for each run, with its panel's extra and typed antigens.</summary>
    public static Dictionary<int, RunContext> BuildContexts(AnalysisContext context, List<PanelRun> runs)
    {
        var db = context.Database;
        var extrasByPanel = new Dictionary<int, List<string>>();
        var typedByPanel = new Dictionary<int, List<string>>();
        foreach (var panelId in runs.Select(r => r.PanelId).Distinct())
        {
            extrasByPanel[panelId] = db.GetPanelExtraAntigens(panelId);
            typedByPanel[panelId] = db.GetPanelTypedAntigens(panelId);
        }

        var dict = new Dictionary<int, RunContext>();
        foreach (var run in runs)
            dict[run.RunId] = new RunContext(run, extrasByPanel[run.PanelId], typedByPanel[run.PanelId]);
        return dict;
    }

    /// <summary>Known antigens (plus panel extras) typed on at least one linked panel.</summary>
    public static IReadOnlyList<string> RelevantAntigens(Dictionary<int, RunContext> contexts)
    {
        var typed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ctx in contexts.Values)
        {
            foreach (var ag in ctx.TypedAntigens)
                typed.Add(ag);
        }
        if (typed.Count == 0)
        {
            var extras = contexts.Values.SelectMany(c => c.ExtraAntigens);
            return AntigenConstants.GetAnalyzedAntigens(extras);
        }
        var extrasOnPanels = contexts.Values.SelectMany(c => c.ExtraAntigens);
        return AntigenConstants.GetAnalyzedAntigens(extrasOnPanels)
            .Where(typed.Contains)
            .ToList();
    }

    public static Dictionary<int, List<Reaction>> GroupByRun(List<Reaction> reactions)
    {
        var dict = new Dictionary<int, List<Reaction>>();
        foreach (var r in reactions)
        {
            if (!dict.ContainsKey(r.RunId)) dict[r.RunId] = new();
            dict[r.RunId].Add(r);
        }
        return dict;
    }
}
