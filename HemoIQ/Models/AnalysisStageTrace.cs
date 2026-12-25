namespace HemoIQ.Models;

/// <summary>
/// One stage of the antibody identification pipeline as it ran for a specimen: its position,
/// how long it took, and a short summary of what it produced. Diagnostic trace for review and
/// performance work; it is not part of the persisted analysis snapshot.
/// </summary>
public class AnalysisStageTrace
{
    /// <summary>1-based position of the stage in the pipeline.</summary>
    public int Order { get; set; }
    public string Stage { get; set; } = string.Empty;
    public double ElapsedMilliseconds { get; set; }
    /// <summary>Suspected antibodies before the stage ran.</summary>
    public int SuspectedBefore { get; set; }
    /// <summary>Suspected antibodies after the stage ran.</summary>
    public int SuspectedAfter { get; set; }
    /// <summary>Antibodies meeting the rule-out criteria after the stage ran.</summary>
    public int RuledOutAfter { get; set; }
    public string Summary { get; set; } = string.Empty;

    public override string ToString() =>
        $"{Order}. {Stage} ({ElapsedMilliseconds:0.0} ms, suspected {SuspectedBefore} -> {SuspectedAfter}, " +
        $"ruled out {RuledOutAfter}): {Summary}";
}
