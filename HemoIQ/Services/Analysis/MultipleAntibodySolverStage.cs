using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 6. Multiple-antibody solver: searches for the smallest set of antibodies (at most
/// <see cref="MaxSetSize"/>) that explains every reactive cell, the way a technologist works a
/// mixture. Only antibodies that are not ruled out take part. Each set is scored on
/// <list type="bullet">
/// <item>reactive cells carrying none of its antigens (unexplained),</item>
/// <item>nonreactive cells carrying one of its antigens that should have reacted (conflicts;
/// heterozygous cells cost less, and nothing when the antibody shows dosage),</item>
/// <item>reaction strength per phase (cold IS/RT, 37 °C, AHG/IAT): each antibody's grade is read
/// from the cells only it can explain, homozygous and heterozygous apart, and a cell reacting
/// more strongly than the set predicts (an R2R2 cell 3+ where anti-c gives 2+) needs another
/// antibody (grade-strength discrimination and cold/warm phase behaviour),</item>
/// <item>the set size, and small priors: how often each alloantibody occurs, compound Rh antigens
/// last, and the patient's own typing (an antigen the patient carries is unlikely; Lewis
/// antibodies come from Le(a-b-) patients).</item>
/// </list>
/// The best set is applied: members not yet suspected are added, and suspected antibodies the
/// set fully explains are ranked just below it (not removed, not excluded; the reason is recorded).
/// Compound Rh antigens are then ranked below the component that explains them. Nothing is
/// ruled out or confirmed here. Skipped with a reactive autocontrol or fewer than two nonreactive cells.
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
    private const double AlternativeTolerance = 0.25;
    /// <summary>Tie-breaker: sets whose members score well on all cells (Fisher and pattern) are preferred.</summary>
    private const double ScoreWeight = 0.3;
    /// <summary>Least share of the reactive cells the best set must explain before it changes the ranking.</summary>
    private const double MinExplainedShare = 0.8;

    /// <summary>Antigens of widely variable expression: a nonreactive positive cell is expected.</summary>
    private static readonly HashSet<string> VariableExpression = new(StringComparer.Ordinal) { "P1", "Xga", "Lea", "Leb" };

    /// <summary>The commonest alloantibodies in transfused and pregnant patients (no prior penalty).</summary>
    private static readonly HashSet<string> CommonAlloantibodies = new(StringComparer.Ordinal)
    {
        "D", "C", "c", "E", "K", "Fya", "Jka", "M", "Lea"
    };

    /// <summary>Less common, but routinely seen.</summary>
    private static readonly HashSet<string> LessCommonAlloantibodies = new(StringComparer.Ordinal)
    {
        "e", "S", "s", "Jkb", "Fyb", "Leb", "N", "P1", "Cw", "Kpa"
    };

    public string Name => "MultipleAntibodySolver";

    public string Execute(AnalysisContext context)
    {
        var solution = Solve(context);
        context.AntibodySolution = solution;
        if (solution != null && solution.ReactiveCells > 0
            && solution.UnexplainedCells.Count <= solution.ReactiveCells * (1 - MinExplainedShare))
            Apply(context, solution);
        var compound = CompoundRhAntigens.Apply(context, solution);
        if (solution == null)
            return "not applicable" + (compound > 0 ? $"; {compound} compound Rh antigen(s) ranked below their component" : "");
        return $"best set {solution.Display} ({solution.ReactiveCells - solution.UnexplainedCells.Count}/{solution.ReactiveCells} reactive cells explained)" +
               (solution.Added.Count > 0 ? $", added {string.Join(", ", solution.Added)}" : "") +
               (solution.Demoted.Count > 0 ? $", {solution.Demoted.Count} ranked below the set" : "") +
               (compound > 0 ? $", {compound} compound Rh antigen(s) ranked below their component" : "");
    }

    // ── Observations ──────────────────────────────────────────────────────

    private enum Presence : byte { Unknown, Absent, Heterozygous, Homozygous }

    private sealed class Observation
    {
        public required RunContext Ctx { get; init; }
        public required PanelCell Cell { get; init; }
        public required string Label { get; init; }
        public bool Reactive { get; init; }
        /// <summary>Strength per phase: cold (IS/RT), 37 °C, IAT (AHG and IAT-like extras).</summary>
        public required double[] Grades { get; init; }
        public double Weight { get; init; }
        public int TreatmentKey { get; init; }
        public string GradeText { get; init; } = string.Empty;
    }

    private sealed class Candidate
    {
        public required string Antigen { get; init; }
        public required Presence[] State { get; init; }
        public bool Homozygous(int i) => State[i] == Presence.Homozygous;
        public bool Present(int i) => State[i] is Presence.Heterozygous or Presence.Homozygous;
        public double Prior { get; set; }
        public bool Dosage { get; init; }
        public bool Variable { get; init; }
    }

    private static List<Observation> Observe(AnalysisContext context)
    {
        var list = new List<Observation>();
        var byRun = ResidualAntibodyStage.WithoutDttResolvedPanreactivity(context.ScoringByRun, context.Contexts);
        var names = context.PanelNamesByPanel();
        foreach (var (runId, reactions) in byRun)
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
            if (context.PanreactiveUntreatedRunIds.Contains(runId)) continue;
            var cells = context.CellsByNumber(ctx.Run.PanelId);
            var where = string.IsNullOrWhiteSpace(ctx.Run.DisplayLabel)
                ? names[ctx.Run.PanelId] : $"{names[ctx.Run.PanelId]}, {ctx.Run.DisplayLabel}";
            foreach (var rxn in reactions)
            {
                if (rxn.CellNumber == "AC" || !cells.TryGetValue(rxn.CellNumber, out var cell)) continue;
                bool pos = ctx.IsPositive(rxn);
                if (!pos && !ctx.IsNegative(rxn)) continue;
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
                list.Add(new Observation
                {
                    Ctx = ctx,
                    Cell = cell,
                    Label = $"{where} cell {rxn.CellNumber}",
                    Reactive = pos,
                    Grades = grades,
                    Weight = ctx.EvidenceWeight,
                    TreatmentKey = (int)ctx.Run.CellTreatment * 16 + (int)ctx.Run.SerumTreatment,
                    GradeText = $"{rxn.IS}/{rxn.C37}/{rxn.AHG}",
                });
            }
        }
        return list;
    }

    private static double Strength(RunContext ctx, Reaction rxn, string phase) =>
        ReactionGrade.Strength(ctx.GetInterpretedPhaseValue(rxn, phase));

    private static Presence StateOf(AnalysisContext context, Observation o, string ag)
    {
        if (!o.Ctx.TypesAntigen(ag) || !o.Cell.HasTypedAntigen(ag)) return Presence.Unknown;
        if (context.ExcludedFromOrdinaryScores(o.Ctx, "anti-" + ag)) return Presence.Unknown;
        if (!o.Ctx.IsAntigenPresent(o.Cell, ag)) return Presence.Absent;
        if (o.Ctx.GetAntigenEffect(ag) == AntigenEffect.Weakened) return Presence.Heterozygous;
        return !AntigenConstants.AntitheticalPairs.ContainsKey(ag) || o.Cell.IsHomozygousFor(ag)
            ? Presence.Homozygous : Presence.Heterozygous;
    }

    // ── Search ────────────────────────────────────────────────────────────

    /// <summary>Finds the best set, or null when the solver does not apply.</summary>
    private static AntibodySetSolution? Solve(AnalysisContext context)
    {
        if (ReactiveAutocontrol(context)) return null;
        var obs = Observe(context);
        if (!obs.Any(o => o.Reactive) || NegativeObservations(obs) < 2) return null;

        var typing = PatientTyping(context);
        var candidates = new List<Candidate>();
        foreach (var ag in context.Antigens)
        {
            if (!AntigenConstants.IsKnown(ag)) continue;
            var antibody = "anti-" + ag;
            if (context.RuledOut.ContainsKey(antibody) && !context.Suspected.ContainsKey(antibody)) continue;
            var state = obs.Select(o => StateOf(context, o, ag)).ToArray();
            bool coversReactive = false, hasUntreatedNegative = false;
            for (int i = 0; i < obs.Count; i++)
            {
                if (obs[i].Reactive && state[i] is Presence.Heterozygous or Presence.Homozygous) coversReactive = true;
                if (state[i] == Presence.Absent && obs[i].Ctx.Run.CellTreatment == CellTreatment.None) hasUntreatedNegative = true;
            }
            if (!coversReactive || !hasUntreatedNegative) continue;
            candidates.Add(new Candidate
            {
                Antigen = ag,
                State = state,
                Dosage = AntigenConstants.AntitheticalPairs.ContainsKey(ag),
                Variable = VariableExpression.Contains(ag),
                Prior = Prior(ag, typing),
            });
        }
        if (candidates.Count == 0) return null;

        // Keep the candidates that explain the most reactive cells with the fewest conflicts.
        candidates = candidates
            .OrderByDescending(c => Enumerable.Range(0, obs.Count).Sum(i =>
                obs[i].Reactive && c.Present(i) ? 1.0 : !obs[i].Reactive && c.Homozygous(i) && !c.Variable ? -1.0 : 0))
            .ThenBy(c => c.Antigen, StringComparer.Ordinal)
            .Take(MaxCandidates)
            .ToList();

        var scored = new List<(int[] Set, double Evidence, double Total)>();
        foreach (var set in Subsets(candidates.Count, Math.Min(MaxSetSize, candidates.Count)))
        {
            var evidence = Evaluate(obs, set.Select(i => candidates[i]).ToList(), null);
            var total = evidence + set.Sum(i => candidates[i].Prior)
                        - ScoreWeight * set.Sum(i => OrdinaryScore(context, "anti-" + candidates[i].Antigen));
            scored.Add((set, evidence, total));
        }
        var best = scored.OrderBy(s => s.Total).ThenBy(s => s.Set.Length).First();
        var members = best.Set.Select(i => candidates[i]).ToList();
        var detail = new SolveDetail();
        Evaluate(obs, members, detail);

        var solution = new AntibodySetSolution
        {
            Antibodies = members
                .OrderByDescending(m => context.Suspected.TryGetValue("anti-" + m.Antigen, out var s) ? s : 0)
                .ThenBy(m => m.Antigen, StringComparer.Ordinal)
                .Select(m => "anti-" + m.Antigen).ToList(),
            Cost = Math.Round(best.Total, 3),
            ReactiveCells = obs.Count(o => o.Reactive),
            UnexplainedCells = detail.Unexplained,
            ConflictingCells = detail.Conflicts,
            StrengthEvidence = detail.Strength,
        };
        solution.Alternatives = scored
            .Where(s => s.Set.Length == best.Set.Length && s.Evidence <= best.Evidence + AlternativeTolerance
                        && !s.Set.OrderBy(i => i).SequenceEqual(best.Set.OrderBy(i => i)))
            .OrderBy(s => s.Total)
            .Take(3)
            .Select(s => s.Set.Select(i => "anti-" + candidates[i].Antigen).OrderBy(a => a, StringComparer.Ordinal).ToList())
            .ToList();
        solution.Explanation = Explain(solution);
        return solution;
    }

    /// <summary>
    /// Cells that are nonreactive, or nonreactive in a phase where other cells react (a cold
    /// antibody and a warm one together can leave every cell reactive in some phase).
    /// </summary>
    private static bool ReactiveAutocontrol(AnalysisContext context) =>
        context.ScoringByRun.Any(kv => context.Contexts.TryGetValue(kv.Key, out var ctx)
                                && kv.Value.Any(r => string.Equals(r.CellNumber, "AC", StringComparison.OrdinalIgnoreCase) && ctx.IsPositive(r)));

    private static int NegativeObservations(List<Observation> obs)
    {
        var phaseReacts = Enumerable.Range(0, 3).Select(p => obs.Any(o => o.Grades[p] > 0)).ToArray();
        return obs.Count(o => !o.Reactive || Enumerable.Range(0, 3).Any(p => phaseReacts[p] && o.Grades[p] == 0));
    }

    private static double OrdinaryScore(AnalysisContext context, string antibody) =>
        context.Suspected.TryGetValue(antibody, out var s) ? s
        : context.AllScores.TryGetValue(antibody, out var a) ? a : 0;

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
    }

    /// <summary>
    /// The evidence cost of a set (without priors). With <paramref name="detail"/>, also lists the
    /// unexplained, conflicting and strength-evidence cells.
    /// </summary>
    private static double Evaluate(List<Observation> obs, List<Candidate> set, SolveDetail? detail)
    {
        var estimates = Estimates(obs, set);
        double cost = MemberCost * set.Count;
        for (int i = 0; i < obs.Count; i++)
        {
            var o = obs[i];
            if (o.Reactive)
            {
                bool any = false, unknown = false;
                var pred = new double[3];
                foreach (var m in set)
                {
                    if (m.State[i] == Presence.Unknown) { unknown = true; continue; }
                    if (!m.Present(i)) continue;
                    any = true;
                    var e = estimates[(m.Antigen, m.Homozygous(i), o.TreatmentKey)];
                    for (int p = 0; p < 3; p++) pred[p] = Math.Max(pred[p], e[p]);
                }
                if (!any)
                {
                    if (!unknown)
                    {
                        cost += UnexplainedCost * o.Weight;
                        detail?.Unexplained.Add($"{o.Label} ({o.GradeText})");
                    }
                    continue;
                }
                double misfit = 0;
                for (int p = 0; p < 3; p++) misfit += Math.Abs(o.Grades[p] - pred[p]);
                cost += StrengthCost * misfit * o.Weight;
                if (detail != null && set.Count > 1)
                    AddStrengthEvidence(o, i, set, estimates, detail);
            }
            else
            {
                foreach (var m in set)
                {
                    if (!m.Present(i)) continue;
                    if (m.Homozygous(i) && !m.Variable)
                    {
                        cost += ConflictCost * o.Weight;
                        detail?.Conflicts.Add($"{o.Label} nonreactive, {m.Antigen}+");
                    }
                    else if (estimates[(m.Antigen, m.Homozygous(i), o.TreatmentKey)].Any(g => g > 0.25))
                    {
                        cost += (m.Variable ? DosageConflictCost / 2 : DosageConflictCost) * o.Weight;
                    }
                }
            }
        }
        return cost;
    }

    /// <summary>
    /// Expected grade per phase for each member, zygosity and treatment: the median over the cells
    /// only that member can explain, or, with no such cell, the weakest of its cells (its own grade
    /// cannot be stronger than any cell it is on, since a cell shows the strongest antibody).
    /// </summary>
    private static Dictionary<(string, bool, int), double[]> Estimates(List<Observation> obs, List<Candidate> set)
    {
        var est = new Dictionary<(string, bool, int), double[]>();
        foreach (var m in set)
        {
            foreach (var group in Enumerable.Range(0, obs.Count)
                         .Where(m.Present)
                         .GroupBy(i => (m.Homozygous(i), obs[i].TreatmentKey)))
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
        Dictionary<(string, bool, int), double[]> est, SolveDetail detail)
    {
        var present = set.Where(m => m.Present(i)).ToList();
        if (present.Count < 2) return;
        foreach (var m in present)
        {
            var others = present.Where(x => x != m).ToList();
            var withoutM = new double[3];
            foreach (var x in others)
            {
                var e = est[(x.Antigen, x.Homozygous(i), o.TreatmentKey)];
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
    /// A small cost added to a set member: how often the alloantibody occurs, compound Rh antigens
    /// last, and the patient's own typing when it is usable.
    /// </summary>
    private static double Prior(string ag, Typing typing)
    {
        double p = CommonAlloantibodies.Contains(ag) ? 0 : LessCommonAlloantibodies.Contains(ag) ? 0.15 : 0.35;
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
        var obs = Observe(context);
        var memberAntigens = solution.Antibodies.Select(a => a[5..]).ToList();
        int required = AnalysisRules.IdentificationCellCount(context.Settings);
        var threshold = context.Settings.ProbabilityThreshold;

        foreach (var antibody in solution.Antibodies)
        {
            if (context.Suspected.ContainsKey(antibody)) continue;
            var ag = antibody[5..];
            var others = memberAntigens.Where(m => m != ag).ToList();
            double pw = 0, pwo = 0, nw = 0, nwo = 0;
            var posCells = new HashSet<(int, string)>();
            var negCells = new HashSet<(int, string)>();
            foreach (var o in obs)
            {
                var st = StateOf(context, o, ag);
                if (st == Presence.Unknown) continue;
                bool present = st != Presence.Absent;
                if (o.Reactive && present) posCells.Add((o.Ctx.Run.PanelId, o.Cell.CellNumber));
                if (!o.Reactive && !present) negCells.Add((o.Ctx.Run.PanelId, o.Cell.CellNumber));
                // Remaining-cell evidence: cells no other member of the set can explain.
                if (others.Any(x => StateOf(context, o, x) is Presence.Heterozygous or Presence.Homozygous)) continue;
                if (o.Reactive && present) pw += o.Weight;
                else if (o.Reactive) pwo += o.Weight;
                else if (present) nw += o.Weight;
                else nwo += o.Weight;
            }
            double score;
            string how;
            if (pw > 0)
            {
                var p = AnalysisRules.FisherExactOneSided((int)Math.Round(pw), (int)Math.Round(pwo), (int)Math.Round(nw), (int)Math.Round(nwo));
                double fisher = p < 0.5 ? 1 - p : 0;
                score = Math.Round((fisher + pw / (pw + pwo)) / 2, 3);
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
                PositiveAgPositiveCount = posCells.Count,
                NegativeAgNegativeCount = negCells.Count,
                IdentificationRequired = required,
                MeetsIdentificationRule = posCells.Count >= required && negCells.Count >= required,
                RankNote = $"Added by the multiple-antibody solver as part of {solution.Display}: {how}. " +
                           $"Test {ag}+ cells negative for {string.Join(", ", others.DefaultIfEmpty("the other antigens"))} to confirm.",
            };
            solution.Added.Add(antibody);
        }

        // Rank the suspected antibodies the set fully explains just below it.
        var unexplainedObs = obs.Where(o => o.Reactive
            && memberAntigens.All(m => StateOf(context, o, m) is Presence.Absent)).ToList();
        double floor = solution.Antibodies.Min(a => context.Suspected[a]);
        // Compound Rh antigens go last: they explain a pattern only when no single antigen does.
        foreach (var (antibody, score) in context.Suspected
                     .OrderBy(kv => kv.Key.Length > 5 && CompoundRhAntigens.IsCompound(kv.Key[5..]))
                     .ThenByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).ToList())
        {
            if (solution.Antibodies.Contains(antibody)) continue;
            var ag = antibody[5..];
            if (!AntigenConstants.IsKnown(ag)) continue;
            if (unexplainedObs.Any(o => StateOf(context, o, ag) is Presence.Heterozygous or Presence.Homozygous)) continue;
            // Each one ranks below the set and below the one before it (compound antigens come last).
            var capped = Math.Round(Math.Min(score, floor - 0.01), 3);
            floor = capped;
            var alternative = solution.Alternatives.Any(alt => alt.Contains(antibody));
            var reason = $"Every reactive {ag}+ cell is explained by {solution.Display}" +
                         (alternative
                             ? $"; {antibody} fits the cells about as well in another set, so it is not excluded and selected cells would separate them."
                             : $"; {antibody} is not needed to explain the panel. It is not excluded (no rule-out).");
            solution.Demoted[antibody] = reason;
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

    private static string Explain(AntibodySetSolution s)
    {
        var parts = new List<string>
        {
            $"Multiple-antibody solver: {s.Display} explains {s.ReactiveCells - s.UnexplainedCells.Count} of {s.ReactiveCells} reactive cell(s)" +
            (s.ConflictingCells.Count > 0 ? $", with {s.ConflictingCells.Count} conflicting nonreactive cell(s) ({string.Join("; ", s.ConflictingCells.Take(4))})" : ", with no conflicting nonreactive cell") + ".",
        };
        if (s.UnexplainedCells.Count > 0)
            parts.Add($"Not explained: {string.Join("; ", s.UnexplainedCells.Take(6))}.");
        if (s.StrengthEvidence.Count > 0)
            parts.Add($"Reaction strength: {string.Join("; ", s.StrengthEvidence.Take(4))}.");
        if (s.Alternatives.Count > 0)
            parts.Add($"About as good: {string.Join("; ", s.Alternatives.Select(a => string.Join(" + ", a)))}.");
        if (s.Added.Count > 0)
            parts.Add($"Added to the suspected list: {string.Join(", ", s.Added)}.");
        if (s.Demoted.Count > 0)
            parts.Add($"Ranked below the set (not excluded): {string.Join(", ", s.Demoted.Keys)}.");
        parts.Add("Evidence for review, not a diagnosis; confirm each antibody with selected cells.");
        return string.Join(" ", parts);
    }
}
