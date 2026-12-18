using System;

namespace HemoIQ.Models
{
    /// <summary>
    /// Another workstation is working on this investigation. Its changes are kept until that person
    /// moves to another investigation, closes HemoIQ, or leaves it idle for
    /// <see cref="Data.DatabaseService.SpecimenLeaseIdleTimeout"/>.
    /// </summary>
    public class RecordInUseException : InvalidOperationException
    {
        public string AccessionNumber { get; }
        public string HeldBy { get; }
        public string Workstation { get; }
        public DateTime SinceUtc { get; }

        public RecordInUseException(string accessionNumber, string heldBy, string workstation, DateTime sinceUtc)
            : base($"{accessionNumber} is in use by {heldBy} on {workstation} since {sinceUtc.ToLocalTime():HH:mm}. " +
                   "Your change was not saved. Try again when they have moved to another investigation or closed HemoIQ.")
        {
            AccessionNumber = accessionNumber;
            HeldBy = heldBy;
            Workstation = workstation;
            SinceUtc = sinceUtc;
        }

        /// <summary>
        /// Another workstation has a panel, patient or rule open for editing. <paramref name="record"/>
        /// names it for the user, for example "Panel #12 (Resolve A lot 1234)".
        /// </summary>
        public RecordInUseException(HeldRecord kind, string record, string heldBy, string workstation, DateTime sinceUtc)
            : base($"{record} is open for editing by {heldBy} on {workstation} since {sinceUtc.ToLocalTime():HH:mm}. " +
                   "You can view it, but your change was not saved. Try again when they have finished editing it.")
        {
            Kind = kind;
            AccessionNumber = record;
            HeldBy = heldBy;
            Workstation = workstation;
            SinceUtc = sinceUtc;
        }

        /// <summary>The kind of record, or null for an investigation (specimen).</summary>
        public HeldRecord? Kind { get; }
    }

    /// <summary>
    /// Someone else saved a change to this investigation after this workstation opened it, so what is
    /// on screen may be out of date. The save is refused until the investigation is opened again.
    /// </summary>
    public class RecordChangedException : InvalidOperationException
    {
        public string AccessionNumber { get; }
        public string ChangedBy { get; }
        public string Workstation { get; }
        public DateTime ChangedAtUtc { get; }

        public RecordChangedException(string accessionNumber, string changedBy, string workstation, DateTime changedAtUtc,
            string? reopen = null)
            : base($"{changedBy} on {workstation} changed {accessionNumber} at {changedAtUtc.ToLocalTime():HH:mm}, after you opened it. " +
                   "Your change was not saved. " +
                   (reopen ?? "Open the investigation again to see the current results, then repeat your change."))
        {
            AccessionNumber = accessionNumber;
            ChangedBy = changedBy;
            Workstation = workstation;
            ChangedAtUtc = changedAtUtc;
        }
    }
}
