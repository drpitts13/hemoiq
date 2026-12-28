using System;
using System.Globalization;

namespace HemoIQ.Models
{
    /// <summary>
    /// An electronic signature's manifestation (21 CFR 11.50, #25): who signed (full name and login),
    /// when (UTC and the workstation's local time with its offset) and what the signature means
    /// ("Identified by", "Reviewed by"), linked to the record it signs (11.70). Written in the same
    /// transaction as the identification or review it signs, and with an <c>electronic_signature</c>
    /// audit entry. A cleared identification withdraws its signatures; they are never deleted.
    /// </summary>
    public sealed class ElectronicSignature
    {
        public const string IdentifiedBy = "Identified by";
        public const string ReviewedBy = "Reviewed by";
        public const string Valid = "valid";
        public const string Withdrawn = "withdrawn";

        public long Id { get; set; }
        public string EntityType { get; set; } = "specimen";
        public string EntityId { get; set; } = "";
        public string Meaning { get; set; } = "";
        public string SignerLogin { get; set; } = "";
        public string SignerName { get; set; } = "";
        public string? SignerInitials { get; set; }
        /// <summary>ISO 8601 UTC.</summary>
        public string SignedAtUtc { get; set; } = "";
        /// <summary>The workstation's local time with its UTC offset, ISO 8601.</summary>
        public string SignedAtLocal { get; set; } = "";
        /// <summary>The signer re-entered their password for this signature (re-authentication was on).</summary>
        public bool Reauthenticated { get; set; }
        /// <summary>What was signed (the antibodies identified), as it stood when signed.</summary>
        public string? Signed { get; set; }
        public string Status { get; set; } = Valid;
        public string? WithdrawnAtUtc { get; set; }
        public string? WithdrawnReason { get; set; }

        public bool IsValid => Status == Valid;

        /// <summary>"Reviewed by Jane Smith (jsmith) on 2026-12-28 14:05 local (19:05 UTC)".</summary>
        public string Manifestation
        {
            get
            {
                var local = DateTimeOffset.TryParse(SignedAtLocal, CultureInfo.InvariantCulture, DateTimeStyles.None, out var l)
                    ? l.ToString("yyyy-MM-dd HH:mm 'local (UTC'zzz')'", CultureInfo.InvariantCulture) : SignedAtLocal;
                var utc = DateTime.TryParse(SignedAtUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var u)
                    ? u.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture) : SignedAtUtc;
                return $"{Meaning} {SignerName} ({SignerLogin}) on {local}, {utc}" +
                       (Reauthenticated ? "; password re-entered" : "") +
                       (IsValid ? "" : $" — WITHDRAWN {WithdrawnAtUtc}: {WithdrawnReason}");
            }
        }
    }
}
