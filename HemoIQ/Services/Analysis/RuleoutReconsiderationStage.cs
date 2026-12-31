using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 10 (round 3 #1). Rule-out reconsideration, after the multiple-antibody solver and the
/// identification rule. For every ruled-out antibody it computes the grade-aware likelihood ratio
/// (<see cref="OrdinalLikelihood"/>) on the cells the solver's best set (<see cref="AnalysisContext.AntibodySolution"/>)
/// does not explain: cells carrying none of the set's antigens. With no solution (reactive autocontrol,
/// too few nonreactive cells) the set is the suspected antibodies that are not ruled out. The ratio uses
/// the panel's dosage rates and signature (#6, #7), enzyme enhancement (#8), each donor once (#4), and
/// reads a rule-out cell of reduced quality (#2) as weaker. So that a wrong best set cannot hide a
/// false-negative rule-out, every explaining set is read (<see cref="ExplainingSets"/>: the best set, the
/// solver's alternatives, and each without an implausible cold member) and the strongest evidence is used;
/// the reason names the set.
/// </summary>
/// <remarks>
/// <para>When the ratio reaches the lab's threshold (<see cref="LabSettings.ReconsiderationLikelihoodRatio"/>;
/// ten times higher, <see cref="ExcludedThresholdMultiplier"/>, when the rule-out strength is Excluded,
/// round 3 #3; the lower <see cref="LabSettings.ReconsiderationSingleCellLikelihoodRatio"/> when the rule-out
/// rests on one cell, see <see cref="SingleCellReason"/>) and at least <see cref="MinReactiveAntigenPositive"/> reactive antigen-positive cells remain
/// among those cells, the antibody is marked "ruled out, but evidence suggests a false-negative rule-out".
/// It is never reconsidered when an enzyme-treated full-expression cell of an antigen the enzyme enhances
/// is nonreactive (a stronger rule-out, #8).</para>
/// <para>A reconsidered antibody stays in <see cref="AnalysisContext.RuledOut"/> (the lab's rule-out is
/// unchanged), returns to the suspected list ranked by its evidence (<see cref="OutranksBecause"/>: above
/// conflicting, explained-by-others or weaker suspects, below the rest, never above a suspect meeting the
/// identification rule with no conflict), never meets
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

    /// <summary>
    /// Specificities that are usually cold-reacting IgM (M, N, P1, Lea, Leb). When one of them is in an explaining
    /// set but none of its reactive antigen-positive cells reacts at IS or RT, it is an implausible explanation of
    /// those warm-only reactions, and the reconsideration also reads the set without it.
    /// </summary>
    public static IReadOnlySet<string> UsuallyColdAntigens { get; } =
        new HashSet<string>(StringComparer.Ordinal) { "M", "N", "P1", "Lea", "Leb" };
    /// <summary>
    /// Reactive antigen-positive donor cells (on the whole panel) against which one nonreactive antigen-positive
    /// cell stands as the only discordant reading, for the single-cell threshold.
    /// </summary>
    public const double MinConcordantForSingleCell = 5;

    public string Name => "RuleoutReconsideration";

    /// <summary>
    /// One set of antibodies whose cells are set aside when a rule-out is reconsidered: the solver's best set,
    /// one of its alternatives, or one of those without its implausible members.
    /// </summary>
    public sealed record ExplainingSetCandidate(IReadOnlyList<string> Members, string Basis, IReadOnlyList<string> SetAside);

    public string Execute(AnalysisContext context)
    {
        context.ReconsideredRuleouts.Clear();
        var threshold = context.Settings.ReconsiderationLikelihoodRatio;
        if (threshold <= 0) return "off (lab setting)";
        if (context.RuledOut.Count == 0) return "nothing ruled out";
        var single = context.Settings.ReconsiderationSingleCellLikelihoodRatio;
        var singleThreshold = single > 0 ? Math.Min(single, threshold) : threshold;

        var sets = ExplainingSets(context);
        var considered = 0;
        foreach (var antibody in context.RuledOut.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList())
        {
            var antigen = antibody.StartsWith("anti-", StringComparison.Ordinal) ? antibody[5..] : antibody;
            if (!AntigenConstants.IsKnown(antigen)) continue;
            considered++;
            var found = Reconsider(context, antibody, antigen, sets, threshold, singleThreshold);
            if (found != null) context.ReconsideredRuleouts[antibody] = found;
        }
        Apply(context);
        var set = sets.Count > 0 ? sets[0].Members : Array.Empty<string>();
        return context.ReconsideredRuleouts.Count == 0
            ? $"{considered} rule-out(s) reconsidered on the cells {(set.Count == 0 ? "of the panel" : string.Join(" + ", set) + " leaves unexplained")}" +
              (sets.Count > 1 ? $" and {sets.Count - 1} other explaining set(s)" : "") + "; none questioned"
            : $"evidence suggests a false-negative rule-out for {string.Join(", ", context.ReconsideredRuleouts.Keys)}";
    }

    /// <summary>The solver's best set, or the suspected antibodies that are not ruled out when there is none.</summary>
    public static List<string> ExplainingSet(AnalysisContext context) =>
        context.AntibodySolution?.Antibodies.ToList()
        ?? context.Suspected.Keys.Where(a => !context.RuledOut.ContainsKey(a)).OrderBy(a => a, StringComparer.Ordinal).ToList();

    /// <summary>
    /// Every explaining set the reconsideration reads, so that a wrong best set cannot hide a false-negative
    /// rule-out: the best set (<see cref="ExplainingSet"/>), each of the solver's alternatives, and each of those
    /// without its implausible members (<see cref="ImplausibleMember"/>). Duplicates are dropped; the best set is first.
    /// </summary>
    public static List<ExplainingSetCandidate> ExplainingSets(AnalysisContext context)
    {
        var bases = new List<(List<string> Members, string Basis)>();
        var solution = context.AntibodySolution;
        if (solution == null)
            bases.Add((ExplainingSet(context), "the suspected antibodies"));
        else
        {
            bases.Add((solution.Antibodies.ToList(), "the solver's best set"));
            foreach (var alt in solution.Alternatives)
                bases.Add((alt.ToList(), "an alternative set of the solver"));
        }
        var result = new List<ExplainingSetCandidate>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(List<string> members, string basis, List<string> setAside)
        {
            var key = string.Join("|", members.OrderBy(m => m, StringComparer.Ordinal));
            if (seen.Add(key)) result.Add(new ExplainingSetCandidate(members, basis, setAside));
        }
        var implausible = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (members, basis) in bases)
        {
            Add(members, basis, new List<string>());
            var aside = new List<string>();
            foreach (var m in members)
            {
                if (!implausible.TryGetValue(m, out var why)) implausible[m] = why = ImplausibleMember(context, m);
                if (why != null) aside.Add(why);
            }
            if (aside.Count == 0) continue;
            var kept = members.Where(m => implausible[m] == null).ToList();
            var label = members.Count == 0 ? basis : $"{basis} {string.Join(" + ", members)}";
            Add(kept, label, aside);
        }
        return result;
    }

    /// <summary>
    /// Why <paramref name="member"/> is an implausible explanation of the reactions it explains, or null: a
    /// usually cold specificity (<see cref="UsuallyColdAntigens"/>) whose reactive antigen-positive cells all
    /// react only at 37 °C, AHG or by an enhanced method, never at IS or RT.
    /// </summary>
    public static string? ImplausibleMember(AnalysisContext context, string member)
    {
        var antigen = member.StartsWith("anti-", StringComparison.Ordinal) ? member[5..] : member;
        if (!UsuallyColdAntigens.Contains(antigen)) return null;
        int reactive = 0, cold = 0;
        foreach (var (runId, reactions) in context.ScoringByRun)
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx) || !ctx.TypesAntigen(antigen)) continue;
            var cells = context.CellsByNumber(ctx.Run.PanelId);
            foreach (var rxn in reactions)
            {
                if (rxn.CellNumber == "AC" || !cells.TryGetValue(rxn.CellNumber, out var cell)) continue;
                if (!cell.HasTypedAntigen(antigen) || !ctx.IsAntigenPresent(cell, antigen) || !ctx.IsPositive(rxn)) continue;
                reactive++;
                var isCold = (ctx.IsPhaseInterpretable("IS") && ReactionGrade.IsPositive(rxn.IS)) ||
                             rxn.ExtraPhases.Any(kv => string.Equals(kv.Key, "RT", StringComparison.OrdinalIgnoreCase)
                                                       && ctx.IsPhaseInterpretable(kv.Key) && ReactionGrade.IsPositive(kv.Value));
                if (isCold) cold++;
            }
        }
        return reactive > 0 && cold == 0
            ? $"{member}, usually a cold antibody, although none of its {reactive} reactive {antigen}+ reading(s) reacts at IS or RT"
            : null;
    }

    private static ReconsideredRuleout? Reconsider(AnalysisContext context, string antibody, string antigen,
        List<ExplainingSetCandidate> sets, double threshold, double singleThreshold)
    {
        // A full-expression cell nonreactive after ficin or papain, for an antigen they enhance, is a stronger rule-out (#8).
        var enzyme = context.EnzymeEnhancementsFor(antigen);
        if (enzyme.Any(e => e.Kind == EnzymeEnhancementObservation.EnzymeRuleoutKind)) return null;

        context.DetailedRuleouts.TryGetValue(antibody, out var ruleoutCells);
        ruleoutCells ??= new List<RuleoutDetail>();
        var reduced = new HashSet<(int, string)>(ruleoutCells.Where(c => c.Quality != RuleoutQuality.Good).Select(c => (c.RunId, c.CellNumber)));

        // The strongest evidence over every explaining set (each read on the cells it leaves unexplained).
        CandidateLikelihood? lr = null;
        ExplainingSetCandidate? chosen = null;
        List<string> others = new();
        double reactivePositive = 0;
        if (sets.Count == 0) sets = new List<ExplainingSetCandidate> { new(Array.Empty<string>(), "the panel", Array.Empty<string>()) };
        foreach (var candidate in sets)
        {
            var o = candidate.Members.Where(a => a != antibody).ToList();
            var otherAntigens = o.Where(m => m.StartsWith("anti-", StringComparison.Ordinal)).Select(m => m[5..])
                .Where(AntigenConstants.IsKnown).ToList();
            bool Unexplained(RunContext ctx, PanelCell cell) =>
                otherAntigens.All(a => !(ctx.TypesAntigen(a) && cell.HasTypedAntigen(a) && ctx.IsAntigenPresent(cell, a)));
            var l = OrdinalLikelihood.Compute(context, antibody, antigen, Unexplained, reduced);
            if (l == null) continue;
            var rp = l.Counts.AgPositiveReactive + l.Counts.HeterozygousReactive;
            if (rp < MinReactiveAntigenPositive - 1e-9) continue;
            if (lr != null && l.Log10LikelihoodRatio <= lr.Log10LikelihoodRatio + 1e-9) continue;
            (lr, chosen, others, reactivePositive) = (l, candidate, o, rp);
        }
        if (lr == null || chosen == null) return null;

        var strength = context.RuleoutStrengthOf(antibody);
        var singleCell = SingleCellReason(context, antibody, antigen, ruleoutCells, reduced);
        var baseThreshold = singleCell != null ? singleThreshold : threshold;
        var needed = baseThreshold * (strength == RuleoutStrength.Excluded ? ExcludedThresholdMultiplier : 1);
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
            ExplainingSetBasis = chosen.Basis,
            SetAside = chosen.SetAside.ToList(),
            SingleCellThreshold = singleCell != null && singleThreshold < threshold,
        };
        if (chosen.SetAside.Count > 0)
            found.Evidence.Add($"read without {string.Join("; ", chosen.SetAside)}");
        if (found.SingleCellThreshold)
            found.Evidence.Add(FormattableString.Invariant($"the lower single-cell threshold ({singleThreshold:#,0}:1) applies: {singleCell}"));
        if (lr.LowSensitivityReadings > 0)
            found.Evidence.Add($"{lr.LowSensitivityReadings} {antigen}+ reading(s) by tube AHG only count as low-sensitivity evidence, because {antibody} reacts only by an enhanced method here");
        if (context.WeakReactivity?.IsWeak == true)
            found.Evidence.Add(FormattableString.Invariant($"weak batch: every {antigen}+ cell read with the weak-batch false-negative rate ({context.WeakReactivity.HeterozygousFalseNegativePercent}%)"));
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
            $"Ruled out, but evidence suggests a false-negative rule-out: on the {lr.DonorCells} cell(s) {(others.Count == 0 ? "of the panel" : found.ExplainedBy + " does not explain")}") +
            (sets.Count > 1 ? $" ({chosen.Basis}{(chosen.SetAside.Count > 0 ? ", less its implausible member(s)" : "")}; the strongest of {sets.Count} explaining sets read)" : "") + ", " +
            FormattableString.Invariant(
            $"the evidence favours {antibody} {found.LikelihoodRatioDisplay}:1 (threshold {found.ThresholdDisplay}:1, rule-out {RuleoutStrengthText.Display(strength).ToLowerInvariant()})") +
            (found.Evidence.Count > 0 ? "; " + string.Join("; ", found.Evidence) : "") +
            $". Not identified on this alone. {found.Retest}";
        return found;
    }

    /// <summary>
    /// Why the lower single-cell threshold (<see cref="LabSettings.ReconsiderationSingleCellLikelihoodRatio"/>)
    /// applies, or null: the rule-out rests on one donor cell, and that cell is of reduced quality or is the only
    /// nonreactive antigen-positive cell among at least <see cref="MinConcordantForSingleCell"/> reactive
    /// antigen-positive cells on the panel (a possible reading or clerical error).
    /// </summary>
    public static string? SingleCellReason(AnalysisContext context, string antibody, string antigen,
        List<RuleoutDetail> ruleoutCells, ISet<(int RunId, string Cell)> reduced)
    {
        var donors = ruleoutCells.Select(c => c.DonorKey).Distinct(StringComparer.Ordinal).Count();
        if (donors != 1) return null;
        var cell = ruleoutCells.OrderBy(c => c.Quality == RuleoutQuality.Good ? 1 : 0).First();
        var where = $"{cell.PanelName} cell {cell.CellNumber}";
        if (cell.Quality != RuleoutQuality.Good)
            return $"{antibody} is ruled out on one cell only ({where}), and its result is of reduced quality";
        var all = OrdinalLikelihood.Compute(context, antibody, antigen, null, reduced);
        if (all == null) return null;
        var discordant = all.Counts.AgPositiveNonreactive + all.Counts.HeterozygousNonreactive;
        var concordant = all.Counts.AgPositiveReactive + all.Counts.HeterozygousReactive;
        return discordant <= 1 + 1e-6 && concordant >= MinConcordantForSingleCell - 1e-9
            ? FormattableString.Invariant(
                $"{antibody} is ruled out on one cell only ({where}), the only nonreactive {antigen}+ cell among {concordant:0.#} reactive {antigen}+ cells, so it may be a reading or clerical error")
            : null;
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
    /// Why a reconsidered rule-out ranks above <paramref name="suspect"/>, or null when it must stay below it.
    /// It never ranks above a suspect that meets the identification rule with no conflicting cell. Above any
    /// other suspect that has conflicting cells, that the solver explains by other antibodies, or whose own
    /// grade-aware likelihood ratio (on every cell) is weaker than the reconsidered rule-out's.
    /// </summary>
    public static string? OutranksBecause(AnalysisContext context, ReconsideredRuleout found, string suspect)
    {
        context.SuspectedStatistics.TryGetValue(suspect, out var st);
        if (st != null && st.MeetsIdentificationRule && st.ConflictingCells.Count == 0) return null;
        if (st != null && st.ConflictingCells.Count > 0)
            return $"{suspect} has {st.ConflictingCells.Count} conflicting cell(s)";
        var solution = context.AntibodySolution;
        if (solution != null && (solution.Demoted.ContainsKey(suspect) ||
                                 (solution.Antibodies.Count > 0 && !solution.Antibodies.Contains(suspect, StringComparer.Ordinal))))
            return $"the solver explains {suspect}'s reactions by {(solution.Antibodies.Count == 0 ? "other antibodies" : solution.Display)}";
        var antigen = suspect.StartsWith("anti-", StringComparison.Ordinal) ? suspect[5..] : suspect;
        if (!AntigenConstants.IsKnown(antigen)) return null;
        var own = OrdinalLikelihood.Compute(context, suspect, antigen);
        return own != null && own.Log10LikelihoodRatio < found.Log10LikelihoodRatio
            ? own.LikelihoodRatio < 1 ? $"the evidence on every cell is against {suspect}" : $"{suspect}'s evidence is weaker ({own.LikelihoodRatioDisplay}:1)"
            : null;
    }

    /// <summary>
    /// Puts each reconsidered rule-out back on the suspected list, ranked by its evidence: above suspects with
    /// weaker evidence (<see cref="OutranksBecause"/>), which are moved just below it, and below every other
    /// suspect, with statistics that never meet the identification rule and the reason as its rank note.
    /// </summary>
    private static void Apply(AnalysisContext context)
    {
        if (context.ReconsideredRuleouts.Count == 0) return;
        double? ceiling = null;
        int required = AnalysisRules.IdentificationCellCount(context.Settings);
        foreach (var (antibody, found) in context.ReconsideredRuleouts.OrderByDescending(kv => kv.Value.Log10LikelihoodRatio).ThenBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var combined = context.AllScores.TryGetValue(antibody, out var a) ? a : 0;
            var open = context.Suspected
                .Where(kv => !context.RuledOut.ContainsKey(kv.Key) && kv.Key != antibody)
                .Select(kv => (Antibody: kv.Key, Score: kv.Value, Why: OutranksBecause(context, found, kv.Key)))
                .ToList();
            var above = open.Where(x => x.Why == null).ToList();
            var below = open.Where(x => x.Why != null).ToList();
            // Below every suspect it does not outrank (and every earlier, stronger reconsideration); above the rest.
            double top = above.Count > 0 ? above.Min(x => x.Score) - RankGap : 1;
            if (ceiling is double c) top = Math.Min(top, c - RankGap);
            var score = below.Count > 0 ? Math.Min(top, Math.Max(combined, below.Max(x => x.Score) + RankGap)) : Math.Min(combined, top);
            score = Math.Round(Math.Max(score, 0.001), 3);
            ceiling = score;
            var moved = new List<string>();
            foreach (var (other, otherScore, why) in below.Where(x => x.Score >= score).OrderByDescending(x => x.Score).ThenBy(x => x.Antibody, StringComparer.Ordinal))
            {
                var lowered = Math.Round(Math.Max(score - RankGap * (moved.Count + 1), 0.001), 3);
                context.Suspected[other] = lowered;
                if (context.SuspectedStatistics.TryGetValue(other, out var ost))
                {
                    ost.UnadjustedScore ??= ost.CombinedScore;
                    ost.CombinedScore = lowered;
                    var note = $"Ranked below {antibody}, whose rule-out is questioned on stronger evidence ({found.LikelihoodRatioDisplay}:1): {why}.";
                    ost.RankNote = string.IsNullOrEmpty(ost.RankNote) ? note : ost.RankNote + " " + note;
                }
                moved.Add(other);
            }
            found.RankedAbove = below.Select(x => x.Antibody).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var rankNote = found.Reason;
            if (below.Count > 0)
                rankNote += " Ranked by its evidence above " + string.Join("; ", below.OrderBy(x => x.Antibody, StringComparer.Ordinal).Select(x => $"{x.Antibody} ({x.Why})")) +
                            (above.Count > 0 ? $", and below {string.Join(", ", above.Select(x => x.Antibody).OrderBy(x => x, StringComparer.Ordinal))}." : ".");
            else if (above.Count > 0)
                rankNote += $" Ranked below {string.Join(", ", above.Select(x => x.Antibody).OrderBy(x => x, StringComparer.Ordinal))}, whose evidence is at least as strong.";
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
                RankNote = rankNote,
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
