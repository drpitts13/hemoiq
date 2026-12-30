using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 3. Counts nonreactive antigen-positive cells per antibody. A cell does not count when
/// the run is prewarmed and the antibody is cold-reacting, the serum treatment removes the
/// antibody, or the cell treatment destroys the antigen (each gate is reported once as a
/// <see cref="GatedRuleout"/>). Heterozygous cells count only where the rules allow; the others
/// are kept as dosage-excluded cells. Builds the rule-out evaluation for each antibody (required
/// count, conflicting reactive cells, explanation) and the ruled-out list.
/// </summary>
public sealed class RuleoutStage : IAnalysisStage
{
    public string Name => "RuleOut";

    public string Execute(AnalysisContext context)
    {
        context.ObservedRuleouts = CalculateRuleouts(context, out var gated);
        context.GatedRuleouts = gated;
        context.DetailedRuleouts = GetDetailedRuleouts(context, out var dosageExcluded);
        context.DosageExcluded = dosageExcluded;
        context.RuleoutEvaluations = BuildRuleoutEvaluations(context);
        context.RuledOut = context.RuleoutEvaluations
            .Where(e => e.MeetsCriteria)
            .ToDictionary(e => e.Antibody, e => e.ObservedCount);
        return $"{context.RuleoutEvaluations.Count} evaluated, {context.RuledOut.Count} ruled out, " +
               $"{context.GatedRuleouts.Count} gated, {context.DosageExcluded.Count} with dosage-excluded cells";
    }

    private static Dictionary<string, int> CalculateRuleouts(
        AnalysisContext context, out List<GatedRuleout> gatedRuleouts)
    {
        var ruledOut = new Dictionary<string, int>();
        gatedRuleouts = new List<GatedRuleout>();
        var gatedSeen = new HashSet<string>(); // prevent duplicate gate messages

        foreach (var (runId, runReactions) in context.ScoringByRun)
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
            var cellDict = context.CellsByNumber(ctx.Run.PanelId);

            foreach (var rxn in runReactions)
            {
                if (rxn.CellNumber == "AC") continue;
                if (!ctx.IsNegative(rxn)) continue;
                if (!cellDict.TryGetValue(rxn.CellNumber, out var cell)) continue;

                foreach (var ag in context.Antigens)
                {
                    if (!ctx.TypesAntigen(ag)) continue;
                    if (cell.GetAntigen(ag) != "+") continue;
                    var antibody = $"anti-{ag}";

                    if (ctx.PrewarmRemoves(antibody))
                    {
                        var gateKey = $"{antibody}|prewarm";
                        if (gatedSeen.Add(gateKey))
                            gatedRuleouts.Add(new GatedRuleout
                            {
                                Antibody = antibody,
                                Antigen = ag,
                                CellTreatmentLabel =
                                    AntigenTreatmentEffects.GetDisplayName(ctx.Run.SerumTreatment),
                                Reason =
                                    $"{AnalysisRules.RunName(ctx)} is prewarmed, which is expected to remove cold-reacting {antibody}; " +
                                    "a nonreactive cell in it cannot rule that antibody out. Rule it out on non-prewarmed testing.",
                            });
                        continue;
                    }

                    if (AnalysisRules.SerumRemovesAntibody(ctx, antibody))
                    {
                        var gateKey = $"{antibody}|serum|{ctx.Run.SerumTreatment}";
                        if (gatedSeen.Add(gateKey))
                            gatedRuleouts.Add(new GatedRuleout
                            {
                                Antibody = antibody,
                                Antigen = ag,
                                CellTreatmentLabel =
                                    AntigenTreatmentEffects.GetDisplayName(ctx.Run.SerumTreatment),
                                Reason =
                                    $"{ctx.Run.DisplayLabel} is expected to remove {antibody}; " +
                                    "a negative reaction on this aliquot cannot rule it out.",
                            });
                        continue;
                    }

                    // Check whether the treatment destroys this antigen on the cell.
                    // If so, a negative reaction is uninformative for this antibody.
                    if (!ctx.CanContributeRuleout(ag, cell))
                    {
                        var gateKey = $"{antibody}|{ctx.Run.CellTreatment}";
                        if (gatedSeen.Add(gateKey))
                            gatedRuleouts.Add(new GatedRuleout
                            {
                                Antibody = antibody,
                                Antigen = ag,
                                CellTreatmentLabel =
                                    AntigenTreatmentEffects.GetDisplayName(ctx.Run.CellTreatment),
                                Reason = $"{ag} is destroyed by {ctx.Run.CellTreatment}; " +
                                         "negative reactions cannot rule out this antibody.",
                            });
                        continue;
                    }

                    if (AnalysisRules.CanRuleOut(ag, cell, context.Rules))
                    {
                        ruledOut.TryGetValue(antibody, out var cnt);
                        ruledOut[antibody] = cnt + 1;
                    }
                }
            }
        }
        return ruledOut;
    }

    private static Dictionary<string, List<RuleoutDetail>> GetDetailedRuleouts(
        AnalysisContext context, out Dictionary<string, List<RuleoutDetail>> dosageExcluded)
    {
        var result = new Dictionary<string, List<RuleoutDetail>>();
        // Nonreactive antigen-positive cells left out only because of dosage: heterozygous, or
        // zygosity unknown (antithetical antigen not typed), where heterozygous cells are not allowed.
        dosageExcluded = new Dictionary<string, List<RuleoutDetail>>();

        foreach (var (runId, runReactions) in context.ScoringByRun)
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
            var panelName = context.PanelName(ctx.Run.PanelId);
            var cellDict = context.CellsByNumber(ctx.Run.PanelId);

            foreach (var rxn in runReactions)
            {
                if (rxn.CellNumber == "AC") continue;
                if (!ctx.IsNegative(rxn)) continue;
                if (!cellDict.TryGetValue(rxn.CellNumber, out var cell)) continue;

                foreach (var ag in context.Antigens)
                {
                    if (!ctx.TypesAntigen(ag)) continue;
                    if (cell.GetAntigen(ag) != "+") continue;
                    var antibodyForSerum = $"anti-{ag}";
                    if (AnalysisRules.SerumRemovesAntibody(ctx, antibodyForSerum)) continue;
                    if (ctx.PrewarmRemoves(antibodyForSerum)) continue;
                    if (!ctx.CanContributeRuleout(ag, cell)) continue;
                    var target = AnalysisRules.CanRuleOut(ag, cell, context.Rules) ? result : dosageExcluded;

                    var antibody = $"anti-{ag}";
                    var antithetical = AntigenConstants.AntitheticalPairs
                        .TryGetValue(ag, out var at) ? at : null;
                    var antitheticalTyped = antithetical != null && cell.HasTypedAntigen(antithetical);
                    var antitheticalVal = antitheticalTyped ? cell.GetAntigen(antithetical!) : null;
                    var isHomo = cell.IsHomozygousFor(ag);

                    if (!target.ContainsKey(antibody)) target[antibody] = new();
                    target[antibody].Add(new RuleoutDetail
                    {
                        RunId = runId,
                        RunLabel = ctx.Run.DisplayLabel,
                        PanelId = ctx.Run.PanelId,
                        PanelName = panelName,
                        CellNumber = rxn.CellNumber,
                        Antigen = ag,
                        AntigenValue = "+",
                        Antithetical = antithetical,
                        AntitheticalValue = antitheticalVal,
                        IsHomozygous = isHomo,
                        IS = rxn.IS,
                        C37 = rxn.C37,
                        AHG = rxn.AHG,
                        CC = rxn.CC,
                    });
                }
            }
        }
        return result;
    }

    private static List<RuleoutEvaluation> BuildRuleoutEvaluations(AnalysisContext context)
    {
        var observed = context.ObservedRuleouts;
        var dosageExcluded = context.DosageExcluded;
        var rules = context.Rules;
        var labDefault = context.Settings.DefaultMinRuleoutCount;
        var conflicts = CollectConflictingReactiveCells(context);
        var list = new List<RuleoutEvaluation>();

        // Antibodies with no qualifying cell but dosage-excluded ones still get an evaluation, so the
        // reason they are not ruled out is stated rather than silent.
        var all = observed.Keys.Union(dosageExcluded.Keys, StringComparer.Ordinal)
            .Select(ab => (Antibody: ab, Count: observed.TryGetValue(ab, out var n) ? n : 0));
        foreach (var (antibody, count) in all.OrderBy(x => x.Antibody))
        {
            var antigen = antibody.StartsWith("anti-", StringComparison.OrdinalIgnoreCase)
                ? antibody[5..]
                : antibody;
            context.DetailedRuleouts.TryGetValue(antibody, out var cells);
            cells ??= new List<RuleoutDetail>();
            var rule = RuleoutPolicy.FindAntibodyRule(antibody, rules);
            var required = RuleoutPolicy.ResolveRequiredCount(antibody, rules, labDefault);
            conflicts.TryGetValue(antibody, out var conflicting);

            var evaluation = new RuleoutEvaluation
            {
                Antibody = antibody,
                Antigen = antigen,
                ObservedCount = count,
                RequiredCount = required,
                HomozygousCount = cells.Count(c => c.IsHomozygous),
                HeterozygousCount = cells.Count(c => !c.IsHomozygous),
                HeterozygousAllowed = RuleoutPolicy.HeterozygousAllowed(antigen, rules),
                MeetsCriteria = count >= required,
                PolicySource = rule != null ? "antibody rule" : "lab default",
                Cells = cells,
                DosageExcludedCells = dosageExcluded.TryGetValue(antibody, out var excluded) ? excluded : new List<RuleoutDetail>(),
                ConflictingReactiveCells = conflicting ?? new List<ReactiveConflictCell>(),
            };
            evaluation.Explanation = RuleoutPolicy.FormatExplanation(evaluation);
            list.Add(evaluation);
        }

        return list;
    }

    private static Dictionary<string, List<ReactiveConflictCell>> CollectConflictingReactiveCells(AnalysisContext context)
    {
        // Ordinal: anti-K and anti-k are different antibodies with different conflicting cells.
        var result = new Dictionary<string, List<ReactiveConflictCell>>(StringComparer.Ordinal);
        var seen = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var (runId, runReactions) in context.ScoringByRun)
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
            var panelName = context.PanelName(ctx.Run.PanelId);
            var cellDict = context.CellsByNumber(ctx.Run.PanelId);
            foreach (var rxn in runReactions)
            {
                if (rxn.CellNumber == "AC") continue;
                if (!ctx.IsPositive(rxn)) continue;
                if (!cellDict.TryGetValue(rxn.CellNumber, out var cell)) continue;
                foreach (var ag in context.Antigens)
                {
                    if (!ctx.TypesAntigen(ag)) continue;
                    if (cell.GetAntigen(ag) != "+") continue;
                    var antibody = $"anti-{ag}";
                    if (context.ExcludedFromOrdinaryScores(ctx, antibody)) continue;
                    if (!seen.TryGetValue(antibody, out var keys))
                    {
                        keys = new HashSet<string>(StringComparer.Ordinal);
                        seen[antibody] = keys;
                    }
                    if (!keys.Add($"{runId}:{rxn.CellNumber}")) continue;
                    if (!result.TryGetValue(antibody, out var cells))
                    {
                        cells = new List<ReactiveConflictCell>();
                        result[antibody] = cells;
                    }
                    var (phase, value) = ctx.GetStrongestPhase(rxn);
                    cells.Add(new ReactiveConflictCell
                    {
                        PanelName = panelName,
                        CellNumber = rxn.CellNumber,
                        RunLabel = ctx.Run.DisplayLabel,
                        StrongestPhase = phase,
                        StrongestValue = value,
                        CC = rxn.CC,
                    });
                }
            }
        }
        return result;
    }
}
