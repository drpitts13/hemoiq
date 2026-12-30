namespace HemoIQ.Models
{
    /// <summary>
    /// A different identification rule for one specimen's analysis (round 3 #31), set on the Analysis
    /// screen by staff who may record results. The lab-wide rule in Preferences
    /// (<see cref="LabSettings.IdentificationCellCount"/> and <see cref="LabSettings.IdentificationRuleMode"/>)
    /// stays the default and is never changed by an override. A null value keeps the lab's value for
    /// that part of the rule. Stored in <c>identification_rule_overrides</c> (one row per specimen) and audited.
    /// </summary>
    public sealed class IdentificationRuleOverride
    {
        public string SpecimenId { get; set; } = string.Empty;

        /// <summary>N for this analysis (1 to 3, so 1+1, 2+2 or 3+3); null keeps the lab's N.</summary>
        public int? CellCount { get; set; }

        /// <summary>The method for this analysis ("3+3", "Fisher" or "Either"); null keeps the lab's method.</summary>
        public string? RuleMode { get; set; }

        /// <summary>Why the rule differs for this analysis. Always recorded.</summary>
        public string Reason { get; set; } = string.Empty;

        /// <summary>The login that set the override.</summary>
        public string SetBy { get; set; } = string.Empty;

        /// <summary>When the override was set, local time "yyyy-MM-dd HH:mm".</summary>
        public string SetAt { get; set; } = string.Empty;
    }
}
