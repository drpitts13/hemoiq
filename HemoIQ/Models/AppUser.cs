using System.Collections.Generic;

namespace HemoIQ.Models
{
    public static class UserRole
    {
        public const string Technologist = "technologist";
        public const string Supervisor = "supervisor";
        public const string Administrator = "administrator";
        /// <summary>Views investigations, reports and analytics; cannot change laboratory data.</summary>
        public const string ReadOnly = "readonly";
        /// <summary>
        /// Laboratory medical director: by default everything a Supervisor may do (review, clear and
        /// reinstate identifications, rules). User administration stays with Administrators.
        /// </summary>
        public const string MedicalDirector = "medical_director";

        public static readonly IReadOnlyList<(string Code, string Label)> Options = new[]
        {
            (Technologist, "Technologist"),
            (Supervisor, "Supervisor"),
            (MedicalDirector, "Medical Director"),
            (Administrator, "Administrator"),
            (ReadOnly, "Read-only"),
        };

        public static bool IsValid(string? code) =>
            code is Technologist or Supervisor or MedicalDirector or Administrator or ReadOnly;

        public static string Label(string? code)
        {
            foreach (var (k, label) in Options)
                if (k == code) return label;
            return code ?? "";
        }
    }

    /// <summary>A registered HemoIQ user, keyed by Windows login.</summary>
    public class AppUser
    {
        public string Login { get; set; } = string.Empty;
        /// <summary>Incremented on every change (row versions migration); passed back on save so a change made meanwhile at another workstation is detected. Null when not read from the database.</summary>
        public long? RowVersion { get; set; }
        public string Initials { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Role { get; set; } = UserRole.Technologist;
        public bool Active { get; set; } = true;

        // In-app accounts (#24): read from the database; never set by an edit screen. The password
        // hash and salt are never loaded into this object.
        /// <summary>An in-app password has been set for this user.</summary>
        public bool HasPassword { get; set; }
        /// <summary>The user must choose a new password at the next sign-in (a password set by an Administrator).</summary>
        public bool MustChangePassword { get; set; }
        /// <summary>Failed in-app sign-ins in a row.</summary>
        public int FailedSignIns { get; set; }
        /// <summary>UTC time (ISO 8601) until which sign-in is locked after too many failures, or null.</summary>
        public string? LockedUntilUtc { get; set; }

        public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Login : $"{Name} ({Initials})";
        public string RoleLabel => UserRole.Label(Role);
        public string ActiveLabel => Active ? "Active" : "Inactive";

        /// <summary>The HemoIQ-account state for Manage users (#24); never the password.</summary>
        public string PasswordLabel =>
            System.DateTime.TryParse(LockedUntilUtc, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind, out var until) && until > System.DateTime.UtcNow
                ? "Locked"
                : !HasPassword ? "Not set" : MustChangePassword ? "Must change" : "Set";
    }
}
