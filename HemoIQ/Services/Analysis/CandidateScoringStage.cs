using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 6. Scores every analyzed antigen on all included cells: a one-sided Fisher exact test
/// on the 2×2 table (reactive or not, antigen present or not, treated runs weighted) and a
/// pattern score (share of reactive cells that carry the antigen), averaged into the combined
/// score. Runs that do not type the antigen, destroy it, or are excluded for the antibody are
/// skipped. Antibodies above the probability threshold become suspected unless ruled out (a ruled-out
/// antibody can return later through <see cref="RuleoutReconsiderationStage"/>, round 3 #1). Records
/// the N + N cell counts for each suspected antibody.
/// </summary>
/// <remarks>
/// Round 3:
/// <list type="bullet">
/// <item><b>Same donor once (#4).</b> The 2×2 table counts each donor cell once (<see cref="DonorIdentity.Tally"/>):
/// a donor tested in several runs adds its best run's weight once, split between reactive and
/// nonreactive in proportion when the runs disagree. The 3 + 3 counts are of distinct donors.</item>
/// <item><b>Continuous Fisher term (#20).</b> <see cref="AnalysisRules.FisherComponent"/> (1 − p below
/// p = 0.5, then linear to 0 at p = 0.6) replaces the step from 1 − p to 0 at p = 0.5.</item>
/// <item><b>Pattern on unexplained cells (#20).</b> At scoring time there is no solved antibody set yet,
/// so the set is the first-pass suspects: antibodies above the threshold that are not ruled out. The
/// pattern term of an antibody then leaves out its reactive antigen-negative cells that carry the
/// antigen of another first-pass suspect (that suspect already explains them), so neither of two
/// antibodies is marked down for the other's reactions. This applies only when
/// the antibody has a reactive antigen-positive cell of its own that no other suspect explains;
/// otherwise the whole-panel pattern is kept. The Fisher term still
/// uses every cell. The multiple-antibody solver (stage 8) reworks the set afterwards.</item>
/// <item><b>Patient phenotype (#21).</b> <see cref="PatientPhenotypeEvidence"/>: antigen-negative typing
/// adds a little support, antigen-positive typing marks the score down strongly (never below the
/// threshold), with the reason recorded in <see cref="SuspectedStatistics.PhenotypeNote"/>.</item>
/// <item><b>Dosage signature (#6).</b> Where <see cref="AnalysisContext.DosageSignatures"/> holds for the
/// antibody (every reactive antigen-positive cell homozygous, every nonreactive one heterozygous), its
/// heterozygous nonreactive cells are left out of the 2×2 table: they no longer count against it.</item>
/// </list>
/// </remarks>
public sealed class CandidateScoringStage : IAnalysisStage
{
    public string Name => "CandidateScoring";

    /// <summary>Cell groups of the 2×2 table.</summary>
    private const int PosWithAg = 0, PosWithoutAg = 1, NegWithAg = 2, NegWithoutAg = 3;

    public string Execute(AnalysisContext context)
    {
        var (suspected, stats, allScores) = CalculateProbabilities(context);
        context.Suspected = suspected;
        context.SuspectedStatistics = stats;
        context.AllScores = allScores;
        return $"{allScores.Count} scored, {suspected.Count} suspected" +
               (suspected.Count > 0
                   ? ": " + string.Join(", ", suspected.OrderByDescending(kv => kv.Value).Take(3).Select(kv => $"{kv.Key} {kv.Value:0.000}"))
                   : string.Empty) +
               (context.PhenotypeEvidence.Count > 0 ? $"; patient typing used for {context.PhenotypeEvidence.Count}" : string.Empty);
    }

    /// <summary>One antigen's cell evidence from the first pass.</summary>
    private sealed class AntigenTable
    {
        public required string Antigen { get; init; }
        public DonorIdentity.Tally Tally { get; } = new();
        /// <summary>Reactive antigen-negative observations: the donor, its weight, and the cell's carried antigens test.</summary>
        public List<(string Donor, double Weight, RunContext Ctx, PanelCell Cell)> ReactiveNegative { get; } = new();
        /// <summary>Reactive antigen-positive observations, to see whether any is this antigen's alone.</summary>
        public List<(RunContext Ctx, PanelCell Cell)> ReactivePositive { get; } = new();
        public HashSet<string> PosAgPosDonors { get; } = new(StringComparer.Ordinal);
        public HashSet<string> NegAgNegDonors { get; } = new(StringComparer.Ordinal);
        public double FisherP { get; set; }
        public double FirstPassScore { get; set; }
    }

    private static (Dictionary<string, double>, Dictionary<string, SuspectedStatistics>, Dictionary<string, double>)
        CalculateProbabilities(AnalysisContext context)
    {
        var suspected = new Dictionary<string, double>();
        var stats = new Dictionary<string, SuspectedStatistics>();
        var allScores = new Dictionary<string, double>();
        var threshold = context.Settings.ProbabilityThreshold;

        // First pass: the 2×2 table of every antigen, counting each donor once.
        var tables = new Dictionary<string, AntigenTable>(StringComparer.Ordinal);
        foreach (var ag in context.Antigens)
        {
            var antibody = $"anti-{ag}";
            var t = new AntigenTable { Antigen = ag };
            // The dosage signature (round 3 #6): heterozygous nonreactive cells are an expected miss of a
            // dosage-dependent antibody, so they do not count against it in the 2×2 table.
            var signature = context.HasDosageSignature(antibody);

            foreach (var (runId, runReactions) in context.ScoringByRun)
            {
                if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
                if (!ctx.TypesAntigen(ag)) continue;
                // Skip this run for this antigen if the treatment destroys it
                if (AntigenTreatmentEffects.GetCellEffect(ctx.Run.CellTreatment, ag)
                        == AntigenEffect.Destroyed)
                    continue;
                if (context.ExcludedFromOrdinaryScores(ctx, antibody))
                    continue;

                var weight = ctx.EvidenceWeight;
                var cellDict = context.CellsByNumber(ctx.Run.PanelId);

                foreach (var rxn in runReactions)
                {
                    if (rxn.CellNumber == "AC") continue;
                    if (!cellDict.TryGetValue(rxn.CellNumber, out var cell)) continue;
                    if (!cell.HasTypedAntigen(ag)) continue;
                    var donor = context.DonorKey(ctx.Run.PanelId, cell);
                    bool agPresent = ctx.IsAntigenPresent(cell, ag);
                    bool isPos = ctx.IsPositive(rxn);
                    if (isPos && agPresent)
                    {
                        t.Tally.Add(donor, PosWithAg, weight);
                        t.PosAgPosDonors.Add(donor);
                        t.ReactivePositive.Add((ctx, cell));
                    }
                    else if (isPos && !agPresent)
                    {
                        t.Tally.Add(donor, PosWithoutAg, weight);
                        t.ReactiveNegative.Add((donor, weight, ctx, cell));
                    }
                    else if (!isPos && agPresent)
                    {
                        if (signature && cell.Zygosity(ag) == CellZygosity.Heterozygous) continue;
                        t.Tally.Add(donor, NegWithAg, weight);
                    }
                    else t.Tally.Add(donor, NegWithoutAg, weight);

                    if (!isPos && !agPresent && ctx.IsNegative(rxn))
                        t.NegAgNegDonors.Add(donor);
                }
            }

            double pw = t.Tally.Group(PosWithAg);
            double total = pw + t.Tally.Group(PosWithoutAg) + t.Tally.Group(NegWithAg) + t.Tally.Group(NegWithoutAg);
            if (total == 0 || pw == 0) continue;
            t.FisherP = AnalysisRules.FisherExactOneSided(
                (int)Math.Round(pw), (int)Math.Round(t.Tally.Group(PosWithoutAg)),
                (int)Math.Round(t.Tally.Group(NegWithAg)), (int)Math.Round(t.Tally.Group(NegWithoutAg)));
            double pattern = pw / (pw + t.Tally.Group(PosWithoutAg));
            t.FirstPassScore = (AnalysisRules.FisherComponent(t.FisherP) + pattern) / 2;
            tables[ag] = t;
        }

        // The first-pass suspected set (not ruled out), strongest first: the antibodies that may
        // already explain another antibody's reactive antigen-negative cells.
        var firstPass = tables.Values
            .Where(t => t.FirstPassScore > threshold && !context.RuledOut.ContainsKey($"anti-{t.Antigen}"))
            .ToList();

        var typing = PatientPhenotypeEvidence.Typing(context);
        var reactiveAutocontrol = context.ByRun.Any(kv => context.Contexts.TryGetValue(kv.Key, out var ctx)
            && kv.Value.Any(r => string.Equals(r.CellNumber, "AC", StringComparison.OrdinalIgnoreCase) && ctx.IsPositive(r)));
        int required = AnalysisRules.IdentificationCellCount(context.Settings);

        foreach (var ag in context.Antigens)
        {
            if (!tables.TryGetValue(ag, out var t)) continue;
            var antibody = $"anti-{ag}";
            double posWithAg = t.Tally.Group(PosWithAg), posWithoutAg = t.Tally.Group(PosWithoutAg);
            var pvalue = t.FisherP;
            double fisherComp = AnalysisRules.FisherComponent(pvalue);

            // Pattern on the reactive cells the other first-pass suspects leave unexplained.
            var explainers = firstPass.Where(o => o.Antigen != ag).Select(o => o.Antigen).ToList();
            double unexplained = posWithoutAg;
            bool Explained(RunContext ctx, PanelCell cell) =>
                explainers.Any(x => ctx.TypesAntigen(x) && cell.HasTypedAntigen(x) && ctx.IsAntigenPresent(cell, x));
            // Only for an antibody with evidence of its own: at least one reactive antigen-positive cell
            // the other suspects do not explain. An antigen found only on cells another antibody
            // already explains (E beside anti-c on R2R2 cells) keeps the whole-panel pattern.
            if (explainers.Count > 0 && t.ReactiveNegative.Count > 0
                && t.ReactivePositive.Any(r => !Explained(r.Ctx, r.Cell)))
            {
                var rest = new DonorIdentity.Tally();
                foreach (var (donor, weight, ctx, cell) in t.ReactiveNegative)
                    if (!Explained(ctx, cell)) rest.Add(donor, 0, weight);
                unexplained = rest.Group(0);
            }
            double patternScore = posWithAg / (posWithAg + unexplained);
            double combined = (fisherComp + patternScore) / 2;
            allScores[antibody] = Math.Round(combined, 3);

            if (combined <= threshold) continue;

            // A ruled-out antibody is not suspected here. Round 3 #1 replaced the old hard-coded gate
            // (combined > 0.95, no reactive antigen-negative cell, at most 2 rule-outs, at least 3 reactive
            // cells) with RuleoutReconsiderationStage, which runs after the solver on the likelihood.
            if (context.RuledOut.ContainsKey(antibody)) continue;

            double scored = combined;
            var phenotype = PatientPhenotypeEvidence.Apply(typing, antibody, ag, ref scored, threshold, reactiveAutocontrol);
            if (phenotype != null) context.PhenotypeEvidence[antibody] = phenotype;
            double rounded = Math.Round(scored, 3);
            allScores[antibody] = rounded;
            int posCount = t.PosAgPosDonors.Count;
            int negCount = t.NegAgNegDonors.Count;
            suspected[antibody] = rounded;
            stats[antibody] = new SuspectedStatistics
            {
                FisherPValue = Math.Round(pvalue, 4),
                PatternScore = Math.Round(patternScore, 4),
                FisherComponent = Math.Round(fisherComp, 4),
                CombinedScore = rounded,
                PositiveAgPositiveCount = posCount,
                NegativeAgNegativeCount = negCount,
                IdentificationRequired = required,
                MeetsIdentificationRule = posCount >= required && negCount >= required,
                PhenotypeAdjustment = phenotype?.ScoreAdjustment ?? 0,
                PhenotypeNote = phenotype?.Explanation ?? string.Empty,
                RankNote = phenotype != null && phenotype.ScoreAdjustment < 0 ? phenotype.Explanation : string.Empty,
            };
        }
        return (suspected, stats, allScores);
    }
}
