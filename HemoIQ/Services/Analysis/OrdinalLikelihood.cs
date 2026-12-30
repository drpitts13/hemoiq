using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// The grade-aware ("ordinal") likelihood of one candidate antibody (round 3 #19): the
/// "preponderance of evidence" figure. It reads every candidate, ruled-out ones included, and is
/// used by <see cref="LikelihoodScoringStage"/> (all candidates, all cells) and by
/// <see cref="RuleoutReconsiderationStage"/> (a ruled-out antibody, on the cells the best explaining
/// set leaves unexplained).
/// </summary>
/// <remarks>
/// <para><b>Reactivity.</b> As the binary model: if the antibody is present (H1) an antigen-negative cell
/// reacts with the false-positive rate FP and an antigen-positive cell fails to react with FN (full
/// expression), the heterozygous rate (dosage antigens, and variable-expression antigens) or a lower rate
/// for an enzyme-treated cell of an antigen the enzyme enhances (FN × <see cref="EnzymeEnhancedFalseNegativeFactor"/>,
/// round 3 #8). A rule-out cell of reduced quality (round 3 #2) is read with at least
/// <see cref="ReducedQualityFalseNegative"/>; for an antibody that reacts only by PEG, gel or solid phase, an
/// antigen-positive cell read only by tube AHG with at least <see cref="MethodMismatchFalseNegative"/>. The
/// heterozygous rate is never below the full-expression rate (a reading error), and in a weak batch every
/// antigen-positive cell uses the weak-batch rate (<see cref="LikelihoodScoringStage.ErrorModelFor"/>). If it is absent (H0) every cell reacts with the smoothed
/// reactive share q = (R + 1) / (N + 2) of the cells read.</para>
/// <para><b>Grades.</b> A reaction is "strong" when its grade is at least the median grade of the reactive
/// cells read, else "weak"; grades are read only when both occur. Under H0 a reaction is strong with the
/// smoothed share s = (S + 1) / (R + 2). Under H1, for an antigen with dosage, a homozygous cell is a
/// little more likely to react strongly and a heterozygous cell a little more likely to react weakly:
/// P(strong | homozygous) = s + δ(1 − s), P(strong | heterozygous) = s(1 − δ), δ = <see cref="DosageGradeShift"/>.
/// A w+ on a heterozygous cell therefore fits a dosage antibody better than a 3+ does. Antigens without
/// dosage and antigen-negative cells keep s (grades neutral), so no candidate gains from grades it cannot explain.</para>
/// <para><b>Dosage.</b> The heterozygous rate is the panel's estimate for the antibody
/// (<see cref="AnalysisContext.HeterozygousFalseNegativeRates"/>, round 3 #7) when there is one, otherwise
/// the lab's rate (the weak-batch rate in a weak batch). Where the dosage signature holds (#6), the
/// heterozygous nonreactive cells stop counting against the antibody (ratio 1).</para>
/// <para><b>Enzymes (#8).</b> A cell nonreactive untreated but reactive after ficin or papain (same cell or
/// same donor) is read as reactive: its untreated nonreactive reading is set aside.</para>
/// <para><b>Donors.</b> Each donor counts once, at its best run's weight, split between its readings in
/// proportion when the runs disagree (as <see cref="DonorIdentity.Tally"/>).</para>
/// <para>The figure is support for review, not a probability of diagnosis.</para>
/// </remarks>
public static class OrdinalLikelihood
{
    /// <summary>How far a dosage antibody's grades lean: homozygous cells stronger, heterozygous cells weaker.</summary>
    public const double DosageGradeShift = 0.3;
    /// <summary>Factor on the false-negative rate of an enzyme-treated cell of an antigen the enzyme enhances.</summary>
    public const double EnzymeEnhancedFalseNegativeFactor = 0.5;
    /// <summary>The least false-negative rate of a rule-out cell whose quality is reduced (failed check cell, expiry, method, phase).</summary>
    public const double ReducedQualityFalseNegative = 0.3;
    /// <summary>
    /// The least false-negative rate of an antigen-positive cell read only by tube AHG, for an antibody that in
    /// this specimen reacts only by an enhanced method (PEG, gel or solid phase; the method mismatch of
    /// <see cref="RuleoutStage.AssessQuality"/>). A tube AHG reading of such an antibody misses it about as often
    /// as it detects it, so these cells are low-sensitivity evidence, not firm evidence against.
    /// </summary>
    public const double MethodMismatchFalseNegative = 0.5;

    private enum CellClass { Negative, Full, Heterozygous, Variable }

    private sealed record Reading(double Weight, CellClass Class, bool Reactive, double Grade, bool EnzymeEnhanced, bool Reduced, bool LowSensitivity = false);

    /// <summary>
    /// The ordinal likelihood of <paramref name="antibody"/>, or null when no cell is read.
    /// <paramref name="include"/> limits the cells read (for example to the cells another set leaves
    /// unexplained); <paramref name="reduced"/> names (run id, cell number) readings of reduced quality.
    /// </summary>
    public static CandidateLikelihood? Compute(AnalysisContext context, string antibody, string antigen,
        Func<RunContext, PanelCell, bool>? include = null, ISet<(int RunId, string Cell)>? reduced = null)
    {
        var baseModel = LikelihoodScoringStage.ErrorModelFor(context);
        var model = LikelihoodScoringStage.ModelFor(context, baseModel, antibody);
        var dosage = AntigenExpression.HasDosage(antigen);
        var variable = AntigenExpression.IsVariable(antigen);
        var enhancedByEnzyme = EnzymeEnhancementEvidence.EnzymeRuleoutIsStronger(antigen);
        var signature = context.HasDosageSignature(antibody);
        // An antibody seen only by PEG, gel or solid phase: a tube AHG reading of an antigen-positive cell is weak evidence.
        var enhancedOnly = AntibodyPhaseBehaviour.Observe(context, antigen, antibody).EnhancedOnly;
        var lowSensitivityCells = 0;

        // Untreated nonreactive readings contradicted by a reaction after enzyme treatment (#8).
        var rescued = new HashSet<(int, string)>();
        var rescuedDonors = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in context.EnzymeEnhancementsFor(antigen))
        {
            if (e.Kind != EnzymeEnhancementObservation.EnhancedKind || e.UntreatedDonorKey.Length == 0) continue;
            rescued.Add((e.UntreatedRunId, e.UntreatedCellNumber));
            rescuedDonors.Add(e.UntreatedDonorKey);
        }

        var donors = new Dictionary<string, List<Reading>>(StringComparer.Ordinal);
        var rescuedCells = new Dictionary<string, CellClass>(StringComparer.Ordinal);
        foreach (var (runId, reactions) in context.ScoringByRun)
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
            if (!ctx.TypesAntigen(antigen)) continue;
            if (ctx.GetAntigenEffect(antigen) == AntigenEffect.Destroyed) continue;
            if (context.ExcludedFromOrdinaryScores(ctx, antibody)) continue;
            var weight = ctx.EvidenceWeightFor(antigen);
            var cells = context.CellsByNumber(ctx.Run.PanelId);
            foreach (var rxn in reactions)
            {
                if (rxn.CellNumber == "AC" || !cells.TryGetValue(rxn.CellNumber, out var cell)) continue;
                if (!cell.HasTypedAntigen(antigen)) continue;
                if (include != null && !include(ctx, cell)) continue;
                bool pos = ctx.IsPositive(rxn), neg = !pos && ctx.IsNegative(rxn);
                if (!pos && !neg) continue;
                var donor = context.DonorKey(ctx.Run.PanelId, cell);
                var cls = !ctx.IsAntigenPresent(cell, antigen) ? CellClass.Negative
                    : variable ? CellClass.Variable
                    : dosage && !cell.IsHomozygousFor(antigen) ? CellClass.Heterozygous
                    : CellClass.Full;
                if (neg && cls != CellClass.Negative && rescued.Contains((runId, rxn.CellNumber)))
                {
                    rescuedCells[donor] = cls;
                    continue;
                }
                var grade = pos ? RunContext.ReactionToNumeric(ctx.GetStrongestPhase(rxn).value) : 0;
                var lowSensitivity = enhancedOnly && cls != CellClass.Negative && !RuleoutStage.TestedByEnhancedMethod(ctx, rxn);
                if (lowSensitivity) lowSensitivityCells++;
                var reading = new Reading(weight, cls, pos, grade,
                    EnzymeEnhanced: ctx.IsEnzymeTreated && enhancedByEnzyme && cls != CellClass.Negative,
                    Reduced: neg && reduced != null && reduced.Contains((runId, rxn.CellNumber)),
                    LowSensitivity: lowSensitivity);
                if (!donors.TryGetValue(donor, out var list)) donors[donor] = list = new List<Reading>();
                list.Add(reading);
            }
        }
        // A rescued donor whose enzyme reaction is not read here (Lewis: the table treats it as destroyed) counts as reactive.
        foreach (var (donor, cls) in rescuedCells)
        {
            if (!donors.TryGetValue(donor, out var readings)) donors[donor] = readings = new List<Reading>();
            if (readings.Any(r => r.Reactive)) continue;
            readings.Add(new Reading(RunContext.EnzymeEnhancedEvidenceWeight, cls, true, 0, EnzymeEnhanced: false, Reduced: false));
        }
        if (donors.Count == 0) return null;

        // Donor-level shares: each donor's readings scaled to its best run's weight.
        var weighted = new List<(double W, Reading R)>();
        foreach (var list in donors.Values)
        {
            var max = list.Max(r => r.Weight);
            var sum = list.Sum(r => r.Weight);
            foreach (var r in list) weighted.Add((max * r.Weight / sum, r));
        }
        var total = weighted.Sum(x => x.W);
        var reactive = weighted.Where(x => x.R.Reactive).ToList();
        var q = (reactive.Sum(x => x.W) + 1.0) / (total + 2.0);
        var graded = reactive.Where(x => x.R.Grade > 0).Select(x => x.R.Grade).OrderBy(g => g).ToList();
        double median = graded.Count == 0 ? 0 : graded[graded.Count / 2];
        bool gradesUsed = dosage && graded.Count > 0 && graded.Any(g => g < median);
        double strong = reactive.Where(x => x.R.Grade >= median && x.R.Grade > 0).Sum(x => x.W);
        double s = (strong + 1.0) / (reactive.Where(x => x.R.Grade > 0).Sum(x => x.W) + 2.0);

        double fp = model.FalsePositive, fnFull = model.FalseNegative;
        // A heterozygous cell misses at least as often as a full-expression one: the lab's false-negative rate is
        // also the rate of a reading or clerical error, which a panel's own dosage estimate cannot go below.
        double fnHet = Math.Max(model.HeterozygousFalseNegative, fnFull);
        double log10 = 0;
        var counts = new LikelihoodCounts();
        foreach (var (w, r) in weighted)
        {
            double fn = r.Class switch
            {
                CellClass.Full => fnFull,
                CellClass.Heterozygous or CellClass.Variable => fnHet,
                _ => 0,
            };
            if (r.EnzymeEnhanced) fn *= EnzymeEnhancedFalseNegativeFactor;
            if (r.Reduced) fn = Math.Max(fn, ReducedQualityFalseNegative);
            if (r.LowSensitivity) fn = Math.Max(fn, MethodMismatchFalseNegative);
            double ratio;
            if (signature && r.Class == CellClass.Heterozygous && !r.Reactive)
                ratio = 1; // the dosage signature: an expected miss, not evidence against (#6)
            else if (r.Class == CellClass.Negative)
                ratio = r.Reactive ? fp / q : (1 - fp) / (1 - q);
            else if (!r.Reactive)
                ratio = fn / (1 - q);
            else
            {
                ratio = (1 - fn) / q;
                if (gradesUsed && r.Grade > 0 && r.Class is CellClass.Full or CellClass.Heterozygous)
                {
                    bool isStrong = r.Grade >= median;
                    double p1 = r.Class == CellClass.Full ? s + DosageGradeShift * (1 - s) : s * (1 - DosageGradeShift);
                    ratio *= isStrong ? p1 / s : (1 - p1) / (1 - s);
                }
            }
            log10 += w * Math.Log10(ratio);
            switch (r.Class)
            {
                case CellClass.Negative when r.Reactive: counts.AgNegativeReactive += w; break;
                case CellClass.Negative: counts.AgNegativeNonreactive += w; break;
                case CellClass.Full when r.Reactive: counts.AgPositiveReactive += w; break;
                case CellClass.Full: counts.AgPositiveNonreactive += w; break;
                default:
                    if (r.Reactive) counts.HeterozygousReactive += w; else counts.HeterozygousNonreactive += w;
                    break;
            }
        }

        var lr = Math.Pow(10, log10);
        var (prior, source) = context.Prevalence.PriorFor(antibody);
        double posterior = double.IsPositiveInfinity(lr) ? 1 : prior * lr / (prior * lr + (1 - prior));
        return new CandidateLikelihood
        {
            Antibody = antibody,
            Antigen = antigen,
            Counts = counts,
            NullReactiveRate = q,
            Log10LikelihoodRatio = log10,
            LikelihoodRatio = lr,
            Prior = prior,
            PriorFromTable = source != "default",
            PriorSource = source,
            Posterior = posterior,
            ErrorModel = model.Describe() + (gradesUsed ? ", grades read" : "") +
                         (lowSensitivityCells > 0
                             ? FormattableString.Invariant($", {lowSensitivityCells} antigen-positive reading(s) by tube AHG only read at {MethodMismatchFalseNegative * 100:0}% false-negative (the antibody reacts only by an enhanced method)")
                             : ""),
            LowSensitivityReadings = lowSensitivityCells,
            Model = "ordinal",
            GradesUsed = gradesUsed,
            HeterozygousFalseNegativeUsed = fnHet,
            DosageRateFromPanel = context.HeterozygousFalseNegativeRates.ContainsKey(antibody),
            EnzymeEnhancedCells = rescuedCells.Count,
            DonorCells = donors.Count,
        };
    }
}
