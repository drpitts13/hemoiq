namespace HemoIQ.Models
{
    /// <summary>How the proficiency-testing provider graded the laboratory's answer.</summary>
    public static class ProficiencyGrade
    {
        public const string Acceptable = "acceptable";
        public const string Unacceptable = "unacceptable";
        public const string NotGraded = "not_graded";

        public static readonly string[] All = { Acceptable, Unacceptable, NotGraded };

        public static string Display(string? grade) => grade switch
        {
            Acceptable => "Acceptable",
            Unacceptable => "Unacceptable",
            NotGraded => "Not graded",
            _ => "",
        };
    }

    /// <summary>
    /// One proficiency-testing survey specimen (#50, e.g. a CAP J survey specimen): the panel the laboratory
    /// tested it with (a snapshot of the typings), the grades, the laboratory's answer as reported to the
    /// provider, and later the provider's intended (graded) answer and grade. Stored in its own table, apart
    /// from clinical specimens: never on the Worklist, in analytics, reports or the LIS.
    /// </summary>
    public sealed class ProficiencySurveyCase
    {
        public int Id { get; set; }
        /// <summary>The program, e.g. "CAP J" (antibody identification) or "CAP JAT".</summary>
        public string Program { get; set; } = "CAP";
        /// <summary>The survey (mailing), e.g. "2026-A".</summary>
        public string SurveyId { get; set; } = string.Empty;
        /// <summary>The survey specimen, e.g. "J-01".</summary>
        public string SpecimenId { get; set; } = string.Empty;
        public string? ReceivedDate { get; set; }
        /// <summary>The technologist who tested the survey specimen (login), for the per-technologist trend.</summary>
        public string Technologist { get; set; } = string.Empty;
        /// <summary>The tested panel as JSON (<see cref="Services.ProficiencyPanel"/>): a snapshot, so later lot edits do not change it.</summary>
        public string PanelJson { get; set; } = "{}";
        /// <summary>The grades as JSON (<see cref="Services.ProficiencyGradeRow"/> list).</summary>
        public string GradesJson { get; set; } = "[]";

        /// <summary>The laboratory's answer as reported to the provider ("anti-E; anti-K", or "none" for no antibody).</summary>
        public string? LabAnswer { get; set; }
        public string? LabComment { get; set; }
        public string? AnsweredBy { get; set; }
        public string? AnsweredAt { get; set; }

        /// <summary>The provider's intended response, entered from the evaluation.</summary>
        public string? GradedAnswer { get; set; }
        /// <summary><see cref="ProficiencyGrade"/>.</summary>
        public string? ProviderGrade { get; set; }
        public string? GradedBy { get; set; }
        public string? GradedAt { get; set; }

        public string CreatedBy { get; set; } = string.Empty;
        public string CreatedAt { get; set; } = string.Empty;

        public bool IsAnswered => !string.IsNullOrWhiteSpace(AnsweredAt);
        public bool IsGraded => !string.IsNullOrWhiteSpace(GradedAt);

        public string Status => IsGraded ? "Graded" : IsAnswered ? "Answer recorded" : "Testing";
        public string ProviderGradeDisplay => ProficiencyGrade.Display(ProviderGrade);

        /// <summary>The laboratory's answer against the graded answer: Agrees, Differs, or blank until graded.</summary>
        public string Agreement => !IsGraded ? "" : Services.ProficiencyTesting.Compare(LabAnswer, GradedAnswer).Agrees ? "Agrees" : "Differs";
    }
}
