using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 18. Notes on special grades (weak, mixed field, hemolysis, extra-phase reactivity
/// without AHG), a mixed-field autocontrol or DAT after transfusion, and eluate evidence.
/// </summary>
public sealed class SpecialReactionNotesStage : IAnalysisStage
{
    public string Name => "SpecialReactionNotes";

    public string Execute(AnalysisContext context)
    {
        var db = context.Database;
        var result = context.RequireResult();
        var transfusion = context.Transfusion;
        result.SpecialReactionNotes = DescribeSpecialGrades(context.Reactions);
        result.SpecialReactionNotes.AddRange(
            TransfusionContext.DescribeMixedFieldAutocontrol(context.Reactions, transfusion));
        if (db.GetSpecimen(context.SpecimenId) is Specimen eluateSource)
            result.SpecialReactionNotes.AddRange(
                EluateEvidence.Describe(db, eluateSource, result.Suspected.Keys, transfusion));
        var datProfile = db.GetSpecimen(context.SpecimenId)?.Dat;
        if (datProfile != null)
            result.SpecialReactionNotes.AddRange(
                TransfusionContext.DescribeMixedFieldDat(datProfile, transfusion));
        return $"{result.SpecialReactionNotes.Count} special reaction note(s)";
    }

    public static List<string> DescribeSpecialGrades(IEnumerable<Reaction> reactions)
    {
        var notes = new List<string>();
        foreach (var rxn in reactions)
        {
            if (string.Equals(rxn.CellNumber, "AC", StringComparison.OrdinalIgnoreCase))
                continue;
            var phases = new List<(string Phase, string Value)>
            {
                ("IS", rxn.IS), ("37°C", rxn.C37), ("AHG", rxn.AHG)
            };
            foreach (var (phase, val) in rxn.ExtraPhases)
                phases.Add((phase, val));
            foreach (var (phase, val) in phases)
            {
                var canon = ReactionGrade.Normalize(val);
                if (canon is ReactionGrade.Weak or ReactionGrade.MixedField or ReactionGrade.Hemolysis)
                {
                    notes.Add(
                        $"Cell {rxn.CellNumber} {phase} is {ReactionGrade.Describe(canon)}; " +
                        "treat as reactive evidence, not a rule-out.");
                }
                else if (phase is not ("IS" or "37°C" or "AHG")
                         && ReactionGrade.IsPositive(val)
                         && !ReactionGrade.IsPositive(rxn.AHG))
                {
                    notes.Add(
                        $"Cell {rxn.CellNumber} {phase} is {ReactionGrade.Describe(val)} while AHG is {ReactionGrade.Describe(rxn.AHG)}; " +
                        "treat as phase-specific reactivity, not a rule-out.");
                }
            }
        }
        return notes;
    }
}
