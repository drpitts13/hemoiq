using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 20. Multiple-antibody separation: for antibodies that meet the identification rule,
/// checks the suggested criterion that each is shown on cells negative for the others'
/// antigens. Antibodies in the patient's history are exempt as the rules allow.
/// </summary>
public sealed class SeparationStage : IAnalysisStage
{
    public string Name => "MultipleAntibodySeparation";

    public string Execute(AnalysisContext context)
    {
        var result = context.RequireResult();
        result.SeparationEvaluations = Evaluate(
            context,
            context.SuspectedStatistics.Where(s => s.Value.MeetsIdentificationRule).Select(s => s.Key),
            context.CellListsByPanel());
        var unmet = result.SeparationEvaluations.Count(e => !e.MeetsCriterion);
        return result.SeparationEvaluations.Count == 0
            ? "fewer than two identified antibodies"
            : $"{result.SeparationEvaluations.Count} evaluated, {unmet} short of the criterion";
    }

    /// <summary>Evaluates the separation criterion for the called antibodies.</summary>
    public static List<SeparationEvaluation> Evaluate(
        AnalysisContext context,
        IEnumerable<string> called,
        IReadOnlyDictionary<int, List<PanelCell>> cellsByPanel)
    {
        var db = context.Database;
        var settings = context.Settings;
        var historical = new HashSet<string>(StringComparer.Ordinal);
        if (db.GetSpecimen(context.SpecimenId) is Specimen specimen)
        {
            var transfusion = TransfusionContext.Assess(
                specimen.TransfusionStatus, specimen.LastTransfusionDate, specimen.CreatedDate,
                settings.RecentTransfusionWindowDays, specimen.Phenotype, specimen.Notes, specimen.TransfusionProducts);
            var typing = PatientTypingParser.Parse(
                specimen.Phenotype, specimen.PreviousAntibodies, specimen.Notes, specimen.Genotype, transfusion);
            var prior = PatientHistory.ConfirmedAntibodies(PatientHistory.OtherSpecimens(db, specimen))
                .Select(p => p.Antibody);
            foreach (var ab in typing.HistoricalAntibodies.Concat(prior))
                if (MultipleAntibodySeparation.AntigenOf(ab) is string ag)
                    historical.Add("anti-" + ag);
        }
        return MultipleAntibodySeparation.Evaluate(
            called, context.ByRun, context.Contexts, cellsByPanel, settings.SeparationCellCount, context.Rules, historical,
            context.ExcludedFromOrdinaryScores);
    }
}
