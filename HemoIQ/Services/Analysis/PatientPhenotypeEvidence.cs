using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// The patient's own typing as evidence in the main score (round 3 #21). An alloantibody is made by
/// a patient who lacks the antigen, so:
/// <list type="bullet">
/// <item>antigen-negative typing supports the antibody (<see cref="NegativeSupport"/> is added to its
/// score, only when it is already suspected, so typing alone never makes a suspect);</item>
/// <item>antigen-positive typing strongly marks it down (<see cref="PositivePenalty"/>), but never below
/// the suspicion threshold, and the reason names what it suggests: an autoantibody with that
/// apparent specificity, a variant antigen (partial D, partial C/c/e, Fy GATA...), or a typing error;</item>
/// <item>a genotype naming a variant allele for the antigen gives no mark-down (an alloantibody to the
/// missing part of a partial antigen is expected).</item>
/// </list>
/// The typing is read exactly as the patient-history stage reads it, including the transfusion,
/// transplant and transfusion-history reliability check: serology after a recent transfusion is not
/// used, and a genotype after an allogeneic transplant may be the donor's. It also separates
/// high-incidence antibodies that otherwise tie (anti-k, -Kpb, -Lub, -Jsb): only the one whose
/// antigen the patient lacks gets the support.
/// </summary>
public static class PatientPhenotypeEvidence
{
    /// <summary>Added to a suspected antibody's score when the patient is antigen-negative.</summary>
    public const double NegativeSupport = 0.01;
    /// <summary>Taken off a suspected antibody's score when the patient is antigen-positive (no variant).</summary>
    public const double PositivePenalty = 0.25;
    /// <summary>A marked-down antibody stays this far above the suspicion threshold: it is ranked down, not removed.</summary>
    public const double FloorAboveThreshold = 0.01;

    /// <summary>The patient's typing for this specimen with the reliability check applied, or null without a database or specimen.</summary>
    public static PatientTyping? Typing(AnalysisContext context)
    {
        var db = context.Db;
        if (db?.GetSpecimen(context.SpecimenId) is not Specimen specimen) return null;
        var settings = context.Settings;
        var historyFinding = TransfusionHistoryCheck.Find(db, specimen, settings.RecentTransfusionWindowDays);
        var transfusion = TransfusionHistoryCheck.Apply(TransplantContext.Apply(TransfusionContext.Assess(
            specimen.TransfusionStatus, specimen.LastTransfusionDate, specimen.CreatedDate,
            settings.RecentTransfusionWindowDays, specimen.Phenotype, specimen.Notes, specimen.TransfusionProducts),
            db.GetPatient(specimen.Mrn), specimen.CollectedAt ?? specimen.CreatedDate), historyFinding);
        var genotype = GenotypeReportImport.CombinedGenotype(specimen.Genotype, db.GetPatientGenotype(specimen.Mrn));
        return PatientTypingParser.Parse(specimen.Phenotype, specimen.PreviousAntibodies, specimen.Notes, genotype, transfusion);
    }

    /// <summary>
    /// The usable patient value for one antigen ("+" or "-"), its source ("serology" or "genotype"),
    /// and whether the genotype names a variant for it; null when nothing usable is recorded.
    /// </summary>
    public static (string Value, string Source, bool Variant)? ValueFor(PatientTyping typing, string antigen)
    {
        var variant = typing.VariantNotes.Any(v => string.Equals(v.Antigen, antigen, StringComparison.Ordinal));
        if (!typing.PhenotypeUnreliable && typing.Antigens.TryGetValue(antigen, out var serology) && serology is "+" or "-")
            return (serology, "serology", variant);
        if (!typing.GenotypeMayBeDonor && typing.PredictedAntigens.TryGetValue(antigen, out var predicted) && predicted is "+" or "-")
            return (predicted, "genotype", variant);
        return null;
    }

    /// <summary>
    /// Applies the patient typing to a suspected antibody's combined score and returns the evidence
    /// (with the new score in <paramref name="score"/>), or null when the typing does not apply.
    /// </summary>
    public static PhenotypeScoreEvidence? Apply(PatientTyping? typing, string antibody, string antigen,
        ref double score, double threshold, bool reactiveAutocontrol)
    {
        if (typing == null || ValueFor(typing, antigen) is not { } v) return null;
        var source = v.Source == "serology" ? "patient typing" : "patient genotype";
        var evidence = new PhenotypeScoreEvidence
        {
            Antibody = antibody,
            Antigen = antigen,
            PatientValue = v.Value,
            Source = v.Source,
            Variant = v.Variant,
        };
        var before = score;
        if (v.Value == "-")
        {
            score = Math.Min(1.0, score + NegativeSupport);
            evidence.Explanation = $"Consistent with the patient phenotype: {source} is {antigen}-, as expected with allo{antibody}.";
        }
        else if (v.Variant)
        {
            evidence.Explanation =
                $"The {source} is {antigen}+, but the genotype names a variant {antigen} allele, so an allo{antibody} to the missing part of the antigen " +
                "is possible; the score is not marked down. Evidence for review, not a diagnosis.";
        }
        else
        {
            score = Math.Max(Math.Min(score, threshold + FloorAboveThreshold), score - PositivePenalty);
            evidence.Explanation =
                $"The {source} is {antigen}+, which argues strongly against allo{antibody}; score marked down by {before - score:0.00}. " +
                (reactiveAutocontrol
                    ? $"With a reactive autocontrol, consider an autoantibody with apparent {antibody} specificity; "
                    : $"Consider an autoantibody with apparent {antibody} specificity, ") +
                $"a variant {antigen} antigen (for example partial D, partial C, c or e, or Fy GATA), or a typing error. Not excluded.";
        }
        evidence.ScoreAdjustment = Math.Round(score - before, 3);
        return evidence;
    }
}
