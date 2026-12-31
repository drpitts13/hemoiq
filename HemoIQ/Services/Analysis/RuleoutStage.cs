using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 4. Counts nonreactive antigen-positive cells per antibody. A cell does not count when
/// the run is prewarmed and the antibody is cold-reacting, the serum treatment removes the
/// antibody, or the cell treatment destroys the antigen (each gate is reported once as a
/// <see cref="GatedRuleout"/>). Heterozygous cells count only where the rules allow (and never in a
/// weak batch, round 3 #9); the others are kept as dosage-excluded cells. Builds the rule-out
/// evaluation for each antibody (required count, conflicting reactive cells, explanation) and the
/// ruled-out list.
/// </summary>
/// <remarks>
/// Round 3 evidence foundations:
/// <list type="bullet">
/// <item><b>Quality (#2).</b> Each rule-out cell gets a <see cref="RuleoutQuality"/>: Reduced when its
/// check cell did not react (the AHG negative is not controlled), when the reagent was past its expiry date on the day of the run, when the run used a weaker method (tube
/// AHG only) than the one the antibody reacts by in this specimen (PEG, gel or solid phase), or when
/// the cell was not tested in the only phase where the antibody reacts here (for example IS/RT for
/// a cold antibody). Reduced cells still count, but cannot make the exclusion firm. No rule marks a
/// cell Invalid today; an Invalid cell would be listed in <see cref="RuleoutEvaluation.InvalidCells"/>
/// and not counted (kept for the rule-out reconsideration work).</item>
/// <item><b>Strength (#3).</b> Every evaluation gets a <see cref="RuleoutStrength"/>: Excluded when at
/// least max(required, <see cref="LabSettings.RuleoutExcludedCellCount"/>) distinct good-quality
/// full-expression donor cells are nonreactive; ProbablyExcluded when the criterion is met otherwise
/// (heterozygous or variable-expression cells, reduced quality, or too few cells); NotExcluded when it
/// is not met. <see cref="AnalysisContext.RuleoutStrengths"/> holds it for later stages.</item>
/// <item><b>Same donor once (#4).</b> The count is of distinct donor cells (<see cref="DonorIdentity"/>):
/// the same cell nonreactive in an untreated and an enzyme run is one rule-out, not two.</item>
/// </list>
/// </remarks>
public sealed class RuleoutStage : IAnalysisStage
{
    public string Name => "RuleOut";

    public string Execute(AnalysisContext context)
    {
        context.WeakReactivity = WeakReactivityDetector.Assess(context);
        context.GatedRuleouts = CollectGates(context);
        context.DetailedRuleouts = GetDetailedRuleouts(context, out var dosageExcluded, out var invalid);
        context.DosageExcluded = dosageExcluded;
        context.ObservedRuleouts = context.DetailedRuleouts.ToDictionary(
            kv => kv.Key,
            kv => kv.Value.Where(d => d.Quality != RuleoutQuality.Invalid).Select(d => d.DonorKey).Distinct(StringComparer.Ordinal).Count(),
            StringComparer.Ordinal);
        foreach (var key in context.ObservedRuleouts.Where(kv => kv.Value == 0).Select(kv => kv.Key).ToList())
            context.ObservedRuleouts.Remove(key);
        context.RuleoutEvaluations = BuildRuleoutEvaluations(context, invalid);
        context.RuledOut = context.RuleoutEvaluations
            .Where(e => e.MeetsCriteria)
            .ToDictionary(e => e.Antibody, e => e.ObservedCount);
        context.RuleoutStrengths = context.RuleoutEvaluations
            .ToDictionary(e => e.Antibody, e => RuleoutStrengthText.Of(e), StringComparer.Ordinal);
        var probably = context.RuleoutStrengths.Count(kv => kv.Value == RuleoutStrength.ProbablyExcluded);
        return $"{context.RuleoutEvaluations.Count} evaluated, {context.RuledOut.Count} ruled out ({probably} only probably), " +
               $"{context.GatedRuleouts.Count} gated, {context.DosageExcluded.Count} with dosage-excluded cells" +
               (context.WeakReactivity?.IsWeak == true ? ", weak batch" : "");
    }

    /// <summary>The prewarm, serum-treatment and antigen-destroying gates, one message per antibody and cause.</summary>
    private static List<GatedRuleout> CollectGates(AnalysisContext context)
    {
        var gatedRuleouts = new List<GatedRuleout>();
        var gatedSeen = new HashSet<string>(StringComparer.Ordinal); // prevent duplicate gate messages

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
                        if (gatedSeen.Add($"{antibody}|prewarm"))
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
                        if (gatedSeen.Add($"{antibody}|serum|{ctx.Run.SerumTreatment}"))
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
                        if (gatedSeen.Add($"{antibody}|{ctx.Run.CellTreatment}"))
                            gatedRuleouts.Add(new GatedRuleout
                            {
                                Antibody = antibody,
                                Antigen = ag,
                                CellTreatmentLabel =
                                    AntigenTreatmentEffects.GetDisplayName(ctx.Run.CellTreatment),
                                Reason = $"{ag} is destroyed by {ctx.Run.CellTreatment}; " +
                                         "negative reactions cannot rule out this antibody.",
                            });
                    }
                }
            }
        }
        return gatedRuleouts;
    }

    /// <summary>
    /// Every nonreactive antigen-positive cell that is not gated, with its donor, zygosity and
    /// quality: the qualifying ones (returned), the ones left out for dosage, and the qualifying ones
    /// whose result is invalid (failed check cell; also in the returned lists, marked Invalid).
    /// </summary>
    private static Dictionary<string, List<RuleoutDetail>> GetDetailedRuleouts(
        AnalysisContext context, out Dictionary<string, List<RuleoutDetail>> dosageExcluded,
        out Dictionary<string, List<RuleoutDetail>> invalid)
    {
        var result = new Dictionary<string, List<RuleoutDetail>>(StringComparer.Ordinal);
        // Nonreactive antigen-positive cells left out only because of dosage: heterozygous, or
        // zygosity unknown (antithetical antigen not typed), where heterozygous cells are not allowed.
        dosageExcluded = new Dictionary<string, List<RuleoutDetail>>(StringComparer.Ordinal);
        invalid = new Dictionary<string, List<RuleoutDetail>>(StringComparer.Ordinal);
        var weak = context.WeakReactivity?.IsWeak == true;
        var behaviour = new Dictionary<string, AntibodyPhaseBehaviour>(StringComparer.Ordinal);

        foreach (var (runId, runReactions) in context.ScoringByRun)
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
            var panelName = context.PanelName(ctx.Run.PanelId);
            var cellDict = context.CellsByNumber(ctx.Run.PanelId);
            var expired = ExpiredOnRunDate(context, ctx);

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
                    if (AnalysisRules.SerumRemovesAntibody(ctx, antibody)) continue;
                    if (ctx.PrewarmRemoves(antibody)) continue;
                    if (!ctx.CanContributeRuleout(ag, cell)) continue;
                    var isHomo = cell.IsHomozygousFor(ag);
                    var qualifies = AnalysisRules.CanRuleOut(ag, cell, context.Rules)
                                    // In a weak batch a heterozygous cell may be just negative (round 3 #9).
                                    && !(weak && AntigenExpression.HasDosage(ag) && !isHomo);
                    var target = qualifies ? result : dosageExcluded;

                    var antithetical = AntigenConstants.AntitheticalPairs
                        .TryGetValue(ag, out var at) ? at : null;
                    var antitheticalTyped = antithetical != null && cell.HasTypedAntigen(antithetical);
                    var antitheticalVal = antitheticalTyped ? cell.GetAntigen(antithetical!)
                        : antithetical != null && cell.Zygosity(ag) == CellZygosity.Heterozygous ? "+" : null;

                    var detail = new RuleoutDetail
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
                        DonorKey = context.DonorKey(ctx.Run.PanelId, cell),
                        FullExpression = AntigenExpression.IsFullExpression(cell, ag)
                                         && ctx.GetAntigenEffect(ag) != AntigenEffect.Weakened,
                    };
                    if (!behaviour.TryGetValue(antibody, out var b))
                    {
                        b = AntibodyPhaseBehaviour.Observe(context, ag, antibody);
                        behaviour[antibody] = b;
                    }
                    AssessQuality(detail, ctx, rxn, expired, b);

                    if (!target.ContainsKey(antibody)) target[antibody] = new();
                    target[antibody].Add(detail);
                    if (qualifies && detail.Quality == RuleoutQuality.Invalid)
                    {
                        if (!invalid.ContainsKey(antibody)) invalid[antibody] = new();
                        invalid[antibody].Add(detail);
                    }
                }
            }
        }
        // Invalid cells are reported on the evaluation, not as rule-out cells.
        foreach (var (antibody, cells) in invalid)
        {
            result[antibody].RemoveAll(d => d.Quality == RuleoutQuality.Invalid);
            if (result[antibody].Count == 0) result.Remove(antibody);
        }
        return result;
    }

    /// <summary>The reason text when the run's panel was past its expiry date on the day the run was created; null otherwise.</summary>
    private static string? ExpiredOnRunDate(AnalysisContext context, RunContext ctx)
    {
        var panel = context.PanelInfo(ctx.Run.PanelId);
        if (panel == null || string.IsNullOrWhiteSpace(panel.ExpirationDate)) return null;
        var created = ctx.Run.CreatedDate;
        if (string.IsNullOrEmpty(created) || created.Length < 10 || !DateTime.TryParseExact(created[..10], "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var runDate))
            return null;
        return ExpirationStatus.IsExpired(panel.ExpirationDate, runDate)
            ? $"the reagent cells (expiry {panel.ExpirationDate.Trim()}) were past their expiry date when this run was tested ({created[..10]})"
            : null;
    }

    /// <summary>Sets the quality and its reasons for one rule-out cell (see the class remarks).</summary>
    internal static void AssessQuality(RuleoutDetail detail, RunContext ctx, Reaction rxn, string? expired, AntibodyPhaseBehaviour behaviour)
    {
        detail.QualityReasons.Clear();
        // A failed check cell makes the AHG negative uncontrolled. The cell still counts (the lab's
        // existing practice: it rules out and is flagged), but it can never make the exclusion firm.
        if (ReactionGrade.IsNegative(rxn.AHG) && ReactionGrade.IsNegative(rxn.CC))
            detail.QualityReasons.Add("the check cell did not react, so the AHG negative is not controlled; repeat the test");
        if (expired != null)
            detail.QualityReasons.Add(expired);
        if (behaviour.EnhancedOnly && !TestedByEnhancedMethod(ctx, rxn))
            detail.QualityReasons.Add(
                $"this run was read by tube AHG only, a weaker method than the {behaviour.EnhancedPhases} in which {behaviour.Antibody} reacts in this specimen");
        if (behaviour.ColdOnly && !TestedCold(ctx, rxn))
            detail.QualityReasons.Add(
                $"the cell was not tested at IS/RT, the only phase in which {behaviour.Antibody} reacts in this specimen");
        detail.Quality = detail.QualityReasons.Count > 0 ? RuleoutQuality.Reduced : RuleoutQuality.Good;
    }

    /// <summary>True when the reaction was read by an interpretable PEG, gel or solid-phase phase (shared with <see cref="OrdinalLikelihood"/>).</summary>
    internal static bool TestedByEnhancedMethod(RunContext ctx, Reaction rxn) =>
        rxn.ExtraPhases.Any(kv => AntibodyPhaseBehaviour.IsEnhancedPhase(kv.Key) && ctx.IsPhaseInterpretable(kv.Key)
                                  && !ReactionGrade.IsNotTested(kv.Value));

    private static bool TestedCold(RunContext ctx, Reaction rxn) =>
        (ctx.IsPhaseInterpretable("IS") && !ReactionGrade.IsNotTested(rxn.IS)) ||
        rxn.ExtraPhases.Any(kv => string.Equals(kv.Key, "RT", StringComparison.OrdinalIgnoreCase)
                                  && ctx.IsPhaseInterpretable(kv.Key) && !ReactionGrade.IsNotTested(kv.Value));

    private static List<RuleoutEvaluation> BuildRuleoutEvaluations(
        AnalysisContext context, Dictionary<string, List<RuleoutDetail>> invalid)
    {
        var observed = context.ObservedRuleouts;
        var dosageExcluded = context.DosageExcluded;
        var rules = context.Rules;
        var labDefault = context.Settings.DefaultMinRuleoutCount;
        var excludedCount = Math.Clamp(context.Settings.RuleoutExcludedCellCount, 1, 5);
        var weak = context.WeakReactivity?.IsWeak == true;
        var conflicts = CollectConflictingReactiveCells(context);
        var list = new List<RuleoutEvaluation>();

        // Antibodies with no qualifying cell but dosage-excluded or invalid ones still get an
        // evaluation, so the reason they are not ruled out is stated rather than silent.
        var all = observed.Keys.Union(dosageExcluded.Keys, StringComparer.Ordinal).Union(invalid.Keys, StringComparer.Ordinal)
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
            var donors = cells.GroupBy(c => c.DonorKey, StringComparer.Ordinal).ToList();

            var evaluation = new RuleoutEvaluation
            {
                Antibody = antibody,
                Antigen = antigen,
                ObservedCount = count,
                RequiredCount = required,
                HomozygousCount = donors.Count(g => g.Any(c => c.IsHomozygous)),
                HeterozygousCount = donors.Count(g => !g.Any(c => c.IsHomozygous)),
                HeterozygousAllowed = RuleoutPolicy.HeterozygousAllowed(antigen, rules) && !weak,
                MeetsCriteria = count >= required,
                PolicySource = rule != null ? "antibody rule" : "lab default",
                Cells = cells,
                DosageExcludedCells = dosageExcluded.TryGetValue(antibody, out var excluded) ? excluded : new List<RuleoutDetail>(),
                ConflictingReactiveCells = conflicting ?? new List<ReactiveConflictCell>(),
                InvalidCells = invalid.TryGetValue(antibody, out var bad) ? bad : new List<RuleoutDetail>(),
                StrongCellCount = donors.Count(g => g.Any(c => c.Quality == RuleoutQuality.Good && c.FullExpression)),
            };
            evaluation.Explanation = RuleoutPolicy.FormatExplanation(evaluation);
            (evaluation.Strength, evaluation.StrengthReason) = Grade(evaluation, Math.Max(required, excludedCount), weak);
            if (evaluation.MeetsCriteria && evaluation.Strength == RuleoutStrength.ProbablyExcluded)
                evaluation.Explanation += $" Probably excluded only: {evaluation.StrengthReason}";
            else if (!evaluation.MeetsCriteria && evaluation.InvalidCells.Count > 0)
                evaluation.Explanation += $" Not counted: {RuleoutPolicy.FormatCellList(evaluation.InvalidCells)}, check cell did not react (invalid negative); repeat the test.";
            if (weak && RuleoutPolicy.HeterozygousAllowed(antigen, rules) && evaluation.DosageExcludedCells.Count > 0)
                evaluation.Explanation += " Weak reactivity in this panel: heterozygous cells are not counted, although a rule allows them.";
            list.Add(evaluation);
        }

        return list;
    }

    /// <summary>The rule-out strength and its reason (see the class remarks).</summary>
    internal static (RuleoutStrength, string) Grade(RuleoutEvaluation e, int excludedNeeds, bool weak)
    {
        if (!e.MeetsCriteria)
            return (RuleoutStrength.NotExcluded,
                $"{e.ObservedCount} of {e.RequiredCount} qualifying nonreactive cell(s); not excluded.");
        if (e.StrongCellCount >= excludedNeeds)
            return (RuleoutStrength.Excluded,
                $"{e.StrongCellCount} good-quality full-expression nonreactive donor cell(s) (excluded needs {excludedNeeds}).");
        var why = new List<string>();
        var reduced = e.Cells.Where(c => c.Quality == RuleoutQuality.Reduced).SelectMany(c => c.QualityReasons).Distinct(StringComparer.Ordinal).ToList();
        var partial = e.Cells.Where(c => !c.FullExpression).ToList();
        if (partial.Count > 0)
            why.Add(AntigenExpression.IsVariable(e.Antigen)
                ? $"{e.Antigen} is of variable expression, so a nonreactive {e.Antigen}+ cell is a weak rule-out"
                : $"{partial.Select(c => c.DonorKey).Distinct(StringComparer.Ordinal).Count()} counted cell(s) are heterozygous or of reduced expression");
        if (reduced.Count > 0)
            why.Add(string.Join("; ", reduced.Take(3)));
        why.Add($"only {e.StrongCellCount} good-quality full-expression cell(s), and excluded needs {excludedNeeds}");
        if (weak) why.Add("the panel's reactions are weak overall");
        return (RuleoutStrength.ProbablyExcluded, string.Join("; ", why) + ". Consider a homozygous or freshly tested antigen-positive cell.");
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

/// <summary>
/// Where an antibody reacts in this specimen (round 3 #2): the phases of its reactive
/// antigen-positive cells. Used to judge whether a rule-out cell was tested where the antibody
/// would show: an antibody seen only at IS/RT, or only by PEG, gel or solid phase.
/// </summary>
public sealed class AntibodyPhaseBehaviour
{
    public string Antibody { get; init; } = string.Empty;
    /// <summary>Reactive antigen-positive cells react only at IS/RT, never at 37 °C or AHG.</summary>
    public bool ColdOnly { get; init; }
    /// <summary>Reactive antigen-positive cells react by an enhanced method (PEG, gel, solid phase) and never in tube AHG.</summary>
    public bool EnhancedOnly { get; init; }
    /// <summary>The enhanced phases seen, for the reason text ("PEG", "Gel").</summary>
    public string EnhancedPhases { get; init; } = string.Empty;

    /// <summary>PEG, gel and solid phase are more sensitive than a saline or LISS tube AHG.</summary>
    public static bool IsEnhancedPhase(string phase) =>
        phase.Equals("PEG", StringComparison.OrdinalIgnoreCase) || phase.Equals("Gel", StringComparison.OrdinalIgnoreCase) ||
        phase.Equals("Solid", StringComparison.OrdinalIgnoreCase);

    public static AntibodyPhaseBehaviour Observe(AnalysisContext context, string antigen, string antibody)
    {
        bool cold = false, warm = false, enhanced = false, tubeAhg = false;
        var enhancedNames = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (runId, reactions) in context.ByRun)
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
            if (!ctx.TypesAntigen(antigen)) continue;
            if (context.PanreactiveUntreatedRunIds.Contains(runId)) continue;
            if (ctx.PrewarmRemoves(antibody) || AnalysisRules.SerumRemovesAntibody(ctx, antibody)) continue;
            var cells = context.CellsByNumber(ctx.Run.PanelId);
            foreach (var rxn in reactions)
            {
                if (rxn.CellNumber == "AC" || !cells.TryGetValue(rxn.CellNumber, out var cell)) continue;
                if (!ctx.IsAntigenPresent(cell, antigen) || !ctx.IsPositive(rxn)) continue;
                if (ctx.IsPhaseInterpretable("IS") && ReactionGrade.IsPositive(rxn.IS)) cold = true;
                if (ctx.IsPhaseInterpretable("C37") && ReactionGrade.IsPositive(rxn.C37)) warm = true;
                if (ctx.IsPhaseInterpretable("AHG") && ReactionGrade.IsPositive(rxn.AHG)) { warm = true; tubeAhg = true; }
                foreach (var (phase, value) in rxn.ExtraPhases)
                {
                    if (ExtraPhaseParser.IsDilution(phase) || !ctx.IsPhaseInterpretable(phase) || !ReactionGrade.IsPositive(value)) continue;
                    if (string.Equals(phase, "RT", StringComparison.OrdinalIgnoreCase)) cold = true;
                    else
                    {
                        warm = true;
                        if (IsEnhancedPhase(phase)) { enhanced = true; enhancedNames.Add(phase); }
                        else if (ExtraPhaseParser.IsIatLike(phase)) tubeAhg = true;
                    }
                }
            }
        }
        return new AntibodyPhaseBehaviour
        {
            Antibody = antibody,
            ColdOnly = cold && !warm,
            EnhancedOnly = enhanced && !tubeAhg,
            EnhancedPhases = string.Join("/", enhancedNames),
        };
    }
}
