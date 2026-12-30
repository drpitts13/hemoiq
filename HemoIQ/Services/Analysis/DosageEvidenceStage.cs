using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 5 (round 3 #6, #7). Reads the dosage evidence of every antibody to an antigen with an
/// antithetical partner, before scoring, so the score, the multiple-antibody solver, the likelihood
/// and the rule-out reconsideration all see it. For each antigen it compares homozygous with
/// heterozygous antigen-positive cells (distinct donors), keeping untreated runs apart from ficin and
/// papain runs, and tests the grade trend per phase (<see cref="DosageEvidence"/>). It fills the shared
/// hooks <see cref="AnalysisContext.DosageSignatures"/> (the dosage signature: reactive cells all
/// homozygous, nonreactive cells all heterozygous) and
/// <see cref="AnalysisContext.HeterozygousFalseNegativeRates"/> (the estimated chance that a
/// heterozygous cell is nonreactive although the antibody is present). Nothing is ruled out or
/// identified here.
/// </summary>
public sealed class DosageEvidenceStage : IAnalysisStage
{
    public string Name => "DosageEvidence";

    public string Execute(AnalysisContext context)
    {
        context.HeterozygousFalseNegativeRates.Clear();
        context.DosageSignatures.Clear();
        context.DosageAssessments.Clear();
        var baseRate = LikelihoodScoringStage.ErrorModelFor(context).HeterozygousFalseNegative;
        foreach (var ag in context.Antigens)
        {
            if (!AntigenConstants.IsKnown(ag) || !AntigenExpression.HasDosage(ag)) continue;
            var antibody = "anti-" + ag;
            var evidence = DosageEvidence.Assess(context, ag, antibody, baseRate);
            if (evidence.Groups.Count == 0) continue;
            context.DosageAssessments.AddRange(evidence.Groups);
            if (evidence.Signature) context.DosageSignatures[antibody] = true;
            if (evidence.HeterozygousFalseNegativeRate is double rate)
                context.HeterozygousFalseNegativeRates[antibody] = rate;
        }
        var signatures = context.DosageSignatures.Where(kv => kv.Value).Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var trends = context.DosageAssessments.Where(a => a.TrendPresent).Select(a => a.Antibody).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList();
        return (signatures.Count == 0 ? "no dosage signature" : "dosage signature for " + string.Join(", ", signatures)) +
               (trends.Count > 0 ? "; grade trend for " + string.Join(", ", trends) : "") +
               $"; {context.HeterozygousFalseNegativeRates.Count} heterozygous false-negative rate(s) estimated";
    }
}

/// <summary>
/// The dosage evidence of one antigen (round 3 #6, #7), shared by <see cref="DosageEvidenceStage"/> and
/// <see cref="DosageEffectStage"/>.
/// </summary>
/// <remarks>
/// <para><b>Cells.</b> Runs whose treatment destroys the antigen, or that are left out of ordinary scores
/// for the antibody, are not read; neither are cells of unknown zygosity (partner not typed, no ++ and
/// no Rh phenotype). Untreated runs and ficin/papain runs form separate groups (enzymes enhance Rh and
/// Kidd antigens, so heterozygous cells react there that do not untreated); DTT and other cell
/// treatments are not read. Each donor counts once per group, at its strongest grades.</para>
/// <para><b>Grade trend.</b> In each phase (IS/RT, 37 °C, AHG/IAT) where an antigen-positive cell reacts,
/// a one-sided Mann–Whitney test asks whether homozygous cells react more strongly than heterozygous ones,
/// nonreactive cells included as grade 0 (normal approximation with tie and continuity correction).
/// The trend is present when the smallest p is at most <see cref="TrendAlpha"/> and the homozygous mean
/// is higher. This replaces the old fixed thresholds (score ≥ 0.6, homozygous mean half a grade higher).</para>
/// <para><b>Signature (#6).</b> In the primary group (untreated, or enzyme when nothing was tested
/// untreated): at least <see cref="MinSignatureHomozygousReactive"/> reactive homozygous cells, no reactive
/// heterozygous cell, at least one nonreactive heterozygous cell, and no nonreactive homozygous cell in any
/// group. Where it holds, the heterozygous nonreactive cells stop counting against the antibody.</para>
/// <para><b>Rate (#7).</b> When the primary group has at least <see cref="MinHomozygousReactiveForRate"/>
/// reactive homozygous cells and none nonreactive, the heterozygous false-negative rate is estimated as
/// (nonreactive heterozygous + k·base) / (heterozygous + k), k = <see cref="RatePriorCells"/> cells of
/// prior weight at the lab's rate. It may rise above the lab's rate only when the grade trend or the
/// signature supports dosage; it is kept between the lab's full-expression false-negative rate and
/// <see cref="MaxHeterozygousFalseNegativeRate"/>.</para>
/// <para><b>Confounding.</b> When another antigen is on every reactive antigen-positive cell of the primary
/// group and on none of the nonreactive ones (anti-M making the Jk(b+) M+ cells react, the Jk(b+) M− cells
/// heterozygous by chance), or antigens of antibodies not ruled out together cover the reactive cells while
/// absent from the nonreactive ones, they explain the picture as well as dosage, so neither the signature nor
/// the trend is read for this antibody (<see cref="DosageAssessment.ConfoundedBy"/>).</para>
/// </remarks>
public static class DosageEvidence
{
    /// <summary>One-sided significance level of the grade-trend test.</summary>
    public const double TrendAlpha = 0.05;
    /// <summary>Fewest cells in each of the homozygous and heterozygous groups before the trend is tested.</summary>
    public const int MinTrendCellsPerGroup = 2;
    /// <summary>Reactive homozygous donor cells needed for the dosage signature.</summary>
    public const int MinSignatureHomozygousReactive = 2;
    /// <summary>Reactive homozygous donor cells (and none nonreactive) needed before a rate is estimated.</summary>
    public const int MinHomozygousReactiveForRate = 2;
    /// <summary>Prior weight, in cells, of the lab's heterozygous false-negative rate in the estimate.</summary>
    public const double RatePriorCells = 4;
    /// <summary>Highest heterozygous false-negative rate the estimate may reach.</summary>
    public const double MaxHeterozygousFalseNegativeRate = 0.8;

    public const string Untreated = "untreated", Enzyme = "enzyme";
    private static readonly string[] PhaseNames = { "IS/RT", "37 °C", "AHG" };

    /// <summary>The groups, signature and estimated rate of one antigen.</summary>
    public sealed record Result(List<DosageAssessment> Groups, bool Signature, double? HeterozygousFalseNegativeRate);

    private sealed class DonorCell
    {
        public required RunContext Ctx { get; init; }
        public required PanelCell Cell { get; init; }
        public bool Homozygous { get; init; }
        public bool Reactive { get; set; }
        public bool Nonreactive { get; set; }
        public double[] Grades { get; } = new double[3];
        public double Strongest { get; set; }
    }

    public static Result Assess(AnalysisContext context, string antigen, string antibody, double baseRate)
    {
        var groups = new Dictionary<string, Dictionary<string, DonorCell>>(StringComparer.Ordinal);
        foreach (var (runId, reactions) in context.ScoringByRun)
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
            if (!ctx.TypesAntigen(antigen)) continue;
            if (ctx.GetAntigenEffect(antigen) == AntigenEffect.Destroyed) continue;
            if (context.ExcludedFromOrdinaryScores(ctx, antibody)) continue;
            string group;
            if (ctx.Run.CellTreatment == CellTreatment.None) group = Untreated;
            else if (ctx.IsEnzymeTreated) group = Enzyme;
            else continue;
            if (!groups.TryGetValue(group, out var donors))
                groups[group] = donors = new Dictionary<string, DonorCell>(StringComparer.Ordinal);
            var cells = context.CellsByNumber(ctx.Run.PanelId);
            foreach (var rxn in reactions)
            {
                if (rxn.CellNumber == "AC" || !cells.TryGetValue(rxn.CellNumber, out var cell)) continue;
                var zygosity = cell.Zygosity(antigen);
                if (zygosity is not (CellZygosity.Homozygous or CellZygosity.Heterozygous)) continue;
                bool pos = ctx.IsPositive(rxn), neg = !pos && ctx.IsNegative(rxn);
                if (!pos && !neg) continue;
                var donor = context.DonorKey(ctx.Run.PanelId, cell);
                if (!donors.TryGetValue(donor, out var d))
                    donors[donor] = d = new DonorCell { Ctx = ctx, Cell = cell, Homozygous = zygosity == CellZygosity.Homozygous };
                if (pos) d.Reactive = true; else d.Nonreactive = true;
                var g = PhaseGrades(ctx, rxn);
                for (int p = 0; p < 3; p++) d.Grades[p] = Math.Max(d.Grades[p], g[p]);
                d.Strongest = Math.Max(d.Strongest, g.Max());
            }
        }

        var assessments = new List<DosageAssessment>();
        foreach (var name in new[] { Untreated, Enzyme })
        {
            if (!groups.TryGetValue(name, out var donors) || donors.Count == 0) continue;
            // A donor both reactive and nonreactive in one group (two panels of one lot disagree) counts where it reacted.
            var list = donors.Values.ToList();
            var hom = list.Where(d => d.Homozygous).ToList();
            var het = list.Where(d => !d.Homozygous).ToList();
            var a = new DosageAssessment
            {
                Antibody = antibody,
                Antigen = antigen,
                Group = name,
                HomozygousReactive = hom.Count(d => d.Reactive),
                HomozygousNonreactive = hom.Count(d => !d.Reactive),
                HeterozygousReactive = het.Count(d => d.Reactive),
                HeterozygousNonreactive = het.Count(d => !d.Reactive),
                AvgHomozygous = hom.Count > 0 ? Math.Round(hom.Average(d => d.Strongest), 2) : 0,
                AvgHeterozygous = het.Count > 0 ? Math.Round(het.Average(d => d.Strongest), 2) : 0,
            };
            if (hom.Count >= MinTrendCellsPerGroup && het.Count >= MinTrendCellsPerGroup)
            {
                for (int p = 0; p < 3; p++)
                {
                    if (!list.Any(d => d.Grades[p] > 0)) continue;
                    var pv = MannWhitneyOneSidedP(hom.Select(d => d.Grades[p]).ToList(), het.Select(d => d.Grades[p]).ToList());
                    if (pv < a.TrendPValue)
                    {
                        a.TrendPValue = Math.Round(pv, 4);
                        a.Phase = PhaseNames[p];
                    }
                }
            }
            a.TrendPresent = a.TrendPValue <= TrendAlpha && a.AvgHomozygous > a.AvgHeterozygous;
            a.Signature = a.HomozygousReactive >= MinSignatureHomozygousReactive && a.HomozygousNonreactive == 0
                          && a.HeterozygousReactive == 0 && a.HeterozygousNonreactive >= 1;
            assessments.Add(a);
        }
        if (assessments.Count == 0) return new Result(assessments, false, null);

        var primary = assessments.FirstOrDefault(x => x.Group == Untreated && x.HomozygousReactive + x.HomozygousNonreactive + x.HeterozygousReactive + x.HeterozygousNonreactive > 0)
                      ?? assessments[0];
        bool contradicted = assessments.Any(x => x.HomozygousNonreactive > 0);
        // Another antigen carried by every reactive antigen-positive cell and by no nonreactive one
        // explains the picture as well as dosage does (anti-M making the Jk(b+) M+ cells react), so the
        // picture is not read as dosage evidence for this antibody.
        var confounder = Confounder(context, antigen, groups[primary.Group].Values.ToList());
        if (confounder != null)
        {
            primary.ConfoundedBy = confounder;
            primary.Signature = false;
            primary.TrendPresent = false;
        }
        bool signature = primary.Signature && !contradicted;

        double? rate = null;
        int hetTotal = primary.HeterozygousReactive + primary.HeterozygousNonreactive;
        if (primary.HomozygousReactive >= MinHomozygousReactiveForRate && primary.HomozygousNonreactive == 0 && hetTotal > 0)
        {
            var model = LikelihoodErrorModel.From(context.Settings);
            var estimate = (primary.HeterozygousNonreactive + RatePriorCells * baseRate) / (hetTotal + RatePriorCells);
            if (!(primary.TrendPresent || signature)) estimate = Math.Min(estimate, baseRate);
            rate = Math.Round(Math.Clamp(estimate, model.FalseNegative, MaxHeterozygousFalseNegativeRate), 4);
        }
        return new Result(assessments, signature, rate);
    }

    /// <summary>
    /// The antigen(s) that explain the picture as well as dosage does, or null: either one known antigen
    /// present on every reactive antigen-positive cell and typed absent on every nonreactive one (anti-M making
    /// the Jk(b+) M+ cells react), or antigens of antibodies not ruled out, each typed absent on every
    /// nonreactive antigen-positive cell, that together cover every reactive one (a second antibody whose cells
    /// happen to be the homozygous ones). The antithetical partner never counts (it is what makes a cell
    /// heterozygous).
    /// </summary>
    private static string? Confounder(AnalysisContext context, string antigen, List<DonorCell> donors)
    {
        var reactive = donors.Where(d => d.Reactive).ToList();
        var nonreactive = donors.Where(d => !d.Reactive).ToList();
        // Without a nonreactive antigen-positive cell there is no reactive / nonreactive split to explain.
        if (reactive.Count == 0 || nonreactive.Count == 0) return null;
        AntigenConstants.AntitheticalPairs.TryGetValue(antigen, out var partner);
        var covering = new List<string>();
        var covered = new HashSet<DonorCell>();
        foreach (var x in context.Antigens)
        {
            if (x == antigen || x == partner || !AntigenConstants.IsKnown(x)) continue;
            bool Present(DonorCell d) => d.Ctx.TypesAntigen(x) && d.Cell.HasTypedAntigen(x) && d.Ctx.IsAntigenPresent(d.Cell, x);
            bool Absent(DonorCell d) => d.Ctx.TypesAntigen(x) && d.Cell.HasTypedAntigen(x) && !d.Ctx.IsAntigenPresent(d.Cell, x);
            if (!nonreactive.All(Absent)) continue;
            var carriers = reactive.Where(Present).ToList();
            if (carriers.Count == reactive.Count) return x;
            if (carriers.Count == 0 || context.RuledOut.ContainsKey("anti-" + x)) continue;
            covering.Add(x);
            covered.UnionWith(carriers);
        }
        return covered.Count == reactive.Count ? string.Join(" + ", covering) : null;
    }

    /// <summary>Strength per phase: cold (IS/RT), 37 °C, IAT (AHG and IAT-like extras), interpretable phases only.</summary>
    internal static double[] PhaseGrades(RunContext ctx, Reaction rxn)
    {
        var grades = new double[3];
        grades[0] = ReactionGrade.Strength(ctx.GetInterpretedPhaseValue(rxn, "IS"));
        grades[1] = ReactionGrade.Strength(ctx.GetInterpretedPhaseValue(rxn, "C37"));
        grades[2] = ReactionGrade.Strength(ctx.GetInterpretedPhaseValue(rxn, "AHG"));
        foreach (var (phase, value) in rxn.ExtraPhases)
        {
            if (ExtraPhaseParser.IsDilution(phase) || !ctx.IsPhaseInterpretable(phase)) continue;
            var s = ReactionGrade.Strength(value);
            if (string.Equals(phase, "RT", StringComparison.OrdinalIgnoreCase)) grades[0] = Math.Max(grades[0], s);
            else if (ExtraPhaseParser.IsIatLike(phase)) grades[2] = Math.Max(grades[2], s);
        }
        return grades;
    }

    /// <summary>
    /// One-sided Mann–Whitney p that <paramref name="x"/> tends to be larger than <paramref name="y"/>:
    /// normal approximation of U with the tie correction of the variance and a continuity correction.
    /// 1 when either group is empty or every value is tied.
    /// </summary>
    public static double MannWhitneyOneSidedP(IReadOnlyList<double> x, IReadOnlyList<double> y)
    {
        int n1 = x.Count, n2 = y.Count, n = n1 + n2;
        if (n1 == 0 || n2 == 0) return 1;
        double u = 0;
        foreach (var a in x)
            foreach (var b in y)
                u += a > b ? 1 : a == b ? 0.5 : 0;
        double mean = n1 * n2 / 2.0;
        double ties = x.Concat(y).GroupBy(v => v).Sum(g => Math.Pow(g.Count(), 3) - g.Count());
        double variance = n1 * n2 / 12.0 * ((n + 1) - ties / (n * (n - 1.0)));
        if (variance <= 0) return 1;
        double z = (u - mean - 0.5) / Math.Sqrt(variance);
        return 1 - StandardNormalCdf(z);
    }

    /// <summary>The standard normal distribution function (Abramowitz and Stegun 7.1.26, error below 1.5e-7).</summary>
    public static double StandardNormalCdf(double z)
    {
        double t = 1 / (1 + 0.3275911 * Math.Abs(z) / Math.Sqrt(2));
        double erf = 1 - (((((1.061405429 * t - 1.453152027) * t) + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t
                     * Math.Exp(-z * z / 2);
        return z >= 0 ? (1 + erf) / 2 : (1 - erf) / 2;
    }
}
