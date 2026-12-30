using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 5. Second pass: reactivity the leading antibody cannot explain.
/// Each antibody is first scored on every cell, so reactive cells caused by a second
/// antibody count against it: with anti-Fya present, the Fya+ K- cells that react make
/// anti-K look unlikely. This pass sets aside the cells the leading antibody explains
/// (those positive for its antigen) and scores every other antigen on the cells that
/// remain. The best remaining specificity is added, its cells are set aside in turn, and
/// the search repeats while reactive cells are left unexplained. On enzyme- or DTT-treated
/// cells an antigen the treatment destroys counts as absent, so loss of reactivity is evidence.
/// Rule-outs are never overridden, and an autocontrol-positive specimen is not searched.
/// <para>Round 3 #12: the greedy search no longer decides on its own. Its findings seed the
/// multiple-antibody solver (they always take part in the global search), and the solver applies
/// each finding that belongs to its best set, with the remaining-cell score (<see cref="ApplyFinding"/>).
/// A finding the best set does not need stays in <see cref="AnalysisContext.ResidualFindings"/> with a
/// note and is not added. When the solver does not apply, every finding is applied as before.</para>
/// </summary>
public sealed class ResidualAntibodyStage : IAnalysisStage
{
    /// <summary>Most antibodies the second pass may add to one specimen.</summary>
    private const int MaxResidualAntibodies = 3;

    /// <summary>Fewest nonreactive cells the second pass needs to compare against.</summary>
    private const int MinResidualNonreactiveCells = 2;

    /// <summary>
    /// Antithetical pairs whose double-negative phenotype is common enough to make both
    /// antibodies (Fy(a-b-), Le(a-b-)). For other pairs the second pass never adds an antibody
    /// whose partner is already explained, such as anti-k beside anti-K.
    /// </summary>
    private static readonly HashSet<string> NullPhenotypeCommon = new(StringComparer.Ordinal)
    {
        "Fya", "Fyb", "Lea", "Leb"
    };

    public string Name => "ResidualAntibodies";

    public string Execute(AnalysisContext context)
    {
        context.ResidualFindings = FindResidualAntibodies(context);
        return context.ResidualFindings.Count == 0
            ? "no antibody found"
            : "found " + string.Join(", ", context.ResidualFindings.Select(f => f.Antibody)) + " (seeds for the solver)";
    }

    private static List<ResidualFinding> FindResidualAntibodies(AnalysisContext context)
    {
        var contexts = context.Contexts;
        var suspected = context.Suspected;
        var stats = context.SuspectedStatistics;
        var findings = new List<ResidualFinding>();
        if (suspected.Count == 0) return findings;
        if (!ResidualSearchApplies(context.ScoringByRun, contexts)) return findings;
        var byRun = WithoutDttResolvedPanreactivity(context.ScoringByRun, contexts);

        var cellsByPanel = context.CellsByNumberByPanel();
        var panelNames = context.PanelNamesByPanel();
        var acs = new HashSet<string>(context.Settings.AcsAntigenList(), StringComparer.Ordinal);
        var threshold = context.Settings.ProbabilityThreshold;

        var explained = new List<string> { suspected.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).First().Key[5..] };
        for (int round = 0; round < MaxResidualAntibodies; round++)
        {
            bool Remaining(RunContext ctx, PanelCell cell) =>
                explained.All(e => ctx.TypesAntigen(e) && cell.HasTypedAntigen(e) && !ctx.IsAntigenPresent(cell, e));

            if (!AnyReactive(byRun, contexts, cellsByPanel, Remaining)) break;

            var candidates = new List<ResidualFinding>();
            foreach (var ag in context.Antigens)
            {
                if (explained.Contains(ag) || !AntigenConstants.IsKnown(ag)) continue;
                var antibody = $"anti-{ag}";
                if (context.RuledOut.ContainsKey(antibody)) continue;
                if (AntigenConstants.AntitheticalPairs.TryGetValue(ag, out var partner)
                    && explained.Contains(partner) && !NullPhenotypeCommon.Contains(ag)) continue;
                if (!HasUntreatedNegativeCell(ag, contexts, cellsByPanel)) continue;
                var tally = TallyAntigen(context, ag, antibody, byRun, cellsByPanel, panelNames, Remaining,
                    destroyedCountsAsNegative: true);
                if (tally.PosWithAg < 1) continue;
                var p = AnalysisRules.FisherExactOneSided(
                    (int)Math.Round(tally.PosWithAg), (int)Math.Round(tally.PosWithoutAg),
                    (int)Math.Round(tally.NegWithAg), (int)Math.Round(tally.NegWithoutAg));
                double fisherComp = p < 0.5 ? 1 - p : 0.0;
                double pattern = tally.PosWithAg / (tally.PosWithAg + tally.PosWithoutAg);
                double combined = Math.Round((fisherComp + pattern) / 2, 3);
                if (combined <= threshold || pattern < 0.5) continue;
                var candidate = new ResidualFinding
                {
                    Antibody = antibody,
                    Antigen = ag,
                    ExplainedBy = explained.Select(e => $"anti-{e}").ToList(),
                    Score = combined,
                    SupportingCells = tally.Supporting,
                    ConflictingCells = tally.Conflicting,
                    RemainingCells = tally.Cells,
                };
                candidates.Add(candidate);
            }
            if (candidates.Count == 0) break;
            var best = candidates.Aggregate((x, y) => Better(y, x, acs) ? y : x);
            best.Alternatives = candidates
                .Where(c => c != best && Math.Abs(c.Score - best.Score) <= 0.0005
                            && c.SupportingCells.SequenceEqual(best.SupportingCells)
                            && c.ConflictingCells.Count == best.ConflictingCells.Count)
                .Select(c => c.Antibody)
                .OrderBy(a => a, StringComparer.Ordinal)
                .ToList();
            explained.Add(best.Antigen);
            var alsoFits = best.IsAmbiguous
                ? $" {string.Join(", ", best.Alternatives)} fit{(best.Alternatives.Count == 1 ? "s" : "")} these cells equally well; " +
                  $"cells positive for {best.Antigen} and negative for {string.Join(", ", best.Alternatives.Select(a => a[5..]))} would separate them."
                : string.Empty;

            best.Explanation =
                $"{best.Antibody}: with the cells positive for {string.Join(", ", best.ExplainedBy.Select(a => a[5..]))} set aside " +
                $"(explained by {string.Join(", ", best.ExplainedBy)}), {best.RemainingCells} cell(s) remain. " +
                $"Their reactivity follows {best.Antigen}: {best.SupportingCells.Count} reactive {best.Antigen}+ cell(s) " +
                $"({string.Join("; ", best.SupportingCells)})" +
                (best.ConflictingCells.Count > 0 ? $"; conflicting: {string.Join("; ", best.ConflictingCells)}" : "; no conflicting cells") +
                $". Remaining-cell score {best.Score:P0}. Test further {best.Antigen}+ cells negative for " +
                $"{string.Join(", ", best.ExplainedBy.Select(a => a[5..]))} to confirm." + alsoFits;
            findings.Add(best);
        }
        return findings;
    }

    /// <summary>
    /// Adds one finding to the suspected list with its remaining-cell score, or raises the score of an
    /// antibody already suspected on the whole panel to it (the multiple-antibody solver calls this for
    /// the findings in its best set, or for every finding when it does not apply).
    /// </summary>
    internal static void ApplyFinding(AnalysisContext context, ResidualFinding best)
    {
        var suspected = context.Suspected;
        var stats = context.SuspectedStatistics;
        var byRun = WithoutDttResolvedPanreactivity(context.ScoringByRun, context.Contexts);
        var cellsByPanel = context.CellsByNumberByPanel();
        var panelNames = context.PanelNamesByPanel();
        best.Applied = true;
        if (suspected.TryGetValue(best.Antibody, out var ordinary))
        {
            // Already suspected on the whole panel (round 3 #20 scores the pattern on the cells the
            // other suspects leave unexplained, so a second antibody now often is). Its remaining-cell
            // score is the evidence for it beside the leading antibody: keep the higher of the two.
            if (best.Score > ordinary + 0.0005 && stats.TryGetValue(best.Antibody, out var existing))
            {
                suspected[best.Antibody] = best.Score;
                existing.UnadjustedScore ??= existing.CombinedScore;
                existing.CombinedScore = best.Score;
                existing.RankNote = CompoundRhAntigens.AppendNote(existing.RankNote,
                    $"Scored {best.Score:P0} on the {best.RemainingCells} cell(s) left once the cells positive for " +
                    $"{string.Join(", ", best.ExplainedBy.Select(a => a[5..]))} are set aside (whole panel {ordinary:P0}).");
            }
            return;
        }
        suspected[best.Antibody] = best.Score;
        var all = TallyAntigen(context, best.Antigen, best.Antibody, byRun, cellsByPanel, panelNames, (_, _) => true);
        int required = AnalysisRules.IdentificationCellCount(context.Settings);
        stats[best.Antibody] = new SuspectedStatistics
        {
            CombinedScore = best.Score,
            PatternScore = Math.Round(best.SupportingCells.Count / (double)Math.Max(1, best.SupportingCells.Count + best.ConflictingCells.Count), 4),
            PositiveAgPositiveCount = all.Supporting.Count,
            NegativeAgNegativeCount = all.NegAgNegCells,
            IdentificationRequired = required,
            MeetsIdentificationRule = all.Supporting.Count >= required && all.NegAgNegCells >= required,
        };
    }

    /// <summary>
    /// Drops untreated runs that react with nearly every cell when a DTT-treated run of the same
    /// panel does not: the picture of daratumumab (anti-CD38) interference, where the untreated
    /// cells carry no specificity. The second pass then reads the DTT run alone for that panel.
    /// </summary>
    internal static Dictionary<int, List<Reaction>> WithoutDttResolvedPanreactivity(
        Dictionary<int, List<Reaction>> byRun, Dictionary<int, RunContext> contexts)
    {
        var resolvedPanels = byRun
            .Where(kv => contexts.TryGetValue(kv.Key, out var c) && c.Run.CellTreatment == CellTreatment.DTT
                         && !AnalysisRules.IsPanreactive(c, kv.Value, out _, out _))
            .Select(kv => contexts[kv.Key].Run.PanelId)
            .ToHashSet();
        if (resolvedPanels.Count == 0) return byRun;
        return byRun
            .Where(kv => !(contexts.TryGetValue(kv.Key, out var c)
                           && c.Run.CellTreatment == CellTreatment.None
                           && resolvedPanels.Contains(c.Run.PanelId)
                           && AnalysisRules.IsPanreactive(c, kv.Value, out _, out _)))
            .ToDictionary(kv => kv.Key, kv => kv.Value);
    }

    /// <summary>
    /// True when some untreated linked cell is typed negative for the antigen. Without one, an
    /// antibody to a high-prevalence antigen (k, Kpb, Jsb, Lub) has no antigen-negative evidence
    /// except treatment loss, which daratumumab-like interference produces too; the second pass
    /// leaves those to the high-prevalence pattern.
    /// </summary>
    private static bool HasUntreatedNegativeCell(
        string ag, Dictionary<int, RunContext> contexts, Dictionary<int, Dictionary<string, PanelCell>> cellsByPanel) =>
        contexts.Values
            .Where(c => c.Run.CellTreatment == CellTreatment.None && c.TypesAntigen(ag))
            .Select(c => c.Run.PanelId).Distinct()
            .Any(id => cellsByPanel[id].Values.Any(cell =>
                cell.CellNumber != "AC" && cell.HasTypedAntigen(ag) && cell.GetAntigen(ag) == "-"));

    /// <summary>Prefers the higher score; on a tie, a clinically significant antigen, then more supporting cells.</summary>
    private static bool Better(ResidualFinding a, ResidualFinding b, ISet<string> acs)
    {
        if (Math.Abs(a.Score - b.Score) > 0.0005) return a.Score > b.Score;
        var aAcs = acs.Contains(a.Antigen);
        if (aAcs != acs.Contains(b.Antigen)) return aAcs;
        if (a.SupportingCells.Count != b.SupportingCells.Count) return a.SupportingCells.Count > b.SupportingCells.Count;
        return string.CompareOrdinal(a.Antigen, b.Antigen) < 0;
    }

    /// <summary>
    /// The search compares reactive with nonreactive cells, so it is skipped when a reactive
    /// autocontrol suggests an autoantibody (or daratumumab-like interference) or when fewer than
    /// <see cref="MinResidualNonreactiveCells"/> cells are nonreactive. A strong single antibody
    /// that reacts with most cells (anti-c, anti-e) does not stop it.
    /// </summary>
    internal static bool ResidualSearchApplies(Dictionary<int, List<Reaction>> byRun, Dictionary<int, RunContext> contexts)
    {
        int nonreactive = 0;
        foreach (var (runId, reactions) in byRun)
        {
            if (!contexts.TryGetValue(runId, out var ctx)) continue;
            foreach (var rxn in reactions)
            {
                if (string.Equals(rxn.CellNumber, "AC", StringComparison.OrdinalIgnoreCase))
                {
                    if (ctx.IsPositive(rxn)) return false;
                    continue;
                }
                if (ctx.IsNegative(rxn)) nonreactive++;
            }
        }
        return nonreactive >= MinResidualNonreactiveCells;
    }

    private static bool AnyReactive(
        Dictionary<int, List<Reaction>> byRun,
        Dictionary<int, RunContext> contexts,
        Dictionary<int, Dictionary<string, PanelCell>> cellsByPanel,
        Func<RunContext, PanelCell, bool> include)
    {
        foreach (var (runId, reactions) in byRun)
        {
            if (!contexts.TryGetValue(runId, out var ctx)) continue;
            var cells = cellsByPanel[ctx.Run.PanelId];
            foreach (var rxn in reactions)
            {
                if (rxn.CellNumber == "AC") continue;
                if (cells.TryGetValue(rxn.CellNumber, out var cell) && include(ctx, cell) && ctx.IsPositive(rxn))
                    return true;
            }
        }
        return false;
    }

    private sealed class AntigenTally
    {
        public double PosWithAg, PosWithoutAg, NegWithAg, NegWithoutAg;
        public int Cells, NegAgNegCells;
        public List<string> Supporting { get; } = new();
        public List<string> Conflicting { get; } = new();
    }

    /// <summary>
    /// Counts the included cells for one antigen with the same run rules as the ordinary scores:
    /// runs that do not type the antigen, destroy it, or are excluded for the antibody are skipped,
    /// and treated runs carry their evidence weight.
    /// </summary>
    private static AntigenTally TallyAntigen(
        AnalysisContext context,
        string ag, string antibody,
        Dictionary<int, List<Reaction>> byRun,
        Dictionary<int, Dictionary<string, PanelCell>> cellsByPanel,
        Dictionary<int, string> panelNames,
        Func<RunContext, PanelCell, bool> include,
        bool destroyedCountsAsNegative = false)
    {
        var t = new AntigenTally();
        var seenNeg = new HashSet<(int, string)>();
        foreach (var (runId, reactions) in byRun)
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
            if (!ctx.TypesAntigen(ag)) continue;
            if (!destroyedCountsAsNegative
                && AntigenTreatmentEffects.GetCellEffect(ctx.Run.CellTreatment, ag) == AntigenEffect.Destroyed) continue;
            if (context.ExcludedFromOrdinaryScores(ctx, antibody)) continue;
            var weight = ctx.EvidenceWeight;
            var cells = cellsByPanel[ctx.Run.PanelId];
            var where = string.IsNullOrWhiteSpace(ctx.Run.DisplayLabel)
                ? panelNames[ctx.Run.PanelId]
                : $"{panelNames[ctx.Run.PanelId]}, {ctx.Run.DisplayLabel}";
            foreach (var rxn in reactions)
            {
                if (rxn.CellNumber == "AC") continue;
                if (!cells.TryGetValue(rxn.CellNumber, out var cell)) continue;
                if (!cell.HasTypedAntigen(ag) || !include(ctx, cell)) continue;
                bool agPresent = ctx.IsAntigenPresent(cell, ag);
                bool isPos = ctx.IsPositive(rxn);
                t.Cells++;
                var label = $"{where} cell {rxn.CellNumber}";
                if (isPos && agPresent) { t.PosWithAg += weight; t.Supporting.Add(label); }
                else if (isPos) { t.PosWithoutAg += weight; t.Conflicting.Add(label + " reactive, " + ag + "-"); }
                else if (agPresent) { t.NegWithAg += weight; if (ctx.IsNegative(rxn)) t.Conflicting.Add(label + " nonreactive, " + ag + "+"); }
                else
                {
                    t.NegWithoutAg += weight;
                    if (ctx.IsNegative(rxn) && seenNeg.Add((ctx.Run.PanelId, rxn.CellNumber))) t.NegAgNegCells++;
                }
            }
        }
        return t;
    }
}
