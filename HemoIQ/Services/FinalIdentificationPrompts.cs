using System.Collections.Generic;
using System.Linq;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>The warnings Confirm ID shows before a final identification is recorded.</summary>
    public static class FinalIdentificationPrompts
    {
        /// <summary>The Confirm ID warning when the analysis behind it is missing or out of date, or null.</summary>
        public static string? ConfirmStalePrompt(string? staleReason, bool neverAnalyzed)
        {
            if (neverAnalyzed)
                return "This specimen has not been analyzed, so no rule-out or suspected-antibody evidence supports this identification.\n\n" +
                       "Confirm the identification anyway?";
            if (staleReason == null) return null;
            return $"The analysis is out of date: {staleReason}\n\nThe suspected antibodies, rule-outs and suggestions shown may not " +
                   "reflect the current grades or configuration. Run Analysis again before confirming, or confirm anyway?";
        }

        /// <summary>Confirmation text when a called antibody falls short of the separation criterion; null when all meet it.</summary>
        public static string? SeparationShortfallMessage(IEnumerable<SeparationEvaluation> evaluations)
        {
            var shortList = evaluations.Where(e => !e.MeetsCriterion).ToList();
            if (shortList.Count == 0) return null;
            return "Suggested multiple-antibody criterion not met:\n\n" +
                   string.Join("\n", shortList.Select(e => "• " + e.Explanation)) +
                   "\n\nPatient history or a rule on the Rules tab can exempt an antibody.";
        }

        /// <summary>The question asked after analysis when ACS is available with an exception.</summary>
        public static string AcsExceptionPrompt(AcsEvaluation acs)
        {
            var names = string.Join(", ", acs.Exceptions.Select(e => e.Antibody));
            var verb = acs.Exceptions.Count == 1 ? "has" : "have";
            return $"{names} {verb} ≥95% probability. Result ACS and {names} with a comment listing rule-out counts?";
        }
    }
}
