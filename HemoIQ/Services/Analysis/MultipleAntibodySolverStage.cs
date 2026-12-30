using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 8. Multiple-antibody solver: the main path for combinations (round 3 #12). It searches
/// every set of at most <see cref="MaxSetSize"/> antibodies for the one that best explains the
/// panel, the way a technologist works a mixture. Each set is scored on
/// <list type="bullet">
/// <item>reactive cells carrying none of its antigens (unexplained),</item>
/// <item>nonreactive cells carrying one of its antigens that should have reacted (conflicts;
/// heterozygous cells cost less, scaled by the heterozygous false-negative rate of the dosage
/// evidence, and nothing when the antibody shows the dosage signature),</item>
/// <item>reaction strength per phase (cold IS/RT, 37 °C, AHG/IAT): each antibody's grade is read
/// from the cells only it can explain, homozygous, heterozygous and enzyme-enhanced apart. A cell
/// carrying antigens of two members may react as strongly as the stronger one or up to
/// <see cref="LabSettings.SolverCombinationBoostGrades"/> grades more (additive model, #11); a cell
/// reacting more strongly than the set allows needs another antibody,</item>
/// <item>the set size and small priors: the shared prevalence model, compound Rh antigens last,
/// the patient's own typing, a discount for the common combinations of #16 (anti-D + anti-C and
/// the like are counted nearly as one unit), and a penalty for antibodies that are ruled out
/// (#13; <see cref="RuleoutStrength.Excluded"/> is barred, <see cref="RuleoutStrength.ProbablyExcluded"/>
/// costs <see cref="ProbablyExcludedPenalty"/>).</item>
/// </list>
/// The best set is applied: members not yet suspected are added, and suspected antibodies the set
/// fully explains are ranked just below it (not removed, not excluded; the reason is recorded).
/// A ruled-out member is never added: it is listed in <see cref="AntibodySetSolution.RuledOutMembers"/>
/// for the rule-out reconsideration that follows. Up to <see cref="MaxAlternatives"/> other sets of
/// similar cost are listed. An antibody whose antigen is found only on cells the set already explains,
/// but whose addition explains reaction strengths the set cannot (anti-E beside anti-c on R2R2 cells at
/// 3+ against 2+), is listed as possibly masked (#10) and suspected below the set, never as meeting the
/// rule. With a reactive autocontrol (#14) the solver reads only runs whose autocontrol is nonreactive
/// (adsorbed or DTT aliquots), or else the reactions above the autocontrol's own grade. Compound Rh
/// antigens are then ranked below the component that explains them. Nothing is ruled out or confirmed here.
/// </summary>
public sealed class MultipleAntibodySolverStage : IAnalysisStage
{
    internal const int MaxSetSize = 4;
    private const int MaxCandidates = 18;
    internal const double UnexplainedCost = 4.0;
    internal const double ConflictCost = 3.0;
    internal const double DosageConflictCost = 1.0;
    internal const double StrengthCost = 0.75;
    internal const double MemberCost = 1.5;
    /// <summary>Other sets whose total cost is within this of the best are listed as alternatives (#12).</summary>
    public const double AlternativeTolerance = 1.0;
    /// <summary>Most alternative sets listed.</summary>
    public const int MaxAlternatives = 3;
    /// <summary>Tie-breaker: sets whose members score well on all cells (Fisher and pattern) are preferred.</summary>
    private const double ScoreWeight = 0.3;
    /// <summary>
    /// Cost taken off a set holding one of the common combinations (#16): together they cost about as
    /// much as one unrelated antibody more, since one alloimmunisation event often makes both.
    /// </summary>
    internal const double CommonCombinationDiscount = 0.5;
    /// <summary>
    /// Cost added to a probably-excluded antibody (#13): about one more set member plus a conflict, so
    /// it wins only when it explains the panel clearly better than any set without it.
    /// </summary>
    internal const double ProbablyExcludedPenalty = 2.0;
    /// <summary>Cost added for a ruled-out antibody still marked NotExcluded (an odd state: kept costly but possible).</summary>
    private const double RuledOutNotExcludedPenalty = 0.5;
    /// <summary>Least gain in strength fit (cost units) for an antibody to be listed as possibly masked (#10).</summary>
    internal const double UnmaskMinGain = StrengthCost;
    /// <summary>Most possibly-masked antibodies listed.</summary>
    private const int MaxMasked = 2;
    /// <summary>
    /// Fewest nonreactive observations the solver needs. One is enough: a panel with a single nonreactive
    /// cell (anti-Fya + anti-Fyb, three common antibodies) is where a set search helps most.
    /// </summary>
    private const int MinNegativeObservations = 1;
    /// <summary>
    /// Cost of a reactive cell the set explains only with antibodies not expected to react in the cell's
    /// phases (see <see cref="ExpectedPhaseOf"/>): a cold-reacting antibody on a cell reactive at AHG with
    /// IS/RT read negative, or an IgG antibody on a cell reactive only at IS/RT. Such an explanation is
    /// worth little more than none, so it costs most of <see cref="UnexplainedCost"/>; it is kept below it
    /// because IgG anti-N or Lewis antibodies, and IgM Rh antibodies, do occur.
    /// </summary>
    internal const double PhaseImplausibleCost = 3.0;
    /// <summary>
    /// Cost of a nonreactive cell carrying a variable-expression antigen (P1, Xga, Lea, Leb), up to as many
    /// such cells as the antibody has reactive antigen-positive cells: weak expression explains a few misses.
    /// Beyond that each costs <see cref="ConflictCost"/>, since a pattern of mostly nonreactive antigen-positive
    /// cells argues against the antibody whatever the expression.
    /// </summary>
    internal const double VariableConflictCost = DosageConflictCost / 2;

    /// <summary>
    /// Antibodies usually IgM and cold-reacting (immediate spin or room temperature), so not expected to
    /// react at 37 °C or AHG when IS/RT is negative: the prewarm-removable list of
    /// <see cref="AntigenTreatmentEffects.PrewarmRemovableAntibodies"/> except anti-M, which is often IgG.
    /// </summary>
    internal static readonly IReadOnlySet<string> ColdReactingAntigens = new HashSet<string>(
        AntigenTreatmentEffects.PrewarmRemovableAntibodies.Select(a => a[5..]).Where(a => a != "M"), StringComparer.Ordinal);

    /// <summary>
    /// Antibodies usually IgG (Rh, Kell, Kidd, Duffy, Ss), so not expected to react only at IS/RT with the
    /// AHG phase read negative.
    /// </summary>
    internal static readonly IReadOnlySet<string> WarmIgGAntigens = new HashSet<string>(StringComparer.Ordinal)
    {
        "D", "C", "c", "E", "e", "f", "Cw", "V", "K", "k", "Kpa", "Kpb", "Jsa", "Jsb", "Jka", "Jkb", "Fya", "Fyb", "S", "s",
    };

    /// <summary>Where an antibody to <paramref name="antigen"/> is expected to react: cold (IS/RT), warm (AHG) or either.</summary>
    public static ExpectedPhase ExpectedPhaseOf(string antigen) =>
        ColdReactingAntigens.Contains(antigen) ? ExpectedPhase.Cold
        : WarmIgGAntigens.Contains(antigen) ? ExpectedPhase.Warm
        : ExpectedPhase.Any;

    /// <summary>Where an antibody is expected to react: either phase, cold (IS/RT) or warm (37 °C/AHG).</summary>
    public enum ExpectedPhase : byte { Any, Cold, Warm }

    /// <summary>The common antibody combinations of #16: the pairs the separation notes cover.</summary>
    public static readonly IReadOnlyList<(string A, string B)> CommonCombinations = new[]
    {
        ("D", "C"), ("D", "E"), ("c", "E"), ("e", "C"), ("Fya", "Fyb"), ("Jka", "Jkb"), ("M", "N"), ("Lea", "Leb"),
    };

    /// <summary>The Rh pairs of <see cref="CommonCombinations"/> that get the lower combined prior.</summary>
    public static readonly IReadOnlyList<(string A, string B)> CommonRhPairs = new[]
    {
        ("D", "C"), ("D", "E"), ("c", "E"), ("e", "C"),
    };

    // Variable-expression antigens and the prevalence prior come from the shared models (round 3 #5,
    // #22): AntigenExpression.VariableExpressionAntigens and AnalysisContext.Prevalence.

    public string Name => "MultipleAntibodySolver";

    public string Execute(AnalysisContext context)
    {
        var solution = Solve(context);
        context.AntibodySolution = solution;
        ApplyResidualFindings(context, solution);
        if (solution != null && solution.ReactiveCells > 0)
            Apply(context, solution);
        var compound = CompoundRhAntigens.Apply(context, solution);
        if (solution == null)
            return "not applicable" + (compound > 0 ? $"; {compound} compound Rh antigen(s) ranked below their component" : "");
        return $"best set {solution.Display} ({solution.ReactiveCells - solution.UnexplainedCells.Count}/{solution.ReactiveCells} reactive cells explained)" +
               (solution.AutocontrolHandling.Length > 0 ? $", {solution.AutocontrolHandling}" : "") +
               (solution.Added.Count > 0 ? $", added {string.Join(", ", solution.Added)}" : "") +
               (solution.Masked.Count > 0 ? $", possibly masked {string.Join(", ", solution.Masked.Keys)}" : "") +
               (solution.RuledOutMembers.Count > 0 ? $", ruled-out member(s) {string.Join(", ", solution.RuledOutMembers)}" : "") +
               (solution.Demoted.Count > 0 ? $", {solution.Demoted.Count} ranked below the set" : "") +
               (compound > 0 ? $", {compound} compound Rh antigen(s) ranked below their component" : "");
    }

    /// <summary>
    /// The second pass's findings (#12): those in the best set, or in an alternative set of similar cost,
    /// are added with their remaining-cell score; the rest are kept as findings with a note. Without a
    /// solution every finding is added, as before.
    /// </summary>
    private static void ApplyResidualFindings(AnalysisContext context, AntibodySetSolution? solution)
    {
        foreach (var finding in context.ResidualFindings)
        {
            if (solution == null || solution.ReactiveCells == 0
                || (solution.Antibodies.Contains(finding.Antibody) && !solution.RuledOutMembers.Contains(finding.Antibody))
                || solution.Alternatives.Any(a => a.Contains(finding.Antibody)))
            {
                ResidualAntibodyStage.ApplyFinding(context, finding);
                continue;
            }
            finding.Applied = false;
            finding.SolverNote = solution.Masked.ContainsKey(finding.Antibody)
                ? $"Not added by the second pass: the best set is {solution.Display}, and {finding.Antibody} is listed as possibly masked."
                : $"Not added: the multiple-antibody solver's best set, {solution.Display}, and the sets of similar cost explain the panel without {finding.Antibody}.";
        }
    }

    // ── Observations ──────────────────────────────────────────────────────

    /// <summary>
    /// How a cell carries an antigen for the solver. <see cref="Enhanced"/> is a heterozygous or
    /// homozygous cell on an enzyme-treated run for an antigen ficin or papain enhances (#11): it is
    /// expected to react at least as strongly as an untreated homozygous cell.
    /// </summary>
    private enum Presence : byte { Unknown, Absent, Heterozygous, Homozygous, Enhanced }

    private sealed class Observation
    {
        public required RunContext Ctx { get; init; }
        public required PanelCell Cell { get; init; }
        public required string Label { get; init; }
        /// <summary>Reactive for the solver (above the autocontrol baseline when one is modelled).</summary>
        public bool Reactive { get; init; }
        /// <summary>Nonreactive as entered (the identification-rule counts use only these).</summary>
        public bool RawNegative { get; init; }
        /// <summary>Strength per phase: cold (IS/RT), 37 °C, IAT (AHG and IAT-like extras).</summary>
        public required double[] Grades { get; init; }
        public double Weight { get; init; }
        public int TreatmentKey { get; init; }
        public string GradeText { get; init; } = string.Empty;
        /// <summary>IS (or RT) was read and is negative; false when not read or when an autocontrol baseline is subtracted.</summary>
        public bool ColdReadNegative { get; init; }
        /// <summary>AHG (or an IAT-like phase) was read and is negative; same caveats.</summary>
        public bool IatReadNegative { get; init; }
    }

    private sealed class Candidate
    {
        public required string Antigen { get; init; }
        public required Presence[] State { get; init; }
        public bool Homozygous(int i) => State[i] is Presence.Homozygous or Presence.Enhanced;
        public bool Present(int i) => State[i] is Presence.Heterozygous or Presence.Homozygous or Presence.Enhanced;
        public double Prior { get; set; }
        public bool Dosage { get; init; }
        public bool Variable { get; init; }
        /// <summary>Multiplier on the heterozygous conflict cost (#13): lower when dosage evidence makes a false negative likely.</summary>
        public double HetConflictScale { get; init; } = 1;
        /// <summary>Rule-out penalty (#13), 0 when the antibody is not ruled out.</summary>
        public double RuledOutPenalty { get; init; }
        public bool RuledOut { get; init; }
        public RuleoutStrength RuleoutStrength { get; init; }
        public bool PatientPositive { get; init; }
        /// <summary>Where the antibody is expected to react (cold, warm or either), for the phase-plausibility cost.</summary>
        public ExpectedPhase Phase { get; init; }
    }

    /// <summary>The observations and how a reactive autocontrol was handled (#14).</summary>
    private sealed record ObservationSet(List<Observation> Items, string AutocontrolHandling);

    private static ObservationSet Observe(AnalysisContext context)
    {
        var byRun = ResidualAntibodyStage.WithoutDttResolvedPanreactivity(context.ScoringByRun, context.Contexts);
        var acReactive = new Dictionary<int, double[]>();
        var acNegativeRuns = new HashSet<int>();
        foreach (var (runId, reactions) in byRun)
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
            if (context.PanreactiveUntreatedRunIds.Contains(runId)) continue;
            var ac = reactions.FirstOrDefault(r => string.Equals(r.CellNumber, "AC", StringComparison.OrdinalIgnoreCase));
            if (ac != null && ctx.IsPositive(ac)) acReactive[runId] = GradesOf(ctx, ac);
            else acNegativeRuns.Add(runId);
        }

        string handling = string.Empty;
        Func<int, bool> includeRun = _ => true;
        Func<int, double[]?> baselineOf = _ => null;
        if (acReactive.Count > 0)
        {
            // Runs with a nonreactive autocontrol (an adsorbed or DTT aliquot) carry the alloantibody
            // evidence; read those alone when they leave enough nonreactive cells.
            var clean = Build(context, byRun, id => acNegativeRuns.Contains(id), _ => null);
            if (acNegativeRuns.Count > 0 && clean.Any(o => o.Reactive) && NegativeObservations(clean) >= MinNegativeObservations)
                return new ObservationSet(clean, "read on the run(s) whose autocontrol is nonreactive");
            handling = "reactions above the reactive autocontrol's grade";
            baselineOf = id => acReactive.TryGetValue(id, out var b) ? b : null;
        }
        return new ObservationSet(Build(context, byRun, includeRun, baselineOf), handling);
    }

    private static List<Observation> Build(AnalysisContext context, Dictionary<int, List<Reaction>> byRun,
        Func<int, bool> includeRun, Func<int, double[]?> baselineOf)
    {
        var list = new List<Observation>();
        var names = context.PanelNamesByPanel();
        foreach (var (runId, reactions) in byRun)
        {
            if (!includeRun(runId) || !context.Contexts.TryGetValue(runId, out var ctx)) continue;
            if (context.PanreactiveUntreatedRunIds.Contains(runId)) continue;
            var cells = context.CellsByNumber(ctx.Run.PanelId);
            var where = string.IsNullOrWhiteSpace(ctx.Run.DisplayLabel)
                ? names[ctx.Run.PanelId] : $"{names[ctx.Run.PanelId]}, {ctx.Run.DisplayLabel}";
            var baseline = baselineOf(runId);
            foreach (var rxn in reactions)
            {
                if (rxn.CellNumber == "AC" || !cells.TryGetValue(rxn.CellNumber, out var cell)) continue;
                bool pos = ctx.IsPositive(rxn);
                bool neg = ctx.IsNegative(rxn);
                if (!pos && !neg) continue;
                var grades = GradesOf(ctx, rxn);
                bool reactive = pos;
                if (baseline != null)
                {
                    for (int p = 0; p < 3; p++) grades[p] = Math.Max(0, grades[p] - baseline[p]);
                    reactive = grades.Any(g => g > 0);
                }
                list.Add(new Observation
                {
                    Ctx = ctx,
                    Cell = cell,
                    Label = $"{where} cell {rxn.CellNumber}",
                    Reactive = reactive,
                    RawNegative = neg,
                    Grades = grades,
                    Weight = ctx.EvidenceWeight,
                    TreatmentKey = (int)ctx.Run.CellTreatment * 16 + (int)ctx.Run.SerumTreatment,
                    GradeText = $"{rxn.IS}/{rxn.C37}/{rxn.AHG}",
                    ColdReadNegative = baseline == null && grades[0] == 0 && PhaseRead(ctx, rxn, cold: true),
                    IatReadNegative = baseline == null && grades[2] == 0 && PhaseRead(ctx, rxn, cold: false),
                });
            }
        }
        return list;
    }

    private static double[] GradesOf(RunContext ctx, Reaction rxn)
    {
        var grades = new double[3];
        grades[0] = Strength(ctx, rxn, "IS");
        grades[1] = Strength(ctx, rxn, "C37");
        grades[2] = Strength(ctx, rxn, "AHG");
        foreach (var (phase, value) in rxn.ExtraPhases)
        {
            if (ExtraPhaseParser.IsDilution(phase) || !ctx.IsPhaseInterpretable(phase)) continue;
            var s = ReactionGrade.Strength(value);
            if (string.Equals(phase, "RT", StringComparison.OrdinalIgnoreCase)) grades[0] = Math.Max(grades[0], s);
            else if (ExtraPhaseParser.IsIatLike(phase)) grades[2] = Math.Max(grades[2], s);
        }
        return grades;
    }

    /// <summary>True when the cold phase (IS, or an RT extra) or the IAT phase (AHG, or an IAT-like extra) was read on this run.</summary>
    private static bool PhaseRead(RunContext ctx, Reaction rxn, bool cold)
    {
        if (!ReactionGrade.IsNotTested(ctx.GetInterpretedPhaseValue(rxn, cold ? "IS" : "AHG"))) return true;
        foreach (var (phase, value) in rxn.ExtraPhases)
        {
            if (ExtraPhaseParser.IsDilution(phase) || !ctx.IsPhaseInterpretable(phase) || ReactionGrade.IsNotTested(value)) continue;
            if (cold ? string.Equals(phase, "RT", StringComparison.OrdinalIgnoreCase) : ExtraPhaseParser.IsIatLike(phase)) return true;
        }
        return false;
    }

    /// <summary>
    /// True when an antibody to the candidate's antigen is not expected to cause this reactive cell's
    /// reaction: a cold-reacting antibody where IS/RT is read negative but 37 °C or AHG reacts, or an IgG
    /// antibody where only IS/RT reacts and AHG is read negative.
    /// </summary>
    private static bool PhaseImplausible(Candidate m, Observation o) => m.Phase switch
    {
        ExpectedPhase.Cold => o.ColdReadNegative && (o.Grades[1] > 0 || o.Grades[2] > 0),
        ExpectedPhase.Warm => o.IatReadNegative && o.Grades[1] == 0 && o.Grades[0] > 0,
        _ => false,
    };

    private static double Strength(RunContext ctx, Reaction rxn, string phase) =>
        ReactionGrade.Strength(ctx.GetInterpretedPhaseValue(rxn, phase));

    private static Presence StateOf(AnalysisContext context, Observation o, string ag)
    {
        if (!o.Ctx.TypesAntigen(ag) || !o.Cell.HasTypedAntigen(ag)) return Presence.Unknown;
        if (context.ExcludedFromOrdinaryScores(o.Ctx, "anti-" + ag)) return Presence.Unknown;
        var effect = o.Ctx.GetAntigenEffect(ag);
        // A variable-expression antigen the treatment table only takes as destroyed (Lewis on ficin or papain, for
        // rule-out gating; in practice Lewis antibodies often react more strongly there) is not known to be absent:
        // reading it as absent made another antibody "explain" the Lewis antibody's enzyme reactions (anti-K in B7-R31).
        if (effect == AntigenEffect.Destroyed && AntigenExpression.IsVariable(ag) && o.Cell.IsAntigenPositive(ag))
            return Presence.Unknown;
        if (!o.Ctx.IsAntigenPresent(o.Cell, ag)) return Presence.Absent;
        if (effect == AntigenEffect.Weakened) return Presence.Heterozygous;
        if (effect == AntigenEffect.Enhanced && o.Ctx.Run.CellTreatment is CellTreatment.Ficin or CellTreatment.Papain)
            return Presence.Enhanced;
        return !AntigenConstants.AntitheticalPairs.ContainsKey(ag) || o.Cell.IsHomozygousFor(ag)
            ? Presence.Homozygous : Presence.Heterozygous;
    }

    // ── Search ────────────────────────────────────────────────────────────

    private sealed record ScoredSet(int[] Set, double Evidence, double Total);

    /// <summary>Finds the best set, or null when the solver does not apply.</summary>
    private static AntibodySetSolution? Solve(AnalysisContext context)
    {
        var observed = Observe(context);
        var obs = observed.Items;
        if (!obs.Any(o => o.Reactive) || NegativeObservations(obs) < MinNegativeObservations) return null;

        var settings = context.Settings;
        var typing = PatientTyping(context);
        double labHetRate = settings.LikelihoodHeterozygousFalseNegativePercent / 100.0;
        double fallbackHetRate = context.WeakReactivity?.IsWeak == true
            ? context.WeakReactivity.HeterozygousFalseNegativePercent / 100.0 : labHetRate;
        var seeds = context.ResidualFindings.Select(f => f.Antigen).ToHashSet(StringComparer.Ordinal);
        var candidates = new List<Candidate>();
        foreach (var ag in context.Antigens)
        {
            if (!AntigenConstants.IsKnown(ag)) continue;
            var antibody = "anti-" + ag;
            bool ruledOut = context.RuledOut.ContainsKey(antibody) && !context.Suspected.ContainsKey(antibody);
            var strength = ruledOut ? context.RuleoutStrengthOf(antibody) : RuleoutStrength.NotExcluded;
            if (ruledOut && (!settings.SolverConsidersRuledOut || strength == RuleoutStrength.Excluded)) continue;
            var state = obs.Select(o => StateOf(context, o, ag)).ToArray();
            bool coversReactive = false, hasUntreatedNegative = false;
            for (int i = 0; i < obs.Count; i++)
            {
                if (obs[i].Reactive && state[i] is Presence.Heterozygous or Presence.Homozygous or Presence.Enhanced) coversReactive = true;
                if (state[i] == Presence.Absent && obs[i].Ctx.Run.CellTreatment == CellTreatment.None) hasUntreatedNegative = true;
            }
            if (!coversReactive || !hasUntreatedNegative) continue;
            double rate = context.HeterozygousFalseNegativeRate(antibody, fallbackHetRate);
            bool signature = context.DosageSignatures.TryGetValue(antibody, out var sig) && sig;
            candidates.Add(new Candidate
            {
                Antigen = ag,
                State = state,
                Dosage = AntigenConstants.AntitheticalPairs.ContainsKey(ag),
                Variable = AntigenExpression.IsVariable(ag),
                Prior = Prior(ag, typing, context.Prevalence),
                HetConflictScale = signature ? 0 : Math.Clamp((1 - rate) / Math.Max(0.01, 1 - labHetRate), 0, 1.5),
                RuledOut = ruledOut,
                RuleoutStrength = strength,
                RuledOutPenalty = !ruledOut ? 0
                    : strength == RuleoutStrength.ProbablyExcluded ? ProbablyExcludedPenalty
                    : RuledOutNotExcludedPenalty,
                PatientPositive = typing.Usable && typing.Antigens.TryGetValue(ag, out var v) && v == "+",
                Phase = ExpectedPhaseOf(ag),
            });
        }
        if (candidates.Count == 0) return null;

        // Keep the candidates that explain the most reactive cells with the fewest conflicts; the
        // second pass's findings always take part (they seed the search).
        candidates = candidates
            .OrderByDescending(c => seeds.Contains(c.Antigen))
            .ThenByDescending(c => Enumerable.Range(0, obs.Count).Sum(i =>
                obs[i].Reactive && c.Present(i) ? (PhaseImplausible(c, obs[i]) ? 0.25 : 1.0)
                : !obs[i].Reactive && c.Homozygous(i) && !c.Variable ? -1.0 : 0)
                - c.RuledOutPenalty)
            .ThenBy(c => c.Antigen, StringComparer.Ordinal)
            .Take(MaxCandidates)
            .ToList();

        double boost = settings.SolverCombinationBoostGrades;
        var scored = new List<ScoredSet>();
        foreach (var set in Subsets(candidates.Count, Math.Min(MaxSetSize, candidates.Count)))
        {
            var members = set.Select(i => candidates[i]).ToList();
            var evidence = Evaluate(obs, members, boost, null);
            scored.Add(new ScoredSet(set, evidence, Total(context, members, evidence)));
        }
        var best = scored.OrderBy(s => s.Total).ThenBy(s => s.Set.Length).First();
        best = PreferComponents(scored, candidates, best, out var compoundNote);
        var bestMembers = best.Set.Select(i => candidates[i]).ToList();
        var detail = new SolveDetail();
        Evaluate(obs, bestMembers, boost, detail);

        var solution = new AntibodySetSolution
        {
            Antibodies = bestMembers
                .OrderByDescending(m => context.Suspected.TryGetValue("anti-" + m.Antigen, out var s) ? s : 0)
                .ThenBy(m => m.Antigen, StringComparer.Ordinal)
                .Select(m => "anti-" + m.Antigen).ToList(),
            Cost = Math.Round(best.Total, 3),
            ReactiveCells = obs.Count(o => o.Reactive),
            UnexplainedCells = detail.Unexplained,
            ConflictingCells = detail.Conflicts,
            StrengthEvidence = detail.Strength,
            AutocontrolHandling = observed.AutocontrolHandling,
            CombinationBoostGrades = boost,
            PhaseImplausibleCells = detail.PhaseImplausible,
            CompoundNote = compoundNote,
        };
        foreach (var m in bestMembers.Where(m => m.RuledOut))
            solution.RuledOutMembers.Add("anti-" + m.Antigen);
        var bestKey = best.Set.OrderBy(i => i).ToArray();
        foreach (var alt in scored
                     .Where(s => s.Total <= best.Total + AlternativeTolerance && !s.Set.OrderBy(i => i).SequenceEqual(bestKey))
                     .OrderBy(s => s.Total).ThenBy(s => s.Set.Length)
                     .Take(MaxAlternatives))
        {
            solution.Alternatives.Add(alt.Set.Select(i => "anti-" + candidates[i].Antigen).OrderBy(a => a, StringComparer.Ordinal).ToList());
            solution.AlternativeCosts.Add(Math.Round(alt.Total, 3));
        }
        if (settings.SolverStrengthUnmasking)
            FindMasked(obs, candidates, bestMembers, best.Evidence, detail, boost, solution);
        solution.CommonCombinations = CommonCombinationsIn(bestMembers.Select(m => m.Antigen).ToList());
        solution.Explanation = Explain(solution);
        return solution;
    }

    /// <summary>
    /// Compound Rh antigens explain a pattern only when no component does (<see cref="CompoundRhAntigens"/>): when
    /// the best set holds a compound (anti-f) and the same set with a component in its place (anti-e, or nothing
    /// when the component is already a member) costs at most <see cref="AlternativeTolerance"/> more, the
    /// component set is chosen and the reason recorded. A true anti-f, with nonreactive c+ f- or e+ f- cells, keeps
    /// the compound: the component set then carries conflicts that cost more than the tolerance.
    /// </summary>
    private static ScoredSet PreferComponents(List<ScoredSet> scored, List<Candidate> candidates, ScoredSet best, out string note)
    {
        note = string.Empty;
        static string Key(IEnumerable<int> set) => string.Join(",", set.OrderBy(i => i));
        var byKey = new Dictionary<string, ScoredSet>(StringComparer.Ordinal);
        foreach (var s in scored) byKey.TryAdd(Key(s.Set), s);
        var index = candidates.Select((c, i) => (c.Antigen, i)).ToDictionary(x => x.Antigen, x => x.i, StringComparer.Ordinal);
        var notes = new List<string>();
        for (int round = 0; round < MaxSetSize; round++)
        {
            ScoredSet? swap = null;
            string swapNote = string.Empty;
            foreach (var member in best.Set)
            {
                var compound = candidates[member].Antigen;
                if (!CompoundRhAntigens.Components.TryGetValue(compound, out var parts)) continue;
                foreach (var part in parts)
                {
                    if (!index.TryGetValue(part, out var p)) continue;
                    var key = Key(best.Set.Where(i => i != member).Append(p).Distinct());
                    if (!byKey.TryGetValue(key, out var alt) || alt.Total > best.Total + AlternativeTolerance) continue;
                    if (swap != null && alt.Total >= swap.Total) continue;
                    swap = alt;
                    swapNote = $"anti-{part} was chosen over anti-{compound}, a compound antigen ({string.Join(" + ", parts)} made in cis): " +
                               $"the set with anti-{part} explains the cells about as well (cost {alt.Total:0.0} against {best.Total:0.0}), " +
                               $"and every {compound}+ cell carries {part}. anti-{compound} is not excluded: a nonreactive {part}+ {compound}- cell would point to it.";
                }
            }
            if (swap == null) break;
            best = swap;
            notes.Add(swapNote);
        }
        note = string.Join(" ", notes);
        return best;
    }

    /// <summary>The set's total cost: evidence, priors, rule-out penalties, ordinary-score tie-breaker and the #16 discount.</summary>
    private static double Total(AnalysisContext context, List<Candidate> members, double evidence)
    {
        var antigens = members.Select(m => m.Antigen).ToList();
        return evidence + members.Sum(m => m.Prior + m.RuledOutPenalty)
               - ScoreWeight * members.Sum(m => m.RuledOut ? 0 : OrdinaryScore(context, "anti-" + m.Antigen))
               - CommonCombinationDiscount * CommonRhPairs.Count(p => antigens.Contains(p.A) && antigens.Contains(p.B));
    }

    /// <summary>The common combinations (#16) among the set's antigens, as "anti-X + anti-Y".</summary>
    private static List<string> CommonCombinationsIn(List<string> antigens) =>
        CommonCombinations.Where(p => antigens.Contains(p.A) && antigens.Contains(p.B))
            .Select(p => $"anti-{p.A} + anti-{p.B}").ToList();

    /// <summary>
    /// Strength-based unmasking (#10): antibodies not in the best set whose antigen sits on reactive
    /// cells the set explains, and whose addition explains grades the set cannot (no new conflicting
    /// cell, no newly explained cell, patient not typed positive, not ruled out).
    /// </summary>
    private static void FindMasked(List<Observation> obs, List<Candidate> candidates, List<Candidate> best,
        double bestEvidence, SolveDetail bestDetail, double boost, AntibodySetSolution solution)
    {
        if (bestDetail.Unexplained.Count > 0 && bestDetail.Unexplained.Count * 2 >= obs.Count(o => o.Reactive)) return;
        var bestEstimates = Estimates(obs, best);
        var found = new List<(Candidate C, double Gain, List<string> Lines)>();
        foreach (var c in candidates)
        {
            if (best.Contains(c) || c.RuledOut || c.PatientPositive) continue;
            // A compound Rh antigen (f beside anti-c) or the component of a compound member adds no specificity.
            if (CompoundRhAntigens.IsCompound(c.Antigen)) continue;
            if (best.Any(m => CompoundRhAntigens.Components.TryGetValue(m.Antigen, out var parts) && parts.Contains(c.Antigen))) continue;
            var with = best.Append(c).ToList();
            var d = new SolveDetail();
            var evidence = Evaluate(obs, with, boost, d) - MemberCost;
            var gain = bestEvidence - evidence;
            if (gain < UnmaskMinGain - 1e-9) continue;
            if (d.Conflicts.Count > bestDetail.Conflicts.Count || d.Unexplained.Count != bestDetail.Unexplained.Count) continue;
            // Every reactive cell carrying the antigen must also carry an antigen of the set: that is masking.
            bool masked = Enumerable.Range(0, obs.Count).Where(i => obs[i].Reactive && c.Present(i))
                .All(i => best.Any(m => m.Present(i)));
            if (!masked) continue;
            // The gain must come from cells carrying the antigen that react more strongly than the set allows.
            var lines = ExcessCells(obs, best, bestEstimates, c, boost);
            if (lines.Count == 0) continue;
            found.Add((c, gain, lines));
        }
        foreach (var (c, gain, all) in found.OrderByDescending(f => f.Gain).ThenBy(f => f.C.Antigen, StringComparer.Ordinal).Take(MaxMasked))
        {
            var antibody = "anti-" + c.Antigen;
            var lines = all.Take(3).ToList();
            solution.Masked[antibody] =
                $"Every reactive {c.Antigen}+ cell also carries {string.Join("/", best.Select(m => m.Antigen))}, but cells carrying both react " +
                $"more strongly than {string.Join(" + ", best.Select(m => "anti-" + m.Antigen))} alone predicts" +
                (lines.Count > 0 ? $" ({string.Join("; ", lines)})" : string.Empty) +
                $". Evidence suggests {antibody} may be masked; test {c.Antigen}+ cells negative for " +
                $"{string.Join(", ", best.Select(m => m.Antigen))} to confirm or exclude it.";
            solution.StrengthEvidence.AddRange(lines.Where(l => !solution.StrengthEvidence.Contains(l)));
        }
    }

    /// <summary>
    /// Reactive cells carrying <paramref name="c"/>'s antigen that react at least one grade more strongly
    /// than the set allows (its strongest member, plus the additive allowance when two members are present).
    /// </summary>
    private static List<string> ExcessCells(List<Observation> obs, List<Candidate> set,
        Dictionary<(string, Presence, int), double[]> est, Candidate c, double boost)
    {
        var lines = new List<string>();
        for (int i = 0; i < obs.Count; i++)
        {
            var o = obs[i];
            if (!o.Reactive || !c.Present(i)) continue;
            var present = set.Where(m => m.Present(i)).ToList();
            if (present.Count == 0) continue;
            var pred = new double[3];
            foreach (var m in present)
            {
                var e = est[(m.Antigen, m.State[i], o.TreatmentKey)];
                for (int p = 0; p < 3; p++) pred[p] = Math.Max(pred[p], e[p]);
            }
            double allowance = present.Count > 1 ? boost : 0;
            int phase = Enumerable.Range(0, 3).OrderByDescending(p => o.Grades[p] - pred[p]).First();
            if (o.Grades[phase] - pred[phase] - allowance >= 1)
                lines.Add($"{o.Label} reacts {Grade(o.Grades[phase])} at {PhaseName(phase)}, stronger than " +
                          $"{string.Join(" + ", present.Select(x => "anti-" + x.Antigen))} alone predicts ({Grade(pred[phase])}): anti-{c.Antigen} adds to it");
        }
        return lines;
    }

    /// <summary>
    /// Cells that are nonreactive, or nonreactive in a phase where other cells react (a cold
    /// antibody and a warm one together can leave every cell reactive in some phase).
    /// </summary>
    private static int NegativeObservations(List<Observation> obs)
    {
        var phaseReacts = Enumerable.Range(0, 3).Select(p => obs.Any(o => o.Grades[p] > 0)).ToArray();
        return obs.Count(o => !o.Reactive || Enumerable.Range(0, 3).Any(p => phaseReacts[p] && o.Grades[p] == 0));
    }

    /// <summary>The ordinary score of an antibody: suspected, else the second pass's remaining-cell score, else the whole-panel score.</summary>
    private static double OrdinaryScore(AnalysisContext context, string antibody) =>
        Math.Max(context.Suspected.TryGetValue(antibody, out var s) ? s
                 : context.AllScores.TryGetValue(antibody, out var a) ? a : 0,
                 context.ResidualFindings.Where(f => f.Antibody == antibody).Select(f => f.Score).DefaultIfEmpty(0).Max());

    private static IEnumerable<int[]> Subsets(int n, int maxSize)
    {
        for (int size = 1; size <= maxSize; size++)
        {
            var idx = Enumerable.Range(0, size).ToArray();
            while (true)
            {
                yield return (int[])idx.Clone();
                int k = size - 1;
                while (k >= 0 && idx[k] == n - size + k) k--;
                if (k < 0) break;
                idx[k]++;
                for (int j = k + 1; j < size; j++) idx[j] = idx[j - 1] + 1;
            }
        }
    }

    private sealed class SolveDetail
    {
        public List<string> Unexplained { get; } = new();
        public List<string> Conflicts { get; } = new();
        public List<string> Strength { get; } = new();
        public List<string> PhaseImplausible { get; } = new();
    }

    /// <summary>
    /// The evidence cost of a set (without priors). With <paramref name="detail"/>, also lists the
    /// unexplained, conflicting and strength-evidence cells. A cell carrying antigens of two or more
    /// members is predicted between the strongest member's grade and that grade plus
    /// <paramref name="boost"/> (additive strength model, #11); a grade inside the range costs nothing.
    /// </summary>
    private static double Evaluate(List<Observation> obs, List<Candidate> set, double boost, SolveDetail? detail)
    {
        var estimates = Estimates(obs, set);
        double cost = MemberCost * set.Count;
        // Variable-expression antigens: nonreactive antigen-positive cells and reactive ones, per member.
        var variableMisses = new double[set.Count];
        var variableHits = new double[set.Count];
        for (int i = 0; i < obs.Count; i++)
        {
            var o = obs[i];
            if (o.Reactive)
            {
                bool unknown = false;
                int present = 0;
                var pred = new double[3];
                foreach (var m in set)
                {
                    if (m.State[i] == Presence.Unknown) { unknown = true; continue; }
                    if (!m.Present(i)) continue;
                    present++;
                    var e = estimates[(m.Antigen, m.State[i], o.TreatmentKey)];
                    for (int p = 0; p < 3; p++) pred[p] = Math.Max(pred[p], e[p]);
                }
                if (present == 0)
                {
                    if (!unknown)
                    {
                        cost += UnexplainedCost * o.Weight;
                        detail?.Unexplained.Add($"{o.Label} ({o.GradeText})");
                    }
                    continue;
                }
                if (set.Where(m => m.Present(i)).All(m => PhaseImplausible(m, o)))
                {
                    cost += PhaseImplausibleCost * o.Weight;
                    detail?.PhaseImplausible.Add($"{o.Label} ({PhaseText(o)}) is explained only by " +
                        $"{string.Join(" + ", set.Where(m => m.Present(i)).Select(m => "anti-" + m.Antigen))}, " +
                        $"{PhaseReason(set.First(m => m.Present(i)).Phase)}");
                }
                for (int k = 0; k < set.Count; k++)
                    if (set[k].Variable && set[k].Present(i)) variableHits[k] += o.Weight;
                double extra = present > 1 ? boost : 0;
                double misfit = 0;
                for (int p = 0; p < 3; p++)
                {
                    var g = o.Grades[p];
                    if (g < pred[p]) misfit += pred[p] - g;
                    // A member whose antigen cannot be read on this cell (Lewis on ficin) may add to the grade.
                    else if (g > pred[p] + extra && !unknown) misfit += g - pred[p] - extra;
                }
                cost += StrengthCost * misfit * o.Weight;
                if (detail != null && present > 1)
                    AddStrengthEvidence(o, i, set, estimates, detail);
            }
            else
            {
                for (int k = 0; k < set.Count; k++)
                {
                    var m = set[k];
                    if (!m.Present(i)) continue;
                    if (m.Variable)
                    {
                        // Counted whatever the other cells' grades: a variable-expression antigen whose
                        // positive cells are mostly nonreactive is not explained by weak expression.
                        variableMisses[k] += o.Weight;
                        detail?.Conflicts.Add($"{o.Label} nonreactive, {m.Antigen}+ (variable expression)");
                    }
                    else if (m.Homozygous(i))
                    {
                        cost += ConflictCost * o.Weight;
                        detail?.Conflicts.Add($"{o.Label} nonreactive, {m.Antigen}+");
                    }
                    else if (estimates[(m.Antigen, m.State[i], o.TreatmentKey)].Any(g => g > 0.25))
                    {
                        cost += DosageConflictCost * m.HetConflictScale * o.Weight;
                    }
                }
            }
        }
        // Up to as many misses as reactive antigen-positive cells cost little (weak expression); beyond that
        // each costs a full conflict.
        for (int k = 0; k < set.Count; k++)
        {
            if (variableMisses[k] <= 0) continue;
            var allowed = Math.Min(variableMisses[k], variableHits[k]);
            cost += VariableConflictCost * set[k].HetConflictScale * allowed + ConflictCost * (variableMisses[k] - allowed);
        }
        return cost;
    }

    /// <summary>
    /// Expected grade per phase for each member, presence state and treatment: the median over the
    /// cells only that member can explain, or, with no such cell, the weakest of its reactive cells
    /// (its own grade cannot be stronger than any cell it is on, since a cell shows at least the
    /// strongest antibody).
    /// </summary>
    private static Dictionary<(string, Presence, int), double[]> Estimates(List<Observation> obs, List<Candidate> set)
    {
        var est = new Dictionary<(string, Presence, int), double[]>();
        foreach (var m in set)
        {
            foreach (var group in Enumerable.Range(0, obs.Count)
                         .Where(m.Present)
                         .GroupBy(i => (m.State[i], obs[i].TreatmentKey)))
            {
                var isolated = group.Where(i => set.All(o => o == m || !o.Present(i))).ToList();
                var e = new double[3];
                for (int p = 0; p < 3; p++)
                {
                    e[p] = isolated.Count > 0
                        ? Median(isolated.Select(i => obs[i].Grades[p]))
                        : group.Min(i => obs[i].Grades[p]);
                }
                est[(m.Antigen, group.Key.Item1, group.Key.TreatmentKey)] = e;
            }
        }
        return est;
    }

    private static double Median(IEnumerable<double> values)
    {
        var v = values.OrderBy(x => x).ToList();
        return v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
    }

    /// <summary>Records a reactive cell whose grade only the full set reproduces: each other member alone predicts less.</summary>
    private static void AddStrengthEvidence(Observation o, int i, List<Candidate> set,
        Dictionary<(string, Presence, int), double[]> est, SolveDetail detail)
    {
        var present = set.Where(m => m.Present(i)).ToList();
        if (present.Count < 2) return;
        foreach (var m in present)
        {
            var others = present.Where(x => x != m).ToList();
            var withoutM = new double[3];
            foreach (var x in others)
            {
                var e = est[(x.Antigen, x.State[i], o.TreatmentKey)];
                for (int p = 0; p < 3; p++) withoutM[p] = Math.Max(withoutM[p], e[p]);
            }
            int phase = Enumerable.Range(0, 3).OrderByDescending(p => o.Grades[p] - withoutM[p]).First();
            if (o.Grades[phase] - withoutM[phase] >= 1)
            {
                detail.Strength.Add(
                    $"{o.Label} reacts {Grade(o.Grades[phase])} at {PhaseName(phase)}, stronger than " +
                    $"{string.Join(" + ", others.Select(x => "anti-" + x.Antigen))} alone predicts ({Grade(withoutM[phase])}): " +
                    $"anti-{m.Antigen} adds to it");
                return;
            }
        }
    }

    /// <summary>"IS 0, AHG 2+" style text of the phases that were read.</summary>
    private static string PhaseText(Observation o) =>
        $"IS/RT {Grade(o.Grades[0])}, 37 °C {Grade(o.Grades[1])}, AHG {Grade(o.Grades[2])}";

    private static string PhaseReason(ExpectedPhase phase) => phase == ExpectedPhase.Cold
        ? "a cold-reacting antibody not expected to react at 37 °C or AHG with IS/RT negative"
        : "an IgG antibody not expected to react only at IS/RT with AHG negative";

    private static string PhaseName(int p) => p switch { 0 => "IS/RT", 1 => "37 °C", _ => "AHG" };

    private static string Grade(double g) => g switch
    {
        <= 0 => "0",
        < 1 => "w+",
        _ => $"{Math.Round(g):0}+",
    };

    // ── Priors ────────────────────────────────────────────────────────────

    private sealed record Typing(Dictionary<string, string> Antigens, bool Usable);

    private static Typing PatientTyping(AnalysisContext context)
    {
        if (context.Db?.GetSpecimen(context.SpecimenId) is not Specimen specimen
            || string.IsNullOrWhiteSpace(specimen.Phenotype))
            return new Typing(new Dictionary<string, string>(StringComparer.Ordinal), false);
        var settings = context.Settings;
        var transfusion = TransfusionContext.Assess(
            specimen.TransfusionStatus, specimen.LastTransfusionDate, specimen.CreatedDate,
            settings.RecentTransfusionWindowDays, specimen.Phenotype, specimen.Notes, specimen.TransfusionProducts);
        var typing = PatientTypingParser.Parse(specimen.Phenotype, specimen.PreviousAntibodies, specimen.Notes,
            specimen.Genotype, transfusion);
        return new Typing(typing.Antigens, !typing.PhenotypeUnreliable);
    }

    /// <summary>
    /// A small cost added to a set member: how often the alloantibody occurs (the shared prevalence model), compound Rh antigens
    /// last, and the patient's own typing when it is usable.
    /// </summary>
    private static double Prior(string ag, Typing typing, AntibodyPrevalenceModel prevalence)
    {
        double p = prevalence.SolverCost("anti-" + ag);
        if (CompoundRhAntigens.IsCompound(ag)) p += 0.3;
        if (typing.Usable && typing.Antigens.TryGetValue(ag, out var v))
        {
            if (v == "+") p += 1.5;
            else if (v == "-") p -= 0.05;
        }
        return p;
    }

    // ── Apply ─────────────────────────────────────────────────────────────

    private static void Apply(AnalysisContext context, AntibodySetSolution solution)
    {
        var obs = Observe(context).Items;
        var memberAntigens = solution.Antibodies.Select(a => a[5..]).ToList();
        int required = AnalysisRules.IdentificationCellCount(context.Settings);
        var threshold = context.Settings.ProbabilityThreshold;
        var baseline = solution.AutocontrolHandling.Length > 0
            ? $" The reactive autocontrol was handled as follows: {solution.AutocontrolHandling}; confirm with an adsorbed aliquot."
            : string.Empty;

        foreach (var antibody in solution.Antibodies)
        {
            if (context.Suspected.ContainsKey(antibody)) continue;
            if (solution.RuledOutMembers.Contains(antibody)) continue; // never re-added here: the reconsideration stage decides
            var ag = antibody[5..];
            var others = memberAntigens.Where(m => m != ag).ToList();
            var (pw, pwo, nw, nwo, posCells, negCells) = Remaining(context, obs, ag, others);
            double score;
            string how;
            if (pw > 0)
            {
                var p = AnalysisRules.FisherExactOneSided((int)Math.Round(pw), (int)Math.Round(pwo), (int)Math.Round(nw), (int)Math.Round(nwo));
                score = Math.Round((AnalysisRules.FisherComponent(p) + pw / (pw + pwo)) / 2, 3);
                how = $"scored on the cells no other antibody of the set explains ({(int)Math.Round(pw)} reactive {ag}+ cell(s) there)";
            }
            else
            {
                score = 0;
                how = $"every {ag}+ cell also carries {string.Join("/", others)}; it is needed only for the reaction strengths";
            }
            // A member found only by the solver ranks below the members the ordinary scores found.
            var scoredMembers = solution.Antibodies.Where(context.Suspected.ContainsKey).Select(a => context.Suspected[a]).ToList();
            if (scoredMembers.Count > 0) score = Math.Min(score, scoredMembers.Min() - 0.005);
            score = Math.Max(Math.Round(threshold + 0.02, 3), Math.Min(Math.Round(score, 3), 0.95));
            context.Suspected[antibody] = score;
            context.SuspectedStatistics[antibody] = new SuspectedStatistics
            {
                CombinedScore = score,
                PatternScore = pw + pwo > 0 ? Math.Round(pw / (pw + pwo), 4) : 0,
                PositiveAgPositiveCount = posCells,
                NegativeAgNegativeCount = negCells,
                IdentificationRequired = required,
                MeetsIdentificationRule = false, // the identification-rule stage decides
                RankNote = $"Added by the multiple-antibody solver as part of {solution.Display}: {how}. " +
                           $"Test {ag}+ cells negative for {string.Join(", ", others.DefaultIfEmpty("the other antigens"))} to confirm." + baseline,
            };
            solution.Added.Add(antibody);
        }

        // Rank the suspected antibodies the set fully explains just below it.
        var unexplainedObs = obs.Where(o => o.Reactive
            && memberAntigens.All(m => StateOf(context, o, m) is Presence.Absent)).ToList();
        var placed = solution.Antibodies.Where(context.Suspected.ContainsKey).ToList();
        double floor = placed.Count > 0 ? placed.Min(a => context.Suspected[a]) : 1.0;
        if (placed.Count > 0) floor = ApplyMasked(context, solution, obs, required, floor);
        // Compound Rh antigens go last: they explain a pattern only when no single antigen does. Then, as
        // the panel cannot tell them apart, the commoner alloantibody first (the shared prevalence model),
        // and linked passengers (#15: C beside anti-D, S beside anti-M, P1/Xga/Leb) after the antibodies the
        // set explains only by chance, since their fit comes from travelling with a member's antigen.
        var demotable = new List<(string Antibody, double Score, bool Compound, List<string> ExplainedBy, List<string> Linked)>();
        foreach (var (antibody, score) in context.Suspected)
        {
            if (solution.Antibodies.Contains(antibody) || solution.Masked.ContainsKey(antibody) || placed.Count == 0) continue;
            var ag = antibody[5..];
            if (!AntigenConstants.IsKnown(ag)) continue;
            if (unexplainedObs.Any(o => StateOf(context, o, ag) is Presence.Heterozygous or Presence.Homozygous or Presence.Enhanced)) continue;
            var explainedBy = ExplainedBy(context, obs, ag, memberAntigens);
            var linked = explainedBy.Where(m => HaplotypeLinkage.Linked(ag, m)).ToList();
            demotable.Add((antibody, score, CompoundRhAntigens.IsCompound(ag), explainedBy, linked));
        }
        foreach (var (antibody, score, _, explainedBy, linked) in demotable
                     .OrderBy(d => d.Compound).ThenBy(d => context.Prevalence.FrequencyOf(d.Antibody))
                     .ThenBy(d => d.Linked.Count > 0)
                     .ThenByDescending(d => d.Score).ThenBy(d => d.Antibody, StringComparer.Ordinal))
        {
            var ag = antibody[5..];
            // Each one ranks below the set and below the one before it (compound antigens come last).
            var capped = Math.Round(Math.Min(score, floor - 0.01), 3);
            floor = capped;
            var alternative = solution.Alternatives.Any(alt => alt.Contains(antibody));
            var reason = $"Every reactive {ag}+ cell is explained by {solution.Display}" +
                         (explainedBy.Count > 0 && explainedBy.Count < memberAntigens.Count
                             ? $" ({string.Join(", ", explainedBy.Select(a => "anti-" + a))} on those cells)" : string.Empty) +
                         (linked.Count > 0
                             ? $"; {antibody} is explained by {string.Join(" + ", linked.Select(a => "anti-" + a))} ({string.Join("; ", linked.Select(m => HaplotypeLinkage.Describe(ag, m)))})"
                             : string.Empty) +
                         (alternative
                             ? $"; {antibody} fits the cells about as well in another set, so it is not excluded and selected cells would separate them."
                             : $"; {antibody} is not needed to explain the panel. It is not excluded (no rule-out).");
            solution.Demoted[antibody] = reason;
            if (context.SuspectedStatistics.TryGetValue(antibody, out var stExplained))
            {
                stExplained.ExplainedBy = explainedBy.Select(a => "anti-" + a).ToList();
                stExplained.LinkedTo = linked.Select(a => "anti-" + a).ToList();
            }
            if (score <= capped + 0.0005) continue;
            context.Suspected[antibody] = capped;
            if (context.SuspectedStatistics.TryGetValue(antibody, out var st))
            {
                st.UnadjustedScore ??= st.CombinedScore;
                st.CombinedScore = capped;
                st.RankNote = CompoundRhAntigens.AppendNote(st.RankNote, $"Ranked below {solution.Display}. {reason}");
            }
        }

        solution.Applied = true;
        solution.Explanation = Explain(solution);
    }

    /// <summary>The members whose antigen is on the reactive cells carrying <paramref name="ag"/> (all of them, or the fewest that cover them).</summary>
    private static List<string> ExplainedBy(AnalysisContext context, List<Observation> obs, string ag, List<string> members)
    {
        var cells = obs.Where(o => o.Reactive && StateOf(context, o, ag) is Presence.Heterozygous or Presence.Homozygous or Presence.Enhanced).ToList();
        if (cells.Count == 0) return new List<string>();
        foreach (var m in members)
            if (cells.All(o => StateOf(context, o, m) is Presence.Heterozygous or Presence.Homozygous or Presence.Enhanced))
                return new List<string> { m };
        return members.Where(m => cells.Any(o => StateOf(context, o, m) is Presence.Heterozygous or Presence.Homozygous or Presence.Enhanced)).ToList();
    }

    /// <summary>
    /// The cell counts for one antigen: weights on the cells no other member explains (for the
    /// remaining-cell score), and distinct reactive antigen-positive and nonreactive antigen-negative
    /// cells as entered (for the identification rule).
    /// </summary>
    private static (double Pw, double Pwo, double Nw, double Nwo, int PosCells, int NegCells) Remaining(
        AnalysisContext context, List<Observation> obs, string ag, List<string> others)
    {
        double pw = 0, pwo = 0, nw = 0, nwo = 0;
        var posCells = new HashSet<(int, string)>();
        var negCells = new HashSet<(int, string)>();
        foreach (var o in obs)
        {
            var st = StateOf(context, o, ag);
            if (st == Presence.Unknown) continue;
            bool present = st != Presence.Absent;
            if (o.Reactive && present) posCells.Add((o.Ctx.Run.PanelId, o.Cell.CellNumber));
            if (o.RawNegative && !present) negCells.Add((o.Ctx.Run.PanelId, o.Cell.CellNumber));
            // Remaining-cell evidence: cells no other member of the set can explain.
            if (others.Any(x => StateOf(context, o, x) is Presence.Heterozygous or Presence.Homozygous or Presence.Enhanced)) continue;
            if (o.Reactive && present) pw += o.Weight;
            else if (o.Reactive) pwo += o.Weight;
            else if (present) nw += o.Weight;
            else nwo += o.Weight;
        }
        return (pw, pwo, nw, nwo, posCells.Count, negCells.Count);
    }

    /// <summary>
    /// Suspects each possibly masked antibody (#10) just below the set and above the antibodies the set
    /// fully explains, with the reason. It cannot meet the identification rule until it is shown on cells
    /// without the set's antigens (<see cref="SuspectedStatistics.MaskedBy"/>). Returns the new floor.
    /// </summary>
    private static double ApplyMasked(AnalysisContext context, AntibodySetSolution solution, List<Observation> obs, int required, double floor)
    {
        if (solution.Masked.Count == 0) return floor;
        var members = solution.Antibodies.Where(a => !solution.RuledOutMembers.Contains(a)).ToList();
        var threshold = context.Settings.ProbabilityThreshold;
        foreach (var (antibody, reason) in solution.Masked)
        {
            var ag = antibody[5..];
            var score = Math.Round(Math.Max(threshold + 0.005, floor - 0.005), 3);
            floor = score;
            if (context.SuspectedStatistics.TryGetValue(antibody, out var existing))
            {
                existing.MaskedBy = members.ToList();
                existing.RankNote = CompoundRhAntigens.AppendNote(existing.RankNote, reason);
                if (context.Suspected.TryGetValue(antibody, out var current) && current > score)
                {
                    context.Suspected[antibody] = score;
                    existing.UnadjustedScore ??= existing.CombinedScore;
                    existing.CombinedScore = score;
                }
                else if (context.Suspected.TryGetValue(antibody, out var lower)) floor = lower;
                continue;
            }
            var (_, _, _, _, posCells, negCells) = Remaining(context, obs, ag, new List<string>());
            context.Suspected[antibody] = score;
            context.SuspectedStatistics[antibody] = new SuspectedStatistics
            {
                CombinedScore = score,
                PositiveAgPositiveCount = posCells,
                NegativeAgNegativeCount = negCells,
                IdentificationRequired = required,
                MeetsIdentificationRule = false,
                MaskedBy = members.ToList(),
                RankNote = reason,
            };
            solution.Added.Add(antibody);
        }
        return floor;
    }

    private static string Explain(AntibodySetSolution s)
    {
        var parts = new List<string>
        {
            $"Multiple-antibody solver: {s.Display} explains {s.ReactiveCells - s.UnexplainedCells.Count} of {s.ReactiveCells} reactive cell(s)" +
            (s.ConflictingCells.Count > 0 ? $", with {s.ConflictingCells.Count} conflicting nonreactive cell(s) ({string.Join("; ", s.ConflictingCells.Take(4))})" : ", with no conflicting nonreactive cell") + ".",
        };
        if (s.AutocontrolHandling.Length > 0)
            parts.Add($"The autocontrol reacts, so the solver used the {s.AutocontrolHandling}; confirm with an adsorbed aliquot.");
        if (s.UnexplainedCells.Count > 0)
            parts.Add($"Not explained: {string.Join("; ", s.UnexplainedCells.Take(6))}.");
        if (s.PhaseImplausibleCells.Count > 0)
            parts.Add($"Phase: {string.Join("; ", s.PhaseImplausibleCells.Take(4))}" +
                      (s.PhaseImplausibleCells.Count > 4 ? $" ({s.PhaseImplausibleCells.Count} cells in all)" : string.Empty) +
                      ". Consider another antibody, or confirm the phase of reactivity.");
        if (s.CompoundNote.Length > 0)
            parts.Add(s.CompoundNote);
        if (s.StrengthEvidence.Count > 0)
            parts.Add($"Reaction strength: {string.Join("; ", s.StrengthEvidence.Take(4))}.");
        if (s.Alternatives.Count > 0)
            parts.Add($"About as good: {string.Join("; ", s.Alternatives.Select(a => string.Join(" + ", a)))}.");
        if (s.CommonCombinations.Count > 0)
            parts.Add($"Common combination: {string.Join("; ", s.CommonCombinations)}.");
        if (s.RuledOutMembers.Count > 0)
            parts.Add($"The best-fitting set includes {string.Join(", ", s.RuledOutMembers)}, which {(s.RuledOutMembers.Count == 1 ? "is" : "are")} ruled out; " +
                      "it is not added to the suspected list here. Review the rule-out cells and consider retesting them.");
        if (s.Masked.Count > 0)
            parts.Add($"Possibly masked: {string.Join(" ", s.Masked.Values)}");
        if (s.Added.Count > 0)
            parts.Add($"Added to the suspected list: {string.Join(", ", s.Added)}.");
        if (s.Demoted.Count > 0)
            parts.Add($"Ranked below the set (not excluded): {string.Join(", ", s.Demoted.Keys)}.");
        parts.Add("Evidence for review, not a diagnosis; confirm each antibody with selected cells.");
        return string.Join(" ", parts);
    }
}
