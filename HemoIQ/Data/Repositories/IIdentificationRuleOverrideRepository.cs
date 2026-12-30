using System.Collections.Generic;
using HemoIQ.Models;

namespace HemoIQ.Data.Repositories
{
    /// <summary>
    /// The per-analysis identification rule override of a specimen (round 3 #31). Implemented by
    /// <see cref="DatabaseService"/> (DatabaseService.RuleOverrides.cs); depend on this narrower interface
    /// when a class needs only this area.
    /// </summary>
    public interface IIdentificationRuleOverrideRepository
    {
        /// <summary>The specimen's override, or null when its analysis uses the lab-wide rule.</summary>
        IdentificationRuleOverride? GetIdentificationRuleOverride(string specimenId);

        /// <summary>Every specimen's override, keyed by accession number.</summary>
        Dictionary<string, IdentificationRuleOverride> GetAllIdentificationRuleOverrides();

        /// <summary>Sets or changes the override (N, method or both) with a required reason. Audited; refused when locked.</summary>
        void SetIdentificationRuleOverride(string specimenId, int? cellCount, string? ruleMode, string reason);

        /// <summary>Returns the analysis to the lab-wide rule, with a required reason. Audited; refused when locked.</summary>
        void ClearIdentificationRuleOverride(string specimenId, string reason);

        /// <summary>When the override was last set or cleared (local time), or null.</summary>
        string? IdentificationRuleOverrideChangedAt(string specimenId);

        /// <summary>The last override change of every specimen that has one, keyed by accession number.</summary>
        Dictionary<string, string> GetIdentificationRuleOverrideChangeTimes();

        /// <summary>A copy of <paramref name="settings"/> with the specimen's override applied.</summary>
        LabSettings EffectiveAnalysisSettings(string specimenId, LabSettings settings);
    }
}
