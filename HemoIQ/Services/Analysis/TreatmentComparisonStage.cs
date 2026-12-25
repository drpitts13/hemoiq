namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 22. Treated-versus-untreated comparisons: enzyme (ficin, papain), DTT and adsorption
/// (allogeneic and autoadsorption) patterns, then the sorted list of runs left out of ordinary
/// scores (<see cref="Models.AnalysisResult.AdsorptionScoreExclusions"/>).
/// </summary>
public sealed class TreatmentComparisonStage : IAnalysisStage
{
    public string Name => "TreatmentComparisons";

    public string Execute(AnalysisContext context)
    {
        var result = context.RequireResult();
        var cellsByPanel = context.CellListsByPanel();
        EnzymeTreatmentPatternClassifier.Apply(result, context.ByRun, context.Contexts, cellsByPanel, context.CrossPanelComparisons);
        DttTreatmentPatternClassifier.Apply(result, context.ByRun, context.Contexts, cellsByPanel, context.CrossPanelComparisons);
        result.CrossPanelTreatmentComparisons = context.CrossPanelComparisons.Values
            .OrderBy(c => c.TreatedRunId)
            .ToList();
        AbsorptionPatternClassifier.Apply(result, context.ByRun, context.Contexts, cellsByPanel);
        result.AdsorptionScoreExclusions = context.ScoreExclusions
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToList();
        return $"{result.AbsorptionConclusions.Count} absorption conclusion(s), " +
               $"{result.AdsorptionScoreExclusions.Count} score exclusion(s)";
    }
}
