using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 9. The cell counts alone (Ag+ reactive, Ag- nonreactive) are not enough for the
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
/// <para>Round 3 #17, combination-aware: for a member of the multiple-antibody solver's set, a reactive
/// antigen-negative cell that carries the antigen of another member is unavailable (it reacts because of
/// that antibody), not evidence against this one: it is left out of the Fisher table and counted in
/// <see cref="SuspectedStatistics.UnavailableNegativeCount"/>. The N + N counts are unchanged (only
/// nonreactive antigen-negative cells count). A possibly masked antibody (#10) never meets the rule here:
/// it has not been shown on cells without the other antibodies' antigens. For every antibody short of the
/// rule the stage records the cells still needed for it alone (antigen-negative cells must also lack the
/// other members' antigens, or they will react), which the selected-cell recommender reads.</para>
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
        var solution = context.AntibodySolution;
        var members = solution is { Applied: true }
            ? solution.Antibodies.Where(a => !solution.RuledOutMembers.Contains(a)).Select(a => a[5..]).ToList()
            : new List<string>();
        var tables = new Dictionary<string, (List<string> Co, int ReactivePos, int ReactiveNeg, int NonreactivePos)>(StringComparer.Ordinal);
        foreach (var (antibody, st) in stats)
        {
            var ag = antibody.StartsWith("anti-", StringComparison.Ordinal) ? antibody[5..] : antibody;
            if (!AntigenConstants.IsKnown(ag)) continue;
            st.ConflictingCells.Clear();
            // Co-antibodies whose reactions on this antibody's antigen-negative cells are unavailable (#17).
            var co = members.Contains(ag) ? members.Where(m => m != ag).ToList()
                : st.MaskedBy.Select(m => m.StartsWith("anti-", StringComparison.Ordinal) ? m[5..] : m).ToList();
            var unavailable = new HashSet<string>(StringComparer.Ordinal);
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
                        if (ctx.IsPositive(rxn) && !present
                            && co.Any(x => ctx.TypesAntigen(x) && cell.HasTypedAntigen(x) && ctx.IsAntigenPresent(cell, x)))
                            unavailable.Add(donor);
                        else if (ctx.IsPositive(rxn)) (present ? reactivePos : reactiveNeg).Add(donor);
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
            unavailable.ExceptWith(reactiveNeg);
            nonreactiveNeg.ExceptWith(unavailable);
            st.UnavailableNegativeCount = unavailable.Count;
            double? p = reactivePos.Count > 0
                ? Math.Round(AnalysisRules.FisherExactOneSided(reactivePos.Count, reactiveNeg.Count, nonreactivePos.Count, nonreactiveNeg.Count), 4)
                : null;
            st.IdentificationPValue = p;
            st.RuleMode = mode;
            var metBy = AnalysisRules.IdentificationRuleMetBy(context.Settings,
                st.PositiveAgPositiveCount, st.NegativeAgNegativeCount, p);
            st.MeetsIdentificationRule = metBy.Length > 0 && st.ConflictingCells.Count == 0 && st.MaskedBy.Count == 0;
            st.RuleMetBy = st.MeetsIdentificationRule ? metBy : string.Empty;
            st.NotSeparatelyDemonstratedBy = new List<string>();
            st.NotSeparatelyDemonstratedCells = 0;
            RecordCellsStillNeeded(context.Settings, ag, st, co, reactivePos.Count, reactiveNeg.Count, nonreactivePos.Count);
            tables[antibody] = (co, reactivePos.Count, reactiveNeg.Count, nonreactivePos.Count);
        }
        var setAll = solution is { Applied: true }
            ? solution.Antibodies.Select(a => a[5..]).ToList()
            : new List<string>();
        ApplySeparateDemonstration(context, members, setAll, cellsByPanel, tables);
    }

    /// <summary>
    /// Clinical safety (round 3): an antibody that meets the rule only on cells other antibodies explain is
    /// "not separately demonstrated" and does not meet the rule. It applies when (1) every reactive cell
    /// carrying its antigen, where it can be read, also carries an explaining antibody's antigen, and (2) at
    /// least one cell carrying its antigen and none of the explainers' antigens was tested, and none of those
    /// reacted. Its own cells are then all negative, and its reactive cells count for the explainers, not for
    /// it. The explainers of an antibody outside the multiple-antibody solver's set are the set's members on its
    /// reactive cells. For a member of the set, or without a solved set (then the other suspected antibodies
    /// whose cell counts meet the rule), an explainer must also react on cells of its own without this antigen,
    /// so two antibodies cannot explain each other away. A cell's antigen counts as unknown (neither explaining
    /// nor own) when a variable-expression antigen is only read as destroyed by the run's treatment (Lewis on
    /// ficin), and as absent on a run that removes that explaining antibody (prewarm, adsorption). A masked
    /// antibody, with no cell of its own tested, is left to the masking check. Nothing here rules an antibody
    /// out or changes a score.
    /// <para>Round 3 follow-up (B10 review): the explainers of an antibody outside the solver's set include the
    /// set's ruled-out members (<see cref="AntibodySetSolution.RuledOutMembers"/>), the best fit of the panel; they
    /// still never meet the rule themselves here. For two kinds of passenger outside the set, condition (2) is not
    /// needed, and with every reactive cell explained by the set it is not separately demonstrated even when none
    /// of its own cells was tested (0 cells): a compound Rh antigen whose component is an explainer (anti-f beside
    /// anti-c or anti-e: an f+ c- cell does not exist), and a variable-expression antigen (Lewis, P1, Xga) reacting
    /// only where a set member explains the reaction. Other antibodies keep both conditions: anti-E beside anti-c,
    /// or anti-C beside anti-e, with no E+ c- or C+ e- cell tested, looks the same whether it is present or absent,
    /// and is left to the masking check and the cells still needed.</para>
    /// </summary>
    private static void ApplySeparateDemonstration(AnalysisContext context, List<string> members, List<string> setAll,
        Dictionary<int, Dictionary<string, PanelCell>> cellsByPanel,
        Dictionary<string, (List<string> Co, int ReactivePos, int ReactiveNeg, int NonreactivePos)> tables)
    {
        var stats = context.SuspectedStatistics;
        var countsMet = stats.Where(s => s.Key.StartsWith("anti-", StringComparison.Ordinal) && AnalysisRules.IdentificationRuleMetBy(context.Settings,
                s.Value.PositiveAgPositiveCount, s.Value.NegativeAgNegativeCount, s.Value.IdentificationPValue).Length > 0)
            .Select(s => s.Key[5..]).ToList();
        var pool = members.Count > 0 ? members : countsMet;
        var flagged = new List<(string Antibody, List<string> By, int Cells)>();
        foreach (var (antibody, st) in stats)
        {
            if (!st.MeetsIdentificationRule || !tables.ContainsKey(antibody)) continue;
            var ag = antibody[5..];
            bool outsideSet = setAll.Count > 0 && !setAll.Contains(ag);
            var candidates = (outsideSet ? setAll : pool)
                .Where(y => !string.Equals(y, ag, StringComparison.Ordinal) && AntigenConstants.IsKnown(y)).ToList();
            if (candidates.Count == 0) continue;
            var cells = Observations(context, cellsByPanel, antibody, candidates);
            var reactive = cells.Where(c => c.Reactive && c.Has(ag) == true).ToList();
            var explainers = outsideSet
                ? candidates.Where(y => reactive.Any(c => c.Has(y) == true)).ToList()
                : candidates.Where(y => cells.Any(c => c.Reactive && c.Has(y) == true && c.Has(ag) == false)).ToList();
            if (explainers.Count == 0) continue;
            // (1) Every readable reactive cell with the antigen carries an explainer's antigen, and at least one does.
            bool Explained(CellObservation c) => explainers.Any(y => c.Has(y) == true);
            bool Unknown(CellObservation c) => explainers.Any(y => c.Has(y) == null);
            if (!reactive.Any(Explained) || reactive.Any(c => !Explained(c) && !Unknown(c))) continue;
            // (2) Its own cells (antigen-positive, every explainer antigen absent) were tested and none reacted.
            var own = cells.Where(c => c.Has(ag) == true && explainers.All(y => c.Has(y) == false)).ToList();
            if (own.Any(c => c.Reactive)) continue;
            var nonreactive = own.Where(c => c.Nonreactive).Select(c => c.Donor).Distinct(StringComparer.Ordinal).Count();
            if (nonreactive == 0 && !(outsideSet && OwnCellNotNeeded(ag, explainers))) continue;
            var by = explainers.Where(y => reactive.Any(c => c.Has(y) == true)).ToList();
            flagged.Add((antibody, by, nonreactive));
        }
        foreach (var (antibody, by, count) in flagged)
        {
            var st = stats[antibody];
            st.MeetsIdentificationRule = false;
            st.RuleMetBy = string.Empty;
            st.NotSeparatelyDemonstratedBy = by.Select(y => "anti-" + y).ToList();
            st.NotSeparatelyDemonstratedCells = count;
            var t = tables[antibody];
            var co = t.Co.Union(by, StringComparer.Ordinal).ToList();
            RecordCellsStillNeeded(context.Settings, antibody[5..], st, co, t.ReactivePos, t.ReactiveNeg, t.NonreactivePos);
        }
    }

    /// <summary>
    /// True when a passenger outside the set is not separately demonstrated without any own cell tested: a compound
    /// Rh antigen with a component among the explainers, or a variable-expression antigen.
    /// </summary>
    private static bool OwnCellNotNeeded(string ag, List<string> explainers) =>
        AntigenExpression.IsVariable(ag)
        || (CompoundRhAntigens.Components.TryGetValue(ag, out var parts) && parts.Any(p => explainers.Contains(p, StringComparer.Ordinal)));

    /// <summary>One tested cell for the separate-demonstration check: reactive or not, and which antigens it carries.</summary>
    private sealed record CellObservation(string Donor, bool Reactive, bool Nonreactive, Func<string, bool?> Has);

    /// <summary>
    /// The cells of the runs that score <paramref name="antibody"/> (typed for its antigen, antigen intact, run not
    /// set aside for it), with the antigen state per run: true present, false absent, null unknown (not typed, or a
    /// variable-expression antigen the treatment is only taken to destroy). The antigen of an explaining antibody
    /// that the run removes (prewarm, adsorption) reads as absent: that antibody cannot react there.
    /// </summary>
    private static List<CellObservation> Observations(AnalysisContext context,
        Dictionary<int, Dictionary<string, PanelCell>> cellsByPanel, string antibody, List<string> explainers)
    {
        var ag = antibody[5..];
        var list = new List<CellObservation>();
        foreach (var (runId, reactions) in context.ScoringByRun)
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
            if (!ctx.TypesAntigen(ag) || context.ExcludedFromOrdinaryScores(ctx, antibody)) continue;
            if (AntigenTreatmentEffects.GetCellEffect(ctx.Run.CellTreatment, ag) == AntigenEffect.Destroyed) continue;
            var run = ctx;
            var removed = new HashSet<string>(explainers.Where(y => context.ExcludedFromOrdinaryScores(run, "anti-" + y)), StringComparer.Ordinal);
            var panelCells = cellsByPanel[ctx.Run.PanelId];
            foreach (var rxn in reactions)
            {
                if (rxn.CellNumber == "AC") continue;
                if (!panelCells.TryGetValue(rxn.CellNumber, out var cell) || !cell.HasTypedAntigen(ag)) continue;
                bool positive = ctx.IsPositive(rxn), negative = ctx.IsNegative(rxn);
                if (!positive && !negative) continue;
                list.Add(new CellObservation(context.DonorKey(ctx.Run.PanelId, cell), positive, negative, x =>
                {
                    if (!run.TypesAntigen(x) || !cell.HasTypedAntigen(x)) return null;
                    if (removed.Contains(x)) return false;
                    if (AntigenExpression.IsVariable(x) && run.GetAntigenEffect(x) == AntigenEffect.Destroyed)
                        return cell.IsAntigenPositive(x) ? null : false;
                    return run.IsAntigenPresent(cell, x);
                }));
            }
        }
        return list;
    }

    /// <summary>
    /// The cells still needed for one antibody alone (#17): how many more reactive antigen-positive and
    /// nonreactive antigen-negative cells the lab's rule needs, the antigen-negative ones also negative for
    /// the co-antibodies' antigens (otherwise they react). A masked antibody needs antigen-positive cells
    /// without the co-antibodies' antigens. For the Fisher rule the counts are the fewest added cells that
    /// bring p to 0.05 or below; with "Either" the smaller of the two routes.
    /// </summary>
    internal static void RecordCellsStillNeeded(LabSettings settings, string ag, SuspectedStatistics st,
        List<string> co, int reactivePositive, int reactiveNegative, int nonreactivePositive)
    {
        st.AvoidAntigens = co.ToList();
        st.NeedPositiveCells = 0;
        st.NeedNegativeCells = 0;
        st.CellsStillNeeded = string.Empty;
        if (st.MeetsIdentificationRule) return;
        int n = AnalysisRules.IdentificationCellCount(settings);
        var mode = AnalysisRules.IdentificationRuleMode(settings);
        // A masked or not separately demonstrated antibody has no reactive cell of its own yet.
        bool masked = st.MaskedBy.Count > 0 || st.NotSeparatelyDemonstratedBy is { Count: > 0 };
        int pos = masked ? 0 : st.PositiveAgPositiveCount;
        int neg = st.NegativeAgNegativeCount;
        var cells = (Pos: Math.Max(0, n - pos), Neg: Math.Max(0, n - neg));
        (int Pos, int Neg)? fisher = FisherNeeds(masked ? 0 : reactivePositive, reactiveNegative, nonreactivePositive, neg);
        var need = mode switch
        {
            LabSettings.RuleModeFisher => fisher ?? cells,
            LabSettings.RuleModeEither => fisher is { } f && f.Pos + f.Neg < cells.Pos + cells.Neg ? f : cells,
            _ => cells,
        };
        st.NeedPositiveCells = need.Pos;
        st.NeedNegativeCells = need.Neg;
        var parts = new List<string>();
        var without = co.Count > 0 ? string.Join(" ", co.Select(x => x + "-")) : string.Empty;
        if (need.Pos > 0)
            parts.Add($"{need.Pos} more reactive {ag}+ cell(s)" + (co.Count > 0 ? $", {without}" : string.Empty));
        if (need.Neg > 0)
            parts.Add($"{need.Neg} more nonreactive {ag}- cell(s)" + (co.Count > 0 ? $", also {without}" : string.Empty));
        if (parts.Count == 0 && st.ConflictingCells.Count > 0)
            parts.Add($"a repeat of the nonreactive {ag}+ cell(s), or more homozygous {ag}+ cells");
        if (parts.Count == 0) return;
        var rule = mode == LabSettings.RuleModeFisher ? "Fisher p ≤ 0.05"
            : mode == LabSettings.RuleModeEither ? $"the lab's {n} + {n} rule or Fisher p ≤ 0.05"
            : $"the lab's {n} + {n} rule";
        st.CellsStillNeeded = $"For {rule}: " + string.Join("; ", parts) + "." +
            (masked ? $" Every reactive {ag}+ cell so far also carries {string.Join("/", co)}, so none counts yet." : string.Empty) +
            (st.UnavailableNegativeCount > 0
                ? $" {st.UnavailableNegativeCount} {ag}- cell(s) react because of {string.Join("/", co.Select(x => "anti-" + x))} and count as unavailable, not against it."
                : string.Empty);
    }

    /// <summary>
    /// The fewest added cells (reactive antigen-positive, then nonreactive antigen-negative) that bring the
    /// one-sided Fisher p to <see cref="AnalysisRules.FisherRuleMaxP"/> with at least
    /// <see cref="AnalysisRules.FisherRuleMinPositiveCells"/> reactive antigen-positive cells; null beyond 10 cells.
    /// </summary>
    private static (int Pos, int Neg)? FisherNeeds(int reactivePositive, int reactiveNegative, int nonreactivePositive, int nonreactiveNegative)
    {
        for (int total = 0; total <= 10; total++)
        {
            for (int addPos = 0; addPos <= total; addPos++)
            {
                int addNeg = total - addPos;
                int a = reactivePositive + addPos;
                if (a < AnalysisRules.FisherRuleMinPositiveCells || nonreactiveNegative + addNeg < 1) continue;
                var p = AnalysisRules.FisherExactOneSided(a, reactiveNegative, nonreactivePositive, nonreactiveNegative + addNeg);
                if (p <= AnalysisRules.FisherRuleMaxP) return (addPos, addNeg);
            }
        }
        return null;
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
