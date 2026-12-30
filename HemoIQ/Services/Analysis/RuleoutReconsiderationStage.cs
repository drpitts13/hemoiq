using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 10 (round 3 #1). Rule-out reconsideration, after the multiple-antibody solver and the
/// identification rule. For every ruled-out antibody it computes the grade-aware likelihood ratio
/// (<see cref="OrdinalLikelihood"/>) on the cells the solver's best set (<see cref="AnalysisContext.AntibodySolution"/>)
/// does not explain: cells carrying none of the set's antigens. With no solution (reactive autocontrol,
/// too few nonreactive cells) the set is the suspected antibodies that are not ruled out. The ratio uses
/// the panel's dosage rates and signature (#6, #7), enzyme enhancement (#8), each donor once (#4), and
/// reads a rule-out cell of reduced quality (#2) as weaker.
/// </summary>
/// <remarks>
/// <para>When the ratio reaches the lab's threshold (<see cref="LabSettings.ReconsiderationLikelihoodRatio"/>;
/// ten times higher, <see cref="ExcludedThresholdMultiplier"/>, when the rule-out strength is Excluded,
/// round 3 #3) and at least <see cref="MinReactiveAntigenPositive"/> reactive antigen-positive cells remain
/// among those cells, the antibody is marked "ruled out, but evidence suggests a false-negative rule-out".
/// It is never reconsidered when an enzyme-treated full-expression cell of an antigen the enzyme enhances
/// is nonreactive (a stronger rule-out, #8).</para>
/// <para>A reconsidered antibody stays in <see cref="AnalysisContext.RuledOut"/> (the lab's rule-out is
/// unchanged), returns to the suspected list ranked below every antibody that is not ruled out, never meets
/// the identification rule on this alone, and carries the reason and a retest recommendation (which
/// rule-out cell, and how). The later stages that skip ruled-out antibodies (pattern matching, selected
/// cells, the residual search through <see cref="AnalysisContext.SkipsAsRuledOut"/>) treat it as a suspect.
/// This replaces the single hard-coded gate the candidate score had before round 3 (combined &gt; 0.95, no
/// reactive antigen-negative cell, at most 2 rule-outs, at least 3 reactive cells).</para>
/// </remarks>
public sealed class RuleoutReconsiderationStage : IAnalysisStage
{
    /// <summary>Multiplier on the lab's ratio threshold when the rule-out strength is Excluded (homozygous, good-quality cells).</summary>
    public const double ExcludedThresholdMultiplier = 10;
    /// <summary>Reactive antigen-positive cells (weighted donors) needed among the unexplained cells.</summary>
    public const double MinReactiveAntigenPositive = 2;
    /// <summary>How far below the lowest suspect that is not ruled out a reconsidered rule-out is ranked.</summary>
    public const double RankGap = 0.005;

    public string Name => "RuleoutReconsideration";

    public string Execute(AnalysisContext context)
    {
        context.ReconsideredRuleouts.Clear();
        var threshold = context.Settings.ReconsiderationLikelihoodRatio;
        if (threshold <= 0) return "off (lab setting)";
        if (context.RuledOut.Count == 0) return "nothing ruled out";

        var set = ExplainingSet(context);
        var considered = 0;
        foreach (var antibody in context.RuledOut.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList())
        {
            var antigen = antibody.StartsWith("anti-", StringComparison.Ordinal) ? antibody[5..] : antibody;
            if (!AntigenConstants.IsKnown(antigen)) continue;
            considered++;
            var found = Reconsider(context, antibody, antigen, set.Where(a => a != antibody).ToList(), threshold);
            if (found != null) context.ReconsideredRuleouts[antibody] = found;
        }
        Apply(context);
        return context.ReconsideredRuleouts.Count == 0
            ? $"{considered} rule-out(s) reconsidered on the cells {(set.Count == 0 ? "of the panel" : string.Join(" + ", set) + " leaves unexplained")}; none questioned"
            : $"evidence suggests a false-negative rule-out for {string.Join(", ", context.ReconsideredRuleouts.Keys)}";
    }

    /// <summary>The solver's best set, or the suspected antibodies that are not ruled out when there is none.</summary>
    public static List<string> ExplainingSet(AnalysisContext context) =>
        context.AntibodySolution?.Antibodies.ToList()
        ?? context.Suspected.Keys.Where(a => !context.RuledOut.ContainsKey(a)).OrderBy(a => a, StringComparer.Ordinal).ToList();

    private static ReconsideredRuleout? Reconsider(AnalysisContext context, string antibody, string antigen, List<string> others, double threshold)
    {
        var otherAntigens = others.Where(o => o.StartsWith("anti-", StringComparison.Ordinal)).Select(o => o[5..])
            .Where(AntigenConstants.IsKnown).ToList();
        bool Unexplained(RunContext ctx, PanelCell cell) =>
            otherAntigens.All(o => !(ctx.TypesAntigen(o) && cell.HasTypedAntigen(o) && ctx.IsAntigenPresent(cell, o)));

        // A full-expression cell nonreactive after ficin or papain, for an antigen they enhance, is a stronger rule-out (#8).
        var enzyme = context.EnzymeEnhancementsFor(antigen);
        if (enzyme.Any(e => e.Kind == EnzymeEnhancementObservation.EnzymeRuleoutKind)) return null;

        context.DetailedRuleouts.TryGetValue(antibody, out var ruleoutCells);
        ruleoutCells ??= new List<RuleoutDetail>();
        var reduced = new HashSet<(int, string)>(ruleoutCells.Where(c => c.Quality != RuleoutQuality.Good).Select(c => (c.RunId, c.CellNumber)));
        var lr = OrdinalLikelihood.Compute(context, antibody, antigen, Unexplained, reduced);
        if (lr == null) return null;
        var reactivePositive = lr.Counts.AgPositiveReactive + lr.Counts.HeterozygousReactive;
        if (reactivePositive < MinReactiveAntigenPositive - 1e-9) return null;

        var strength = context.RuleoutStrengthOf(antibody);
        var needed = threshold * (strength == RuleoutStrength.Excluded ? ExcludedThresholdMultiplier : 1);
        if (lr.LikelihoodRatio < needed) return null;

        var found = new ReconsideredRuleout
        {
            Antibody = antibody,
            Antigen = antigen,
            Strength = strength,
            LikelihoodRatio = lr.LikelihoodRatio,
            Log10LikelihoodRatio = Math.Round(lr.Log10LikelihoodRatio, 3),
            Threshold = needed,
            ExplainedBy = others.Count == 0 ? "none" : string.Join(" + ", others),
            CellsConsidered = lr.DonorCells,
            ReactiveAntigenPositive = (int)Math.Round(reactivePositive),
        };
        foreach (var c in ruleoutCells)
            found.RuleoutCells.Add(Describe(c));
        if (context.HasDosageSignature(antibody))
            found.Evidence.Add($"dosage signature: the reactive {antigen}+ cells are homozygous and the nonreactive ones heterozygous");
        else if (lr.DosageRateFromPanel)
            found.Evidence.Add(FormattableString.Invariant($"dosage: heterozygous false-negative rate {lr.HeterozygousFalseNegativeUsed * 100:0}% estimated from this panel"));
        foreach (var e in enzyme.Where(e => e.Kind == EnzymeEnhancementObservation.EnhancedKind))
            found.Evidence.Add(e.Explanation);
        foreach (var c in ruleoutCells.Where(c => c.Quality != RuleoutQuality.Good))
            found.Evidence.Add($"rule-out cell {c.PanelName} cell {c.CellNumber} is of {c.Quality.ToString().ToLowerInvariant()} quality ({string.Join("; ", c.QualityReasons)})");
        found.Retest = Retest(antibody, antigen, ruleoutCells, enzyme);
        found.Reason = FormattableString.Invariant(
            $"Ruled out, but evidence suggests a false-negative rule-out: on the {lr.DonorCells} cell(s) {(others.Count == 0 ? "of the panel" : found.ExplainedBy + " does not explain")}, ") +
            FormattableString.Invariant(
            $"the evidence favours {antibody} {found.LikelihoodRatioDisplay}:1 (threshold {found.ThresholdDisplay}:1, rule-out {RuleoutStrengthText.Display(strength).ToLowerInvariant()})") +
            (found.Evidence.Count > 0 ? "; " + string.Join("; ", found.Evidence) : "") +
            $". Not identified on this alone. {found.Retest}";
        return found;
    }

    /// <summary>The rule-out cell to retest first (reduced quality, then heterozygous or variable, then the rest), and how.</summary>
    public static string Retest(string antibody, string antigen, List<RuleoutDetail> cells, List<EnzymeEnhancementObservation> enzyme)
    {
        var cell = cells
            .OrderBy(c => c.Quality == RuleoutQuality.Good ? 1 : 0)
            .ThenBy(c => c.FullExpression ? 1 : 0)
            .FirstOrDefault();
        var how = new List<string>();
        if (AntigenExpression.HasDosage(antigen) && AntigenConstants.AntitheticalPairs.TryGetValue(antigen, out var partner))
            how.Add($"a homozygous {antigen}+{partner}− cell");
        if (EnzymeEnhancementEvidence.IsEnhanced(antigen))
            how.Add("ficin- or papain-treated cells, which enhance " + antigen);
        how.Add("the most sensitive method the lab uses (PEG or gel)");
        if (cell == null)
            return $"Retest with {string.Join(", or ", how)} to confirm or exclude {antibody}.";
        var why = cell.Quality != RuleoutQuality.Good
            ? $"its result is of {cell.Quality.ToString().ToLowerInvariant()} quality ({string.Join("; ", cell.QualityReasons)})"
            : !cell.FullExpression
                ? AntigenExpression.IsVariable(antigen) ? $"{antigen} expression varies between donors" : $"it is heterozygous for {antigen} and may react too weakly to see"
                : $"it is the cell that excludes {antibody}";
        var rescued = enzyme.FirstOrDefault(e => e.Kind == EnzymeEnhancementObservation.EnhancedKind
                                                 && string.Equals(e.UntreatedCellNumber, cell.CellNumber, StringComparison.OrdinalIgnoreCase) && e.UntreatedRunId == cell.RunId);
        return $"Retest {cell.PanelName} cell {cell.CellNumber}{(string.IsNullOrWhiteSpace(cell.RunLabel) ? "" : $" ({cell.RunLabel})")}, because {why}" +
               (rescued != null ? ", and it reacted after enzyme treatment" : "") +
               $"; or test {string.Join(", or ", how)}.";
    }

    private static string Describe(RuleoutDetail c)
    {
        var dose = c.FullExpression ? "full expression" : c.IsHomozygous ? "homozygous, variable expression" : "heterozygous";
        var quality = c.Quality == RuleoutQuality.Good ? "" : $", {c.Quality.ToString().ToLowerInvariant()} quality";
        return $"{c.PanelName} cell {c.CellNumber}{(string.IsNullOrWhiteSpace(c.RunLabel) ? "" : $" ({c.RunLabel})")}: {dose}{quality}";
    }

    /// <summary>
    /// Puts each reconsidered rule-out back on the suspected list, below every suspect that is not ruled
    /// out, with statistics that never meet the identification rule and the reason as its rank note.
    /// </summary>
    private static void Apply(AnalysisContext context)
    {
        if (context.ReconsideredRuleouts.Count == 0) return;
        var open = context.Suspected.Where(kv => !context.RuledOut.ContainsKey(kv.Key)).Select(kv => kv.Value).ToList();
        double? floor = open.Count > 0 ? open.Min() : null;
        int required = AnalysisRules.IdentificationCellCount(context.Settings);
        foreach (var (antibody, found) in context.ReconsideredRuleouts.OrderByDescending(kv => kv.Value.Log10LikelihoodRatio).ThenBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var combined = context.AllScores.TryGetValue(antibody, out var a) ? a : 0;
            var score = floor is double f ? Math.Min(combined, f - RankGap) : combined;
            score = Math.Round(Math.Max(score, 0.001), 3);
            floor = score;
            var (pos, neg, p, conflicts) = Counts(context, found.Antigen, antibody);
            context.Suspected[antibody] = score;
            context.SuspectedStatistics[antibody] = new SuspectedStatistics
            {
                ConflictingCells = conflicts,
                IdentificationPValue = pos > 0 ? Math.Round(p, 4) : null,
                CombinedScore = score,
                UnadjustedScore = Math.Abs(combined - score) > 0.0005 ? combined : null,
                FisherPValue = Math.Round(p, 4),
                FisherComponent = Math.Round(AnalysisRules.FisherComponent(p), 4),
                PositiveAgPositiveCount = pos,
                NegativeAgNegativeCount = neg,
                IdentificationRequired = required,
                MeetsIdentificationRule = false,
                RuleMode = AnalysisRules.IdentificationRuleMode(context.Settings),
                Tier = IdentificationTier.Possible,
                TierReason = found.Reason,
                RankNote = found.Reason,
            };
        }
    }

    /// <summary>
    /// Distinct reactive antigen-positive and nonreactive antigen-negative donors, the one-sided Fisher p, over
    /// every cell read, and the nonreactive cells that should have reacted (homozygous for a dosage antigen, or
    /// any positive cell of an antigen without dosage; never a variable-expression antigen), named as
    /// <see cref="IdentificationRuleStage"/> names its conflicting cells.
    /// </summary>
    private static (int Pos, int Neg, double P, List<string> Conflicts) Counts(AnalysisContext context, string antigen, string antibody)
    {
        var conflicts = new List<string>();
        var seenConflict = new HashSet<string>(StringComparer.Ordinal);
        var panelNames = context.PanelNamesByPanel();
        var rp = new HashSet<string>(StringComparer.Ordinal);
        var rn = new HashSet<string>(StringComparer.Ordinal);
        var np = new HashSet<string>(StringComparer.Ordinal);
        var nn = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (runId, reactions) in context.ScoringByRun)
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx) || !ctx.TypesAntigen(antigen)) continue;
            if (ctx.GetAntigenEffect(antigen) == AntigenEffect.Destroyed || context.ExcludedFromOrdinaryScores(ctx, antibody)) continue;
            var cells = context.CellsByNumber(ctx.Run.PanelId);
            foreach (var rxn in reactions)
            {
                if (rxn.CellNumber == "AC" || !cells.TryGetValue(rxn.CellNumber, out var cell) || !cell.HasTypedAntigen(antigen)) continue;
                var donor = context.DonorKey(ctx.Run.PanelId, cell);
                var present = ctx.IsAntigenPresent(cell, antigen);
                if (ctx.IsPositive(rxn)) (present ? rp : rn).Add(donor);
                else if (ctx.IsNegative(rxn)) (present ? np : nn).Add(donor);
                if (present && ctx.IsNegative(rxn) && !AntigenExpression.IsVariable(antigen) &&
                    (!AntigenExpression.HasDosage(antigen) || cell.IsHomozygousFor(antigen)) && seenConflict.Add(donor))
                {
                    var name = panelNames.TryGetValue(ctx.Run.PanelId, out var n) ? n : $"Panel {ctx.Run.PanelId}";
                    var where = string.IsNullOrWhiteSpace(ctx.Run.DisplayLabel) ? name : $"{name}, {ctx.Run.DisplayLabel}";
                    conflicts.Add($"{where} cell {rxn.CellNumber}");
                }
            }
        }
        np.ExceptWith(rp);
        nn.ExceptWith(rn);
        var p = rp.Count > 0 ? AnalysisRules.FisherExactOneSided(rp.Count, rn.Count, np.Count, nn.Count) : 1;
        return (rp.Count, nn.Count, p, conflicts);
    }
}
