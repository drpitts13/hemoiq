using System.IO;
using System.Text.Json;
using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 23. Supporting evidence beside the Fisher score for each suspected antibody: a likelihood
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
/// Reactions are assumed independent, which overstates the evidence when the same cell is tested in
/// several runs; the figure is support for review, not a probability of diagnosis.
/// </remarks>
public sealed class LikelihoodScoringStage : IAnalysisStage
{
    public string Name => "LikelihoodScoring";

    public string Execute(AnalysisContext context)
    {
        var result = context.RequireResult();
        var model = LikelihoodErrorModel.From(context.Settings);
        result.Likelihoods = new Dictionary<string, CandidateLikelihood>(StringComparer.Ordinal);
        foreach (var antibody in result.Suspected.Keys)
        {
            var antigen = antibody.StartsWith("anti-", StringComparison.Ordinal) ? antibody[5..] : antibody;
            if (!AntigenConstants.IsKnown(antigen)) continue;
            var counts = GatherCounts(context, antigen, antibody);
            if (counts.Total <= 0) continue;
            var (prior, fromTable) = AntibodyPriorTable.Default.PriorFor(antibody);
            result.Likelihoods[antibody] = Compute(antibody, antigen, counts, model, prior, fromTable);
        }
        return $"{result.Likelihoods.Count} likelihood ratio(s) as supporting evidence; verdicts unchanged";
    }

    /// <summary>
    /// Weighted counts of the four cell groups for one antigen, over the same runs and cells as the
    /// Fisher score (antigen typed and intact, run not excluded for the antibody, autocontrol skipped).
    /// </summary>
    public static LikelihoodCounts GatherCounts(AnalysisContext context, string antigen, string antibody)
    {
        var counts = new LikelihoodCounts();
        var dosage = AntigenConstants.AntitheticalPairs.ContainsKey(antigen);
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
                if (!present)
                {
                    if (reactive) counts.AgNegativeReactive += weight;
                    else counts.AgNegativeNonreactive += weight;
                }
                else if (dosage && !cell.IsHomozygousFor(antigen))
                {
                    if (reactive) counts.HeterozygousReactive += weight;
                    else counts.HeterozygousNonreactive += weight;
                }
                else
                {
                    if (reactive) counts.AgPositiveReactive += weight;
                    else counts.AgPositiveNonreactive += weight;
                }
            }
        }
        return counts;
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
        if (check.MeetsLabRule)
        {
            check.Missing = MissingFor(3, pos, neg);
            check.Status = $"Meets lab rule {k} + {k} with {pos} + {neg} cells; 3 + 3 not met ({string.Join(" and ", check.Missing)})";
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
