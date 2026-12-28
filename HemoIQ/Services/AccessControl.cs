using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    public enum Permission
    {
        SupervisorReview,
        ClearIdentification,
        ReinstateInvestigation,
        ConfigurePreferences,
        ConfigureRules,
        ManageUsers,
        PurgeData,
        /// <summary>Record or change laboratory data: specimens, patients, panels, reactions, identifications.</summary>
        RecordResults,
        /// <summary>Export confirmed investigations with patient and operator identifiers removed.</summary>
        ExportDeidentifiedCases,
    }

    /// <summary>
    /// Which role holds which permission. Stored in the database (<c>role_permissions</c>) and edited
    /// by Administrators in Roles and Permissions; <see cref="Defaults"/> is the matrix HemoIQ ships
    /// with. Immutable: an edit makes a new matrix.
    /// </summary>
    public sealed class RolePermissionMatrix
    {
        private readonly HashSet<(string Role, Permission Permission)> _grants;

        public RolePermissionMatrix(IEnumerable<(string Role, Permission Permission)> grants)
        {
            _grants = new HashSet<(string, Permission)>(grants.Where(g => UserRole.IsValid(g.Role)));
        }

        /// <summary>The grants HemoIQ ships with (the fixed matrix used before roles were configurable).</summary>
        public static RolePermissionMatrix Defaults { get; } = new(DefaultGrants());

        private static IEnumerable<(string, Permission)> DefaultGrants()
        {
            var supervisor = new[]
            {
                Permission.SupervisorReview, Permission.ClearIdentification, Permission.ReinstateInvestigation,
                Permission.ConfigureRules, Permission.RecordResults, Permission.ExportDeidentifiedCases,
            };
            yield return (UserRole.Technologist, Permission.RecordResults);
            foreach (var p in supervisor) yield return (UserRole.Supervisor, p);
            // Medical Director: the Supervisor's review, identification and rule permissions; not
            // user administration, Preferences (which also hold workstation and security settings)
            // or purging, which stay with the Administrator unless a lab grants them.
            foreach (var p in supervisor) yield return (UserRole.MedicalDirector, p);
            foreach (var p in Enum.GetValues<Permission>()) yield return (UserRole.Administrator, p);
        }

        public bool Grants(string? role, Permission permission) =>
            role != null && _grants.Contains((role, permission));

        /// <summary>Roles that hold <paramref name="permission"/>, in <see cref="UserRole.Options"/> order.</summary>
        public IReadOnlyList<string> RolesWith(Permission permission) =>
            UserRole.Options.Select(o => o.Code).Where(r => Grants(r, permission)).ToList();

        public IEnumerable<(string Role, Permission Permission)> AllGrants() =>
            UserRole.Options.SelectMany(o => Enum.GetValues<Permission>().Where(p => Grants(o.Code, p)).Select(p => (o.Code, p)));

        public RolePermissionMatrix With(string role, Permission permission, bool granted)
        {
            var set = AllGrants().ToHashSet();
            if (granted) set.Add((role, permission));
            else set.Remove((role, permission));
            return new RolePermissionMatrix(set);
        }

        public bool SameAs(RolePermissionMatrix other) => _grants.SetEquals(other._grants);

        /// <summary>{ role: [permission, ...] } in display order, for the audit log.</summary>
        public string ToJson() => JsonSerializer.Serialize(
            UserRole.Options.ToDictionary(o => o.Code,
                o => Enum.GetValues<Permission>().Where(p => Grants(o.Code, p)).Select(p => p.ToString()).ToArray()));
    }

    /// <summary>
    /// Role-based permissions over the local user registry. While no active user is
    /// registered, every action is allowed (the behavior before roles existed). Once
    /// users exist, the signed-in Windows login must be a registered, active user whose
    /// role grants the permission in the configured <see cref="RolePermissionMatrix"/>
    /// (<see cref="DatabaseService.GetRolePermissions"/>, cached by the database). Every data
    /// change needs at least <see cref="Permission.RecordResults"/>, so an unregistered login
    /// or a Read-only user can view but not change anything.
    /// The login comes from the database's <see cref="ISessionContext"/> (<see cref="DatabaseService.Session"/>);
    /// this class holds no state of its own.
    /// </summary>
    public static class AccessControl
    {
        /// <summary>Permissions that change data or configuration; the Read-only role may never hold one.</summary>
        public static readonly IReadOnlyList<Permission> WritePermissions =
            Enum.GetValues<Permission>().Where(p => p != Permission.ExportDeidentifiedCases).ToArray();

        public static string Describe(Permission p) => p switch
        {
            Permission.SupervisorReview => "record a supervisor review",
            Permission.ClearIdentification => "clear a confirmed identification",
            Permission.ReinstateInvestigation => "reinstate a cancelled investigation",
            Permission.ConfigurePreferences => "change Preferences",
            Permission.ConfigureRules => "add, edit, or delete analysis rules",
            Permission.ManageUsers => "manage users and roles",
            Permission.PurgeData => "purge specimens from the database",
            Permission.RecordResults => "record or change laboratory data",
            Permission.ExportDeidentifiedCases => "export de-identified cases",
            _ => p.ToString(),
        };

        /// <summary>Short column or row label for the Roles and Permissions grid.</summary>
        public static string Label(Permission p) => p switch
        {
            Permission.SupervisorReview => "Supervisor review",
            Permission.ClearIdentification => "Clear a confirmed ID",
            Permission.ReinstateInvestigation => "Reinstate an investigation",
            Permission.ConfigurePreferences => "Change Preferences",
            Permission.ConfigureRules => "Edit analysis rules",
            Permission.ManageUsers => "Manage users and roles",
            Permission.PurgeData => "Purge the database",
            Permission.RecordResults => "Record results",
            Permission.ExportDeidentifiedCases => "Export de-identified cases",
            _ => p.ToString(),
        };

        /// <summary>
        /// A grant that may not be changed: the Administrator always keeps user and role
        /// administration (so the lab can never lock itself out), and the Read-only role can never
        /// hold a write permission. Returns the fixed value, or null when the cell is editable.
        /// </summary>
        public static bool? FixedGrant(string role, Permission permission)
        {
            if (role == UserRole.Administrator && permission == Permission.ManageUsers) return true;
            if (role == UserRole.ReadOnly && WritePermissions.Contains(permission)) return false;
            return null;
        }

        /// <summary>Why <paramref name="matrix"/> may not be saved, or null when it may.</summary>
        public static string? Problem(RolePermissionMatrix matrix)
        {
            ArgumentNullException.ThrowIfNull(matrix);
            if (!matrix.Grants(UserRole.Administrator, Permission.ManageUsers))
                return "The Administrator role must keep Manage users and roles, so the laboratory cannot lock itself out.";
            var readOnlyWrites = WritePermissions.Where(p => matrix.Grants(UserRole.ReadOnly, p)).ToList();
            if (readOnlyWrites.Count > 0)
                return "The Read-only role cannot be given permissions that change data: " +
                       string.Join(", ", readOnlyWrites.Select(Label)) + ".";
            return null;
        }

        public static bool RegistryEnabled(DatabaseService db) => db.GetUsers().Any(u => u.Active);

        /// <summary>The Windows login the database's session acts as.</summary>
        public static string CurrentLogin(DatabaseService db) => db.Session.CurrentLogin;

        /// <summary>The active registered user for the session's login, or null.</summary>
        public static AppUser? CurrentUser(DatabaseService db) => UserFor(db, CurrentLogin(db));

        /// <summary>The active registered user for <paramref name="login"/>, or null.</summary>
        public static AppUser? UserFor(DatabaseService db, string login) =>
            db.GetUsers().FirstOrDefault(u => u.Active &&
                string.Equals(u.Login, login, StringComparison.OrdinalIgnoreCase));

        public static bool Can(DatabaseService db, Permission permission) =>
            Can(db, permission, CurrentLogin(db));

        public static bool Can(DatabaseService db, Permission permission, string login)
        {
            if (!RegistryEnabled(db)) return true;
            var user = UserFor(db, login);
            return user != null && db.GetRolePermissions().Grants(user.Role, permission);
        }

        /// <summary>Throws <see cref="UnauthorizedAccessException"/> when the current user lacks the permission.</summary>
        public static void Demand(DatabaseService db, Permission permission)
        {
            var login = CurrentLogin(db);
            if (Can(db, permission, login)) return;
            var user = UserFor(db, login);
            var who = user == null
                ? string.IsNullOrEmpty(login) ? "No one is signed in, so HemoIQ" : $"Windows login '{login}' is not an active HemoIQ user"
                : $"{user.DisplayName} ({UserRole.Label(user.Role)})";
            var roles = db.GetRolePermissions().RolesWith(permission);
            var allowed = roles.Count == 0
                ? "This is not granted to any role; an Administrator can grant it in Roles and Permissions."
                : $"This requires the {string.Join(" or ", roles.Select(UserRole.Label))} role.";
            throw new UnauthorizedAccessException($"{who} cannot {Describe(permission)}. {allowed}");
        }

        /// <summary>
        /// True when the session is an active Administrator, or no users are registered. Some
        /// security settings (re-authentication) may only be changed by an Administrator, whatever
        /// the role matrix says about Preferences.
        /// </summary>
        public static bool IsAdministrator(DatabaseService db) =>
            !RegistryEnabled(db) || CurrentUser(db)?.Role == UserRole.Administrator;

        /// <summary>Throws unless <see cref="IsAdministrator"/>.</summary>
        public static void DemandAdministrator(DatabaseService db, string what)
        {
            if (IsAdministrator(db)) return;
            var user = CurrentUser(db);
            var who = user == null
                ? $"Windows login '{CurrentLogin(db)}' is not an active HemoIQ user"
                : $"{user.DisplayName} ({UserRole.Label(user.Role)})";
            throw new UnauthorizedAccessException($"{who} cannot {what}. Only an Administrator can.");
        }
    }
}
