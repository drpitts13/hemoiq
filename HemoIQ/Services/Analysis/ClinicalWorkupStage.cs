using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 30. Clinical workflow notes (round 2 #11, #13, #15, #18, #20), added after the
/// suggestions are built and before the result is stored: anti-CD38 interference and DTT
/// guidance, the warm-autoantibody adsorption plan and what each adsorbed aliquot rules out, the
/// eluate interpretation, evanescent antibodies in the patient's history that are not suspected
/// now, and the specimen age. Notes only: it changes no candidate, score, rank or rule-out.
/// </summary>
public sealed class ClinicalWorkupStage : IAnalysisStage
{
    public string Name => "ClinicalWorkup";

    public string Execute(AnalysisContext context)
    {
        var db = context.Database;
        var result = context.RequireResult();
        var settings = context.Settings;
        if (db.GetSpecimen(context.SpecimenId) is not Specimen specimen) return "specimen not found; no workup notes";
        var notes = new List<string>();

        var untreatedPanreactive = context.Contexts.Values
            .Where(c => c.Run.IsUntreated)
            .Any(c => context.ByRun.TryGetValue(c.Run.RunId, out var rxns) && AnalysisRules.IsPanreactive(c, rxns, out _, out _));
        var hasDtt = context.Runs.Any(r => r.CellTreatment == CellTreatment.DTT);
        if (AntiCd38Interference.Note(db.GetPatientMedication(specimen.Mrn), untreatedPanreactive, hasDtt) is string cd38)
            notes.Add(cd38);
        else if (InterferenceStage.UnrecordedAntiCd38Note(context.Interference) is string ask)
            notes.Add(ask);

        var (plan, aliquots) = WarmAutoWorkup.ForSpecimen(db, specimen, settings);
        if (plan.Applies) notes.Add(plan.Text);
        notes.AddRange(aliquots.Select(a => a.Text));

        notes.AddRange(EluateInterpretation.ForSpecimen(db, specimen, settings).Select(e => e.Evidence));

        foreach (var h in AntibodyHistoryCard.For(db, specimen, settings.EvanescentAntigenList())
                     .Where(h => h.IsEvanescent && !result.Suspected.ContainsKey(h.Antibody)))
            notes.Add($"{h.Antibody} is in the patient's antibody history ({h.DatesDisplay}) and is evanescent: it may be below " +
                      $"detection now. Keep giving {AntigenNegativeRequirement.Display(h.Antibody[5..])} units. Evidence for review, not a diagnosis.");

        if (SpecimenAgeCheck.Warning(specimen, settings, DateTime.Now) is string age)
            notes.Add(age);

        result.ClinicalWorkupNotes = notes;
        result.Suggestions.AddRange(notes.Select(n => "WORKUP: " + n));
        return $"{notes.Count} clinical workup note(s)";
    }
}
