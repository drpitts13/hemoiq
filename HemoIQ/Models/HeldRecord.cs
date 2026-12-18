using System;

namespace HemoIQ.Models
{
    /// <summary>
    /// Shared records that one workstation at a time may edit. While one person has a panel, a
    /// patient or a rule open for editing, everyone else can only view it.
    /// </summary>
    public enum HeldRecord
    {
        Panel,
        Patient,
        Rule,
    }

    /// <summary>Who has a record open for editing, other than this workstation.</summary>
    public sealed record RecordHolder(string Login, string Workstation, DateTime SinceUtc)
    {
        /// <summary>For example "tech.a on BENCH-2 since 14:05".</summary>
        public string Display => $"{Login} on {Workstation} since {SinceUtc.ToLocalTime():HH:mm}";
    }
}
