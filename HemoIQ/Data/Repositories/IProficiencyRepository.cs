using System.Collections.Generic;
using HemoIQ.Models;

namespace HemoIQ.Data.Repositories
{
    /// <summary>
    /// Proficiency-testing survey cases (#50), apart from clinical specimens.
    /// Implemented by <see cref="DatabaseService"/>; depend on this narrower interface when a class
    /// needs only this area.
    /// </summary>
    public interface IProficiencyRepository
    {
        /// <summary>Adds a survey case (testing). Audited.</summary>
        int AddProficiencyCase(ProficiencySurveyCase survey);

        /// <summary>Changes the technologist, received date, panel or grades before the answer is recorded. Audited.</summary>
        void UpdateProficiencyCase(ProficiencySurveyCase survey);

        /// <summary>Records the laboratory's answer as reported to the provider (once). Audited.</summary>
        void RecordProficiencyAnswer(int id, string answer, string? comment);

        /// <summary>Enters the provider's graded answer and grade (once, after the answer). Audited.</summary>
        void RecordProficiencyGrade(int id, string gradedAnswer, string providerGrade);

        /// <summary>One survey case, or null.</summary>
        ProficiencySurveyCase? GetProficiencyCase(int id);

        /// <summary>Every survey case, newest first.</summary>
        List<ProficiencySurveyCase> GetProficiencyCases();
    }
}
