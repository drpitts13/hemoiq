using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 18. Phenotype and history evidence: assesses the transfusion and transplant context,
/// parses the patient's typing, genotype and earlier phenotype, adds antibodies confirmed on
/// other specimens, and writes the review notes (antigen-negative requirements, specimen dating,
/// passive anti-D, transfusion history, expired reagents, untyped panel cells, hemolysis and
/// patient sex).
/// </summary>
public sealed class PatientHistoryStage : IAnalysisStage
{
    public string Name => "PatientHistory";

    public string Execute(AnalysisContext context)
    {
        var db = context.Database;
        var result = context.RequireResult();
        context.Transfusion = ApplyPatientTyping(context, result);
        if (db.GetSpecimen(context.SpecimenId) is Specimen hemolysisSource)
        {
            result.TransfusionRequirementNotes.InsertRange(0,
                SpecimenHemolysis.ReviewNotes(hemolysisSource.Hemolysis, context.Reactions));
            result.TransfusionRequirementNotes.InsertRange(0,
                PatientSexCheck.ReviewNotes(db.GetPatient(hemolysisSource.Mrn), hemolysisSource));
        }
        return $"{result.PatientTypingConsiderations.Count} patient-typing consideration(s), " +
               $"{result.TransfusionRequirementNotes.Count} review note(s)" +
               (result.PatientPhenotypeUnreliable ? ", phenotype unreliable" : string.Empty);
    }

    private static TransfusionAssessment? ApplyPatientTyping(AnalysisContext context, AnalysisResult result)
    {
        var db = context.Database;
        var settings = context.Settings;
        var specimen = db.GetSpecimen(context.SpecimenId);
        if (specimen == null) return null;
        var historyFinding = TransfusionHistoryCheck.Find(db, specimen, settings.RecentTransfusionWindowDays);
        var transfusion = TransfusionHistoryCheck.Apply(TransplantContext.Apply(TransfusionContext.Assess(
            specimen.TransfusionStatus, specimen.LastTransfusionDate, specimen.CreatedDate,
            settings.RecentTransfusionWindowDays, specimen.Phenotype, specimen.Notes, specimen.TransfusionProducts),
            db.GetPatient(specimen.Mrn), specimen.CollectedAt ?? specimen.CreatedDate), historyFinding);
        // The specimen's genotype text, plus the patient's imported molecular genotype when there is one.
        var genotype = GenotypeReportImport.CombinedGenotype(specimen.Genotype, db.GetPatientGenotype(specimen.Mrn));
        var typing = PatientTypingParser.Parse(
            specimen.Phenotype, specimen.PreviousAntibodies, specimen.Notes, genotype, transfusion);
        result.PatientPhenotypeUnreliable = typing.PhenotypeUnreliable;
        result.TransfusionContextNote = transfusion.Explanation;
        result.PatientTypingConsiderations = PatientTypingParser.Evaluate(typing);
        if (HistoricalPhenotype.Find(db, specimen, typing, settings.RecentTransfusionWindowDays) is { } earlier)
        {
            result.PatientTypingConsiderations.AddRange(earlier.Considerations);
            result.TransfusionContextNote = (string.IsNullOrEmpty(result.TransfusionContextNote) ? "" : result.TransfusionContextNote + " ") +
                $"The patient's earlier phenotype from {earlier.Specimen.AccessionNumber} ({earlier.CollectedOn}, \"{earlier.Specimen.Phenotype!.Trim()}\"), " +
                "typed before this transfusion context, is used as patient-typing evidence instead.";
        }
        var priorConfirmed = PatientHistory.ConfirmedAntibodies(PatientHistory.OtherSpecimens(db, specimen));
        var known = typing.HistoricalAntibodies
            .Concat(priorConfirmed.Select(p => p.Antibody))
            .Concat(FinalAntibodyParser.Split(specimen.FinalAntibodies));
        result.TransfusionRequirementNotes = TransfusionRequirementCheck.MissingAntigenNegative(
            known, db.GetPatient(specimen.Mrn), specimen.Mrn);
        if (SpecimenDating.Check(specimen, settings.DefaultSpecimenDatingDays,
                settings.DatingTransfusionLookbackDays) is string dating)
            result.TransfusionRequirementNotes.Insert(0, dating);
        var antiD = result.Suspected.ContainsKey("anti-D") ||
                    FinalAntibodyParser.Split(specimen.FinalAntibodies).Contains("anti-D", StringComparer.OrdinalIgnoreCase);
        if (PassiveAntiDAssessment.Note(specimen, db.GetRhigDoses(specimen.Mrn),
                string.IsNullOrWhiteSpace(specimen.Mrn) ? db.GetTiterResults(specimen.AccessionNumber) : db.GetTiterResultsByMrn(specimen.Mrn!),
                antiD, settings.RhigPassiveWindowDays) is string passive)
            result.TransfusionRequirementNotes.Insert(0, passive);
        // Round 3 #26: weak and D-only reactivity within the RhIG window reads as probably passive.
        result.PassiveAntiD = PassiveAntiDCheck.Assess(context, specimen, db.GetRhigDoses(specimen.Mrn), settings.RhigPassiveWindowDays);
        if (result.PassiveAntiD is { } passiveFinding)
            result.TransfusionRequirementNotes.Insert(0, passiveFinding.Explanation);
        if (historyFinding != null)
            result.TransfusionRequirementNotes.Insert(0, historyFinding.Note);
        foreach (var expired in ExpiredReagentCheck.Check(db, specimen.AccessionNumber))
            result.TransfusionRequirementNotes.Insert(0, expired.Note);
        foreach (var panel in db.GetSpecimenPanels(specimen.AccessionNumber))
        {
            var cells = db.GetPanelCells(panel.PanelId);
            var untyped = PanelIntegrityCheck.UntypedCells(cells);
            if (untyped.Count == 0) continue;
            var total = cells.Count(c => !string.Equals(c.CellNumber, "AC", StringComparison.OrdinalIgnoreCase));
            result.TransfusionRequirementNotes.Insert(0,
                $"{panel.Name}: {PanelIntegrityCheck.DescribeUntyped(panel, untyped, total)} " +
                "Enter the typing from the vendor antigram on Panels, then re-analyze.");
        }
        foreach (var prior in priorConfirmed)
        {
            if (typing.HistoricalAntibodies.Any(h => PatientHistory.AntibodyKey(h) == prior.Antibody))
                continue;
            result.PatientTypingConsiderations.Add(new PatientTypingConsideration
            {
                Antibody = prior.Antibody,
                Antigen = prior.Antibody[5..],
                Kind = PatientTypingKind.Historical,
                Explanation = prior.Explanation,
            });
        }
        return transfusion;
    }
}
