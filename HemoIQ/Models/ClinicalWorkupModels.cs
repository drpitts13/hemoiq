using System;
using System.Collections.Generic;
using System.Linq;

namespace HemoIQ.Models
{
    /// <summary>
    /// One Rh immune globulin dose given to the patient (round 2 #12), keyed by MRN and optionally
    /// tied to the specimen it was recorded on. Stored in <c>rhig_doses</c>.
    /// </summary>
    public sealed class RhigDose
    {
        public int Id { get; set; }
        public string Mrn { get; set; } = string.Empty;
        /// <summary>The specimen the dose was recorded on, or null for a patient-level entry.</summary>
        public string? SpecimenId { get; set; }
        /// <summary>yyyy-MM-dd.</summary>
        public string DoseDate { get; set; } = string.Empty;
        /// <summary>Dose in micrograms (e.g. 300), or null when not recorded.</summary>
        public int? DoseMicrograms { get; set; }
        public string? Notes { get; set; }
        public string RecordedBy { get; set; } = string.Empty;
        public string RecordedAt { get; set; } = string.Empty;

        public string DoseDisplay => DoseMicrograms is int ug ? $"{ug} µg" : "dose not recorded";
    }

    /// <summary>
    /// Medication flags that change serologic testing, per patient (round 2 #13): anti-CD38 therapy
    /// (daratumumab, isatuximab) makes untreated panel cells react. Stored in <c>patient_medications</c>.
    /// </summary>
    public sealed class PatientMedication
    {
        public string Mrn { get; set; } = string.Empty;
        public bool AntiCd38 { get; set; }
        /// <summary>Drug name, e.g. daratumumab.</summary>
        public string? Drug { get; set; }
        /// <summary>Last dose, yyyy-MM-dd; optional.</summary>
        public string? LastDoseDate { get; set; }
        public string? Notes { get; set; }
        public string UpdatedBy { get; set; } = string.Empty;
        public string UpdatedAt { get; set; } = string.Empty;

        public string Display => !AntiCd38
            ? "No anti-CD38 therapy recorded"
            : $"Anti-CD38 therapy ({(string.IsNullOrWhiteSpace(Drug) ? "drug not named" : Drug)}" +
              (string.IsNullOrWhiteSpace(LastDoseDate) ? "" : $", last dose {LastDoseDate}") + ")";
    }

    /// <summary>Kind of adsorption that prepared an aliquot.</summary>
    public static class AdsorptionMethod
    {
        public const string Auto = "auto";
        public const string Allo = "allo";
        public static readonly IReadOnlyList<string> All = new[] { Auto, Allo };

        public static string Label(string? code) => code == Auto ? "Autoadsorption" : code == Allo ? "Alloadsorption" : "Unknown";
    }

    /// <summary>
    /// An adsorbed serum or plasma aliquot of a warm-autoantibody workup (round 2 #11). The
    /// adsorbing cells' antigens decide which alloantibodies can still be detected, and therefore
    /// ruled out, on the panel tested with the aliquot. Stored in <c>adsorption_aliquots</c>.
    /// </summary>
    public sealed class AdsorptionAliquot
    {
        public int Id { get; set; }
        public string SpecimenId { get; set; } = string.Empty;
        /// <summary><see cref="AdsorptionMethod"/> code.</summary>
        public string Method { get; set; } = AdsorptionMethod.Allo;
        /// <summary>Label of the adsorbing cells, e.g. "R1R1 lot 4411" or "patient's own cells".</summary>
        public string AdsorbingCells { get; set; } = string.Empty;
        /// <summary>Canonical antigens present on the adsorbing cells ("C, e, K"); empty when not typed.</summary>
        public string AdsorbingAntigens { get; set; } = string.Empty;
        /// <summary>Number of sequential adsorptions (1–6).</summary>
        public int Adsorptions { get; set; } = 1;
        /// <summary>The panel run tested with this aliquot, when linked.</summary>
        public int? RunId { get; set; }
        /// <summary>yyyy-MM-dd.</summary>
        public string PreparedOn { get; set; } = string.Empty;
        public string? Notes { get; set; }
        public string RecordedBy { get; set; } = string.Empty;
        public string RecordedAt { get; set; } = string.Empty;

        public string MethodDisplay => AdsorptionMethod.Label(Method);
    }

    /// <summary>Special (non-antigen) product attributes a patient may require (round 2 #14).</summary>
    public static class SpecialProduct
    {
        public const string Irradiated = "irradiated";
        public const string CmvSafe = "cmv_safe";
        public const string Washed = "washed";
        public const string HbsNegative = "hbs_negative";
        public const string IgaDeficient = "iga_deficient";
        public const string VolumeReduced = "volume_reduced";
        public const string Other = "other";

        public static readonly IReadOnlyList<string> All = new[] { Irradiated, CmvSafe, Washed, HbsNegative, IgaDeficient, VolumeReduced, Other };

        public static string Label(string? code) => code switch
        {
            Irradiated => "Irradiated",
            CmvSafe => "CMV-safe (seronegative or leukoreduced)",
            Washed => "Washed",
            HbsNegative => "HbS-negative",
            IgaDeficient => "IgA-deficient donor plasma products",
            VolumeReduced => "Volume-reduced",
            Other => "Other",
            _ => code ?? string.Empty,
        };

        public static bool IsValid(string? code) => code != null && All.Contains(code, StringComparer.Ordinal);
    }

    /// <summary>A manually entered special product requirement for a patient. Stored in <c>special_product_requirements</c>.</summary>
    public sealed class SpecialProductRequirement
    {
        public int Id { get; set; }
        public string Mrn { get; set; } = string.Empty;
        /// <summary><see cref="SpecialProduct"/> code.</summary>
        public string Product { get; set; } = SpecialProduct.Irradiated;
        /// <summary>Free text (required for "other"), e.g. "until 2027-06 after HPC transplant".</summary>
        public string? Detail { get; set; }
        public string AddedBy { get; set; } = string.Empty;
        public string AddedAt { get; set; } = string.Empty;

        public string Display => SpecialProduct.Label(Product) + (string.IsNullOrWhiteSpace(Detail) ? "" : $" ({Detail})");
    }

    /// <summary>
    /// A critical-result notification (round 2 #19): who was told about a new clinically significant
    /// antibody, when, by whom, and whether the result was read back. Stored in <c>critical_result_calls</c>.
    /// </summary>
    public sealed class CriticalResultCall
    {
        public int Id { get; set; }
        public string SpecimenId { get; set; } = string.Empty;
        /// <summary>The antibodies reported in the call, e.g. "anti-K, anti-Jka".</summary>
        public string Antibodies { get; set; } = string.Empty;
        /// <summary>Who was notified (name and role, e.g. "Dr. Smith, attending").</summary>
        public string NotifiedPerson { get; set; } = string.Empty;
        /// <summary>yyyy-MM-dd HH:mm.</summary>
        public string CalledAt { get; set; } = string.Empty;
        /// <summary>The login of the person who made the call.</summary>
        public string CalledBy { get; set; } = string.Empty;
        public bool ReadBack { get; set; }
        public string? Notes { get; set; }
        public string RecordedAt { get; set; } = string.Empty;

        public string Display =>
            $"{CalledAt}: {Antibodies} reported to {NotifiedPerson} by {CalledBy}; read-back {(ReadBack ? "yes" : "NO")}" +
            (string.IsNullOrWhiteSpace(Notes) ? "" : $" ({Notes})");
    }

    /// <summary>Outcome of a second-technologist review of the reaction grid.</summary>
    public static class GridReviewOutcome
    {
        public const string Verified = "verified";
        public const string Discrepant = "discrepant";
    }

    /// <summary>
    /// A second-technologist review of a specimen's reaction grid (round 2 #16). The grid hash
    /// records exactly which grades were verified; any later change to the grid invalidates the
    /// review. Stored in <c>grid_reviews</c>.
    /// </summary>
    public sealed class GridReview
    {
        public int Id { get; set; }
        public string SpecimenId { get; set; } = string.Empty;
        public string ReviewedBy { get; set; } = string.Empty;
        public string ReviewedAt { get; set; } = string.Empty;
        /// <summary>SHA-256 of the reviewed grid (<see cref="Services.GridReviewService.Hash"/>).</summary>
        public string GridHash { get; set; } = string.Empty;
        /// <summary>The reviewed grades, one "run|cell|phase=grade" line each.</summary>
        public string GridSnapshot { get; set; } = string.Empty;
        /// <summary><see cref="GridReviewOutcome"/> code.</summary>
        public string Outcome { get; set; } = GridReviewOutcome.Verified;
        /// <summary>Discrepancies the reviewer recorded, one per line; empty when verified.</summary>
        public string Discrepancies { get; set; } = string.Empty;
        public string? Notes { get; set; }

        public bool IsVerified => Outcome == GridReviewOutcome.Verified;
    }
}
