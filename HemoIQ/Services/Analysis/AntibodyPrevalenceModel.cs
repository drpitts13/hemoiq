using System.Globalization;
using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>How often an alloantibody is met, as the solver's prior uses it.</summary>
public enum AntibodyFrequency
{
    /// <summary>The commonest alloantibodies in transfused and pregnant patients (anti-D, -C, -c, -E, -K, -Fya, -Jka, -M, -Lea).</summary>
    Common,
    /// <summary>Less common, but routinely seen (anti-e, -S, -s, -Jkb, -Fyb, -Leb, -N, -P1, -Cw, -Kpa).</summary>
    LessCommon,
    /// <summary>Everything else.</summary>
    Rare,
}

/// <summary>
/// The one prevalence prior of round 3 #22, used by both the multiple-antibody solver and the
/// likelihood: the embedded table antibody-priors.json (with its source), with the lab's own values
/// from Preferences (<see cref="LabSettings.AntibodyPriorOverrides"/>) on top. The solver's
/// frequency class is read from the same prior, so one number per antibody drives both. Each
/// analysis builds its own model from its settings snapshot (<see cref="AnalysisContext.Prevalence"/>),
/// and the overrides are recorded with the analysis (<see cref="AnalysisRuleTrace"/>).
/// </summary>
public sealed class AntibodyPrevalenceModel
{
    /// <summary>A prior at or above this is a common alloantibody (no solver prior cost).</summary>
    public const double CommonAtOrAbove = 0.04;
    /// <summary>A prior at or above this (and below <see cref="CommonAtOrAbove"/>) is less common.</summary>
    public const double LessCommonAtOrAbove = 0.005;
    /// <summary>Solver cost added to a set member by frequency class (the values the solver used before round 3).</summary>
    public const double CommonCost = 0, LessCommonCost = 0.15, RareCost = 0.35;

    private readonly AntibodyPriorTable _table;
    private readonly Dictionary<string, double> _overrides;

    private AntibodyPrevalenceModel(AntibodyPriorTable table, Dictionary<string, double> overrides)
    {
        _table = table;
        _overrides = overrides;
    }

    /// <summary>The model for one analysis: the embedded table and the settings' overrides (invalid entries are ignored).</summary>
    public static AntibodyPrevalenceModel For(LabSettings settings) =>
        For(AntibodyPriorTable.Default, settings.AntibodyPriorOverrides);

    public static AntibodyPrevalenceModel For(AntibodyPriorTable table, string? overrides)
    {
        _ = TryParseOverrides(overrides, out var parsed, out _); // invalid entries are dropped
        return new AntibodyPrevalenceModel(table, parsed);
    }

    public AntibodyPriorTable Table => _table;
    public IReadOnlyDictionary<string, double> Overrides => _overrides;

    /// <summary>The prior of an antibody and where it came from: "lab", "table" or "default".</summary>
    public (double Prior, string Source) PriorFor(string antibody)
    {
        var key = PatientHistory.AntibodyKey(antibody) ?? antibody;
        if (_overrides.TryGetValue(key, out var lab)) return (lab, "lab");
        var (p, fromTable) = _table.PriorFor(key);
        return (p, fromTable ? "table" : "default");
    }

    public AntibodyFrequency FrequencyOf(string antibody)
    {
        var p = PriorFor(antibody).Prior;
        return p >= CommonAtOrAbove ? AntibodyFrequency.Common
            : p >= LessCommonAtOrAbove ? AntibodyFrequency.LessCommon
            : AntibodyFrequency.Rare;
    }

    /// <summary>The solver's prevalence cost for a set member (before compound-Rh and patient-typing costs).</summary>
    public double SolverCost(string antibody) => FrequencyOf(antibody) switch
    {
        AntibodyFrequency.Common => CommonCost,
        AntibodyFrequency.LessCommon => LessCommonCost,
        _ => RareCost,
    };

    public PrevalencePriorUse Describe(string antibody)
    {
        var (prior, source) = PriorFor(antibody);
        return new PrevalencePriorUse
        {
            Antibody = PatientHistory.AntibodyKey(antibody) ?? antibody,
            Prior = prior,
            Source = source,
            Frequency = FrequencyOf(antibody).ToString(),
        };
    }

    /// <summary>
    /// Reads lab overrides, "anti-Kpa = 0.01; anti-Lua = 0.002" (separated by ';', ',' or new lines).
    /// Each antibody must name a known antigen (exact case) and its prior lie strictly between 0 and 1.
    /// The valid entries are returned even when some are refused; <paramref name="error"/> names the first problem.
    /// </summary>
    public static bool TryParseOverrides(string? text, out Dictionary<string, double> overrides, out string? error)
    {
        overrides = new Dictionary<string, double>(StringComparer.Ordinal);
        error = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        foreach (var raw in text.Split(new[] { ';', ',', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var entry = raw.Trim();
            if (entry.Length == 0) continue;
            var eq = entry.IndexOf('=');
            if (eq <= 0)
            {
                error ??= $"\"{entry}\" is not \"anti-X = prior\".";
                continue;
            }
            var name = entry[..eq].Trim();
            var antigen = name.StartsWith("anti-", StringComparison.OrdinalIgnoreCase) ? name[5..] : name;
            if (!AntigenConstants.IsKnown(antigen))
            {
                error ??= $"\"{name}\" is not a known antibody (exact case).";
                continue;
            }
            if (!double.TryParse(entry[(eq + 1)..].Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var prior)
                || prior <= 0 || prior >= 1)
            {
                error ??= $"The prior for anti-{antigen} must be a number between 0 and 1 (for example 0.01).";
                continue;
            }
            overrides["anti-" + antigen] = prior;
        }
        return error == null;
    }

    /// <summary>The overrides written back in a fixed order, "anti-Kpa=0.01; anti-Lua=0.002"; empty when none.</summary>
    public static string Format(IReadOnlyDictionary<string, double> overrides) =>
        string.Join("; ", overrides.OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => kv.Key + "=" + kv.Value.ToString("0.####", CultureInfo.InvariantCulture)));

    /// <summary>Normalizes override text for storage: valid entries only, in a fixed order.</summary>
    public static string Normalize(string? text)
    {
        _ = TryParseOverrides(text, out var parsed, out _); // invalid entries are dropped
        return Format(parsed);
    }
}
