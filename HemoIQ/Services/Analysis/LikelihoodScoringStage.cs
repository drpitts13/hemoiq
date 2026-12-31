using System.IO;
using System.Text.Json;
using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 28. Supporting evidence beside the Fisher score for each suspected antibody: a likelihood
/// ratio from the four cell groups (antigen-positive reactive and nonreactive, antigen-negative
/// reactive and nonreactive) under a stated error model, and a posterior probability from a
/// population prior (embedded table antibody-priors.json). Also states the identification-rule
/// status explicitly (met as 3 + 3, met by the lab's smaller rule, or what is missing).
/// It reads the scores and counts and changes no verdict: the suspected list, the rule-outs and
/// <see cref="SuspectedStatistics.MeetsIdentificationRule"/> are left exactly as they were.
/// </summary>
/// <remarks>
/// Model. If the antibody is present (H1) an antigen-positive cell reacts with probability
/// 1 − FN (1 − FNhet for a heterozygous cell of a dosage antigen) and an antigen-negative cell reacts
/// with probability FP. If it is absent (H0) every cell reacts with the same probability q, the
/// smoothed share of reactive cells among the cells counted, q = (R + 1) / (N + 2). Each counted
/// reaction contributes once, multiplied by its run's evidence weight (the weight the Fisher table
/// uses). LR = P(observations | H1) / P(observations | H0); posterior = p·LR / (p·LR + 1 − p).
/// The same donor cell tested in several runs or panels counts once (round 3 #4), at its best run's
/// weight. The prior is the analysis's one prevalence model (round 3 #22: the embedded table with the
/// lab's overrides), shared with the multiple-antibody solver; in a weak batch the heterozygous
/// false-negative rate is raised (round 3 #9). The figure is support for review, not a probability of diagnosis.
/// </remarks>
public sealed class LikelihoodScoringStage : IAnalysisStage
{
    public string Name => "LikelihoodScoring";

    public string Execute(AnalysisContext context)
    {
        var result = context.RequireResult();
        var model = ErrorModelFor(context);
        result.Likelihoods = new Dictionary<string, CandidateLikelihood>(StringComparer.Ordinal);
        result.PrevalencePriors = new List<PrevalencePriorUse>();
        foreach (var antibody in result.Suspected.Keys)
        {
            var antigen = antibody.StartsWith("anti-", StringComparison.Ordinal) ? antibody[5..] : antibody;
            if (!AntigenConstants.IsKnown(antigen)) continue;
            var counts = GatherCounts(context, antigen, antibody);
            if (counts.Total <= 0) continue;
            // The one prevalence prior (round 3 #22): the table with the lab's overrides.
            var (prior, source) = context.Prevalence.PriorFor(antibody);
            // The panel's own heterozygous false-negative rate for this antibody when its dosage evidence gives one (round 3 #7).
            var likelihood = Compute(antibody, antigen, counts, ModelFor(context, model, antibody), prior, source != "default");
            likelihood.PriorSource = source;
            likelihood.Model = "binary";
            result.Likelihoods[antibody] = likelihood;
            result.PrevalencePriors.Add(context.Prevalence.Describe(antibody));
        }
        // The grade-aware likelihood of every candidate, ruled-out ones included (round 3 #19).
        result.EvidenceLikelihoods = new Dictionary<string, CandidateLikelihood>(StringComparer.Ordinal);
        foreach (var antigen in context.Antigens)
        {
            if (!AntigenConstants.IsKnown(antigen)) continue;
            var ordinal = OrdinalLikelihood.Compute(context, "anti-" + antigen, antigen);
            if (ordinal != null) result.EvidenceLikelihoods["anti-" + antigen] = ordinal;
        }
        return $"{result.Likelihoods.Count} likelihood ratio(s) as supporting evidence, {result.EvidenceLikelihoods.Count} grade-aware; verdicts unchanged" +
               (context.WeakReactivity?.IsWeak == true ? $"; weak batch, heterozygous false-negative {model.HeterozygousFalseNegative * 100:0}%" : "");
    }

    /// <summary>
    /// <paramref name="model"/> with the heterozygous false-negative rate the panel's dosage evidence gives
    /// <paramref name="antibody"/> (round 3 #7), or <paramref name="model"/> itself without one.
    /// </summary>
    public static LikelihoodErrorModel ModelFor(AnalysisContext context, LikelihoodErrorModel model, string antibody)
    {
        if (!context.HeterozygousFalseNegativeRates.TryGetValue(antibody, out var rate)) return model;
        return new LikelihoodErrorModel
        {
            FalsePositive = model.FalsePositive,
            FalseNegative = model.FalseNegative,
            HeterozygousFalseNegative = rate,
        };
    }

    /// <summary>
    /// The lab's error model, with the weak-batch false-negative rate when the panel's reactions are weak
    /// overall (round 3 #9). In a weak batch the rate applies to every antigen-positive cell, homozygous
    /// ones included: when everything reacts w+ to 1+, a double-dose cell can also read just negative, so
    /// a single nonreactive homozygous cell is no longer firm evidence against.
    /// </summary>
    public static LikelihoodErrorModel ErrorModelFor(AnalysisContext context)
    {
        var model = LikelihoodErrorModel.From(context.Settings);
        if (context.WeakReactivity?.IsWeak != true) return model;
        var weakRate = context.WeakReactivity.HeterozygousFalseNegativePercent / 100.0;
        return new LikelihoodErrorModel
        {
            FalsePositive = model.FalsePositive,
            FalseNegative = Math.Max(model.FalseNegative, weakRate),
            HeterozygousFalseNegative = Math.Max(model.HeterozygousFalseNegative, weakRate),
        };
    }

    /// <summary>
    /// Weighted counts of the four cell groups for one antigen, over the same runs and cells as the
    /// Fisher score (antigen typed and intact, run not excluded for the antibody, autocontrol skipped).
    /// </summary>
    public static LikelihoodCounts GatherCounts(AnalysisContext context, string antigen, string antibody)
    {
        // Each donor counts once (round 3 #4): its best run's weight, split in proportion when the
        // runs disagree. Variable-expression antigens (shared list, round 3 #5) count with the
        // heterozygous rate, since a genuine antibody often misses a cell carrying them.
        const int posFull = 0, negFull = 1, posHet = 2, negHet = 3, posNeg = 4, negNeg = 5;
        var tally = new DonorIdentity.Tally();
        var dosage = AntigenExpression.HasDosage(antigen);
        var variable = AntigenExpression.IsVariable(antigen);
        foreach (var (runId, runReactions) in context.ByRun)
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
            if (!ctx.TypesAntigen(antigen)) continue;
            if (AntigenTreatmentEffects.GetCellEffect(ctx.Run.CellTreatment, antigen) == AntigenEffect.Destroyed)
                continue;
            if (context.ExcludedFromOrdinaryScores(ctx, antibody)) continue;
            var weight = ctx.EvidenceWeight;
            var cells = context.CellsByNumber(ctx.Run.PanelId);
            foreach (var rxn in runReactions)
            {
                if (rxn.CellNumber == "AC") continue;
                if (!cells.TryGetValue(rxn.CellNumber, out var cell)) continue;
                if (!cell.HasTypedAntigen(antigen)) continue;
                var present = ctx.IsAntigenPresent(cell, antigen);
                var reactive = ctx.IsPositive(rxn);
                var donor = context.DonorKey(ctx.Run.PanelId, cell);
                if (!present)
                    tally.Add(donor, reactive ? posNeg : negNeg, weight);
                else if (variable || (dosage && !cell.IsHomozygousFor(antigen)))
                    tally.Add(donor, reactive ? posHet : negHet, weight);
                else
                    tally.Add(donor, reactive ? posFull : negFull, weight);
            }
        }
        return new LikelihoodCounts
        {
            AgPositiveReactive = tally.Group(posFull),
            AgPositiveNonreactive = tally.Group(negFull),
            HeterozygousReactive = tally.Group(posHet),
            HeterozygousNonreactive = tally.Group(negHet),
            AgNegativeReactive = tally.Group(posNeg),
            AgNegativeNonreactive = tally.Group(negNeg),
        };
    }

    /// <summary>The likelihood ratio and posterior for hand-built counts (see the class remarks).</summary>
    public static CandidateLikelihood Compute(
        string antibody, string antigen, LikelihoodCounts c, LikelihoodErrorModel model, double prior, bool priorFromTable)
    {
        var q = (c.Reactive + 1.0) / (c.Total + 2.0);
        double fp = model.FalsePositive, fn = model.FalseNegative, fnHet = model.HeterozygousFalseNegative;
        var log10 =
            c.AgPositiveReactive * Math.Log10((1 - fn) / q) +
            c.AgPositiveNonreactive * Math.Log10(fn / (1 - q)) +
            c.HeterozygousReactive * Math.Log10((1 - fnHet) / q) +
            c.HeterozygousNonreactive * Math.Log10(fnHet / (1 - q)) +
            c.AgNegativeReactive * Math.Log10(fp / q) +
            c.AgNegativeNonreactive * Math.Log10((1 - fp) / (1 - q));
        var lr = Math.Pow(10, log10);
        double posterior;
        if (double.IsPositiveInfinity(lr)) posterior = 1;
        else posterior = prior * lr / (prior * lr + (1 - prior));
        return new CandidateLikelihood
        {
            Antibody = antibody,
            Antigen = antigen,
            Counts = c,
            NullReactiveRate = q,
            Log10LikelihoodRatio = log10,
            LikelihoodRatio = lr,
            Prior = prior,
            PriorFromTable = priorFromTable,
            Posterior = posterior,
            ErrorModel = model.Describe(),
        };
    }

    /// <summary>
    /// The identification-rule status in words. Agrees with
    /// <see cref="SuspectedStatistics.MeetsIdentificationRule"/>, which it does not change.
    /// </summary>
    public static IdentificationRuleCheck CheckRule(SuspectedStatistics st)
    {
        var k = st.IdentificationRequired is >= 1 and <= 3 ? st.IdentificationRequired : 3;
        var pos = st.PositiveAgPositiveCount;
        var neg = st.NegativeAgNegativeCount;
        var conflicts = st.ConflictingCells.Count;
        var check = new IdentificationRuleCheck
        {
            Required = k,
            AgPositiveReactive = pos,
            AgNegativeNonreactive = neg,
            MeetsLabRule = st.MeetsIdentificationRule,
            MeetsThreePlusThree = st.MeetsIdentificationRule && pos >= 3 && neg >= 3 && conflicts == 0,
        };
        if (check.MeetsThreePlusThree)
        {
            check.Status = "Meets 3 + 3";
            return check;
        }
        if (check.MeetsLabRule && st.RuleMetBy == "fisher" && st.IdentificationPValue is double p)
        {
            check.Missing = MissingFor(3, pos, neg);
            check.Status = FormattableString.Invariant(
                $"Meets Fisher p ≤ 0.05 (p = {p:0.000}) with {pos} + {neg} cells; 3 + 3 not met ({string.Join(" and ", check.Missing)})");
            return check;
        }
        if (check.MeetsLabRule)
        {
            check.Missing = MissingFor(3, pos, neg);
            check.Status = $"Meets the {k} + {k} rule with {pos} + {neg} cells; 3 + 3 not met ({string.Join(" and ", check.Missing)})";
            return check;
        }
        check.Missing = MissingFor(k, pos, neg);
        if (conflicts > 0)
            check.Missing.Add($"{conflicts} antigen-positive cell{(conflicts == 1 ? "" : "s")} that should have reacted did not ({string.Join("; ", st.ConflictingCells)})");
        check.Status = check.Missing.Count == 0
            ? $"Not met ({k} + {k})"
            : $"Not met ({k} + {k}): {string.Join(" and ", check.Missing)}";
        return check;
    }

    private static List<string> MissingFor(int k, int pos, int neg)
    {
        var missing = new List<string>();
        if (pos < k)
            missing.Add($"needs {k - pos} more antigen-positive reactive cell{(k - pos == 1 ? "" : "s")}");
        if (neg < k)
            missing.Add($"needs {k - neg} more antigen-negative nonreactive cell{(k - neg == 1 ? "" : "s")}");
        return missing;
    }
}

/// <summary>
/// Prior probabilities of alloantibody specificities, read once from the embedded table
/// antibody-priors.json (with its source). Antibodies not listed get the table's default prior.
/// </summary>
public sealed class AntibodyPriorTable
{
    private static readonly Lazy<AntibodyPriorTable> Loaded = new(() => Parse(EmbeddedData.ReadText("antibody-priors.json")));

    private readonly Dictionary<string, double> _priors;

    private AntibodyPriorTable(Dictionary<string, double> priors, double defaultPrior, string source, int version)
    {
        _priors = priors;
        DefaultPrior = defaultPrior;
        Source = source;
        Version = version;
    }

    public static AntibodyPriorTable Default => Loaded.Value;

    public double DefaultPrior { get; }
    public string Source { get; }
    public int Version { get; }
    public IReadOnlyDictionary<string, double> Priors => _priors;

    public (double Prior, bool FromTable) PriorFor(string antibody)
    {
        var key = PatientHistory.AntibodyKey(antibody) ?? antibody;
        return _priors.TryGetValue(key, out var p) ? (p, true) : (DefaultPrior, false);
    }

    /// <summary>Parses and validates a priors table: known antigens, no duplicates, 0 &lt; prior &lt; 1.</summary>
    public static AntibodyPriorTable Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.GetProperty("format").GetString() != "hemoiq-antibody-priors")
            throw new InvalidDataException("The antibody prior table has the wrong format.");
        var source = root.GetProperty("source").GetString() ?? "";
        if (string.IsNullOrWhiteSpace(source))
            throw new InvalidDataException("The antibody prior table must name its source.");
        var defaultPrior = root.GetProperty("defaultPrior").GetDouble();
        var priors = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var entry in root.GetProperty("priors").EnumerateArray())
        {
            var antibody = entry.GetProperty("antibody").GetString() ?? "";
            var prior = entry.GetProperty("prior").GetDouble();
            var antigen = antibody.StartsWith("anti-", StringComparison.Ordinal) ? antibody[5..] : "";
            if (!AntigenConstants.IsKnown(antigen))
                throw new InvalidDataException($"The antibody prior table names an unknown antibody \"{antibody}\".");
            if (prior <= 0 || prior >= 1)
                throw new InvalidDataException($"The prior for {antibody} must be between 0 and 1.");
            if (!priors.TryAdd(PatientHistory.AntibodyKey(antibody) ?? antibody, prior))
                throw new InvalidDataException($"The antibody prior table lists {antibody} twice.");
        }
        if (defaultPrior <= 0 || defaultPrior >= 1)
            throw new InvalidDataException("The default prior must be between 0 and 1.");
        return new AntibodyPriorTable(priors, defaultPrior, source, root.GetProperty("version").GetInt32());
    }
}
