namespace HemoIQ.Models
{
    /// <summary>
    /// One antibody titration recorded on a specimen: the antibody titrated, the method, the
    /// endpoint as the reciprocal of the last reactive dilution (16 for 1:16), and the titration
    /// score when one was calculated. Stored in <c>specimen_titers</c>.
    /// </summary>
    public class TiterResult
    {
        public int Id { get; set; }
        public string SpecimenId { get; set; } = string.Empty;
        /// <summary>"anti-" plus the antigen, case kept (anti-K and anti-k differ).</summary>
        public string Antibody { get; set; } = string.Empty;
        /// <summary>How the titration was done, e.g. "Tube IAT (saline)" or "Gel". Titers are compared only within one method.</summary>
        public string Method { get; set; } = string.Empty;
        /// <summary>Reciprocal of the last dilution giving a 1+ (or the lab's endpoint) reaction.</summary>
        public int Titer { get; set; }
        /// <summary>Titration score (sum of the dilution scores), when calculated.</summary>
        public int? Score { get; set; }
        /// <summary>Date the titration was performed, yyyy-MM-dd.</summary>
        public string TestedOn { get; set; } = string.Empty;
        public string? Notes { get; set; }
        public string RecordedBy { get; set; } = string.Empty;
        public string RecordedAt { get; set; } = string.Empty;

        public string TiterDisplay => $"1:{Titer}";
    }

    /// <summary>A father-of-baby antigen typing entry used by the prenatal assessment.</summary>
    public sealed class PartnerAntigen
    {
        public string Antigen { get; set; } = string.Empty;
        /// <summary>"pos" or "neg".</summary>
        public string Status { get; set; } = PartnerAntigenStatus.Positive;
        /// <summary>"homozygous", "heterozygous" or "unknown" (only meaningful for a positive antigen).</summary>
        public string Zygosity { get; set; } = PartnerZygosity.Unknown;

        public string Display => Status == PartnerAntigenStatus.Negative
            ? $"{Antigen}−"
            : Zygosity == PartnerZygosity.Unknown ? $"{Antigen}+ (zygosity unknown)" : $"{Antigen}+ ({Zygosity})";
    }

    public static class PartnerAntigenStatus
    {
        public const string Positive = "pos";
        public const string Negative = "neg";
    }

    public static class PartnerZygosity
    {
        public const string Homozygous = "homozygous";
        public const string Heterozygous = "heterozygous";
        public const string Unknown = "unknown";

        public static string Normalize(string? z)
        {
            var t = (z ?? string.Empty).Trim().ToLowerInvariant();
            return t is Homozygous or Heterozygous ? t : Unknown;
        }
    }

    /// <summary>Whether Rh immune globulin was given in this pregnancy.</summary>
    public static class RhigGiven
    {
        public const string Unknown = "unknown";
        public const string No = "no";
        public const string Yes = "yes";

        public static string Normalize(string? v)
        {
            var t = (v ?? string.Empty).Trim().ToLowerInvariant();
            return t is No or Yes ? t : Unknown;
        }
    }

    /// <summary>
    /// Prenatal details recorded on a specimen from a pregnant patient, for the HDFN assessment.
    /// Stored in <c>prenatal_records</c>, one row per specimen. Every field is optional.
    /// </summary>
    public class PrenatalRecord
    {
        public string SpecimenId { get; set; } = string.Empty;
        /// <summary>Gestational age at collection: completed weeks.</summary>
        public int? GestationalWeeks { get; set; }
        /// <summary>Gestational age at collection: days beyond the completed weeks (0–6).</summary>
        public int? GestationalDays { get; set; }
        /// <summary>Estimated date of delivery, yyyy-MM-dd; gestational age is computed from it when weeks are blank.</summary>
        public string? EstimatedDeliveryDate { get; set; }
        /// <summary><see cref="Models.RhigGiven"/> code.</summary>
        public string RhigGiven { get; set; } = Models.RhigGiven.Unknown;
        /// <summary>Date RhIG was last given, yyyy-MM-dd.</summary>
        public string? RhigDate { get; set; }
        /// <summary>Father-of-baby antigen typing, when known.</summary>
        public List<PartnerAntigen> PartnerAntigens { get; set; } = new();
        public string? Notes { get; set; }
        public string? UpdatedBy { get; set; }
        public string? UpdatedAt { get; set; }
    }

    /// <summary>
    /// The result of one training (competency) session, recorded in the real database. It holds
    /// only who was assessed, when, which known-answer cases, and the scores: no case data.
    /// </summary>
    public class CompetencyRecord
    {
        public int Id { get; set; }
        public string TraineeLogin { get; set; } = string.Empty;
        public string CompletedAt { get; set; } = string.Empty;
        /// <summary>Case ids, separated by "; ".</summary>
        public string Cases { get; set; } = string.Empty;
        public int CaseCount { get; set; }
        public int CorrectCount { get; set; }
        public int PartialCount { get; set; }
        public int MissedCount { get; set; }
        /// <summary>Percentage score, 0–100.</summary>
        public int ScorePercent { get; set; }
        /// <summary>One line per case: id, verdict, missed and wrongly ruled-out antibodies.</summary>
        public string Detail { get; set; } = string.Empty;
        public string RecordedBy { get; set; } = string.Empty;

        public string Summary => $"{CorrectCount} correct, {PartialCount} partial, {MissedCount} missed of {CaseCount}";
    }
}
