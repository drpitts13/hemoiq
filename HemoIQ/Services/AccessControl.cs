using System;
using System.Collections.Generic;
using System.Linq;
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
    }

    /// <summary>
    /// Role-based permissions over the local user registry. While no active user is
    /// registered, every action is allowed (the behavior before roles existed). Once
    /// users exist, the signed-in Windows login must be a registered, active user whose
    /// role grants the permission. Every data change needs at least
    /// <see cref="Permission.RecordResults"/>, so an unregistered login or a Read-only
    /// user can view but not change anything.
    /// The login comes from the database's <see cref="ISessionContext"/> (<see cref="DatabaseService.Session"/>);
    /// this class holds no state of its own.
    /// </summary>
    public static class AccessControl
    {

        private static readonly Dictionary<Permission, string[]> Grants = new()
        {
            [Permission.SupervisorReview] = new[] { UserRole.Supervisor, UserRole.Administrator },
            [Permission.ClearIdentification] = new[] { UserRole.Supervisor, UserRole.Administrator },
            [Permission.ReinstateInvestigation] = new[] { UserRole.Supervisor, UserRole.Administrator },
            [Permission.ConfigurePreferences] = new[] { UserRole.Administrator },
            [Permission.ConfigureRules] = new[] { UserRole.Supervisor, UserRole.Administrator },
            [Permission.ManageUsers] = new[] { UserRole.Administrator },
            [Permission.PurgeData] = new[] { UserRole.Administrator },
            [Permission.RecordResults] = new[] { UserRole.Technologist, UserRole.Supervisor, UserRole.Administrator },
        };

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
            _ => p.ToString(),
        };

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
            return user != null && Grants[permission].Contains(user.Role);
        }

        /// <summary>Throws <see cref="UnauthorizedAccessException"/> when the current user lacks the permission.</summary>
        public static void Demand(DatabaseService db, Permission permission)
        {
            var login = CurrentLogin(db);
            if (Can(db, permission, login)) return;
            var user = UserFor(db, login);
            var who = user == null
                ? $"Windows login '{login}' is not an active HemoIQ user"
                : $"{user.DisplayName} ({UserRole.Label(user.Role)})";
            var allowed = string.Join(" or ", Grants[permission].Select(UserRole.Label));
            throw new UnauthorizedAccessException(
                $"{who} cannot {Describe(permission)}. This requires the {allowed} role.");
        }
    }
}
