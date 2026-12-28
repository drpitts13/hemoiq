using System;
using System.Collections.Generic;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data.Repositories
{
    /// <summary>
    /// Lab rule-out rules.
    /// Implemented by <see cref="DatabaseService"/>; depend on this narrower interface when a class
    /// needs only this area.
    /// </summary>
    public interface IRuleRepository
    {
        /// <summary>Standard and warehouse antigens plus every extra antigen added to a panel.</summary>
        List<string> GetKnownAntigens();

        int AddRule(string name, string? description, string antibody,
            string? exceptionAntigen, bool heterozygousOk, int minRuleoutCount,
            bool separationExempt = false, string? separationExemptFrom = null);

        List<Rule> GetAllRules();

        void UpdateRule(int ruleId, string name, string? description, string antibody,
            string? exceptionAntigen, bool heterozygousOk, int minRuleoutCount,
            bool separationExempt = false, string? separationExemptFrom = null, long? expectedRowVersion = null);

        Rule? GetRule(int ruleId);

        /// <summary>
        /// Local time ("yyyy-MM-ddTHH:mm:ss", like last_analyzed_at) of the latest audited change
        /// to analysis rules or clinical Preferences, or null when there has been none.
        /// </summary>
        string? LastAnalysisConfigurationChange();

        void DeleteRule(int ruleId, long? expectedRowVersion = null);
    }
}
