using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    public sealed record SessionInfo(string Text, string Detail, bool CanRecord, bool ViewOnly);

    /// <summary>
    /// Describes who is using the application and whether they may change laboratory data, for the
    /// status bar and for disabling change commands. Stateless: the cached state screens use is
    /// <see cref="ISessionContext.Info"/> / <see cref="ISessionContext.CanRecord"/>. The database still
    /// checks every write (<see cref="Permission.RecordResults"/>), so a stale cache can only hide a
    /// button, never allow a change.
    /// </summary>
    public static class SessionAccess
    {
        /// <summary>The state for the database's own session login.</summary>
        public static SessionInfo Describe(DatabaseService db) => Describe(db, db.Session.CurrentLogin);

        public static SessionInfo Describe(DatabaseService db, string login)
        {
            if (!AccessControl.RegistryEnabled(db))
                return new SessionInfo("Users not registered — all actions allowed",
                    "No HemoIQ users are registered, so every Windows login may do everything. Register users in Preferences > Users & roles.",
                    CanRecord: true, ViewOnly: false);
            var canRecord = AccessControl.Can(db, Permission.RecordResults, login);
            var user = AccessControl.UserFor(db, login);
            var inApp = db.InAppAccountsEnabled;
            if (user == null && inApp)
                return new SessionInfo("Not signed in — view only",
                    "HemoIQ accounts are in use: sign in with your HemoIQ login and password (File > Switch User).",
                    canRecord, ViewOnly: !canRecord);
            if (user == null)
                return new SessionInfo($"Login '{login}' not registered — view only",
                    "This Windows login is not an active HemoIQ user, so it can view but not change laboratory data. " +
                    "Ask an Administrator to register it in Preferences > Users & roles.",
                    canRecord, ViewOnly: !canRecord);
            var role = UserRole.Label(user.Role);
            return new SessionInfo(
                $"Signed in: {user.DisplayName} ({role}){(canRecord ? "" : " — view only")}",
                canRecord
                    ? (inApp ? $"HemoIQ account '{user.Login}'" : $"Windows login '{user.Login}'") +
                      $", initials {user.Initials}. Changes are recorded under this login."
                    : $"The {role} role can view investigations, reports and analytics but not change laboratory data.",
                canRecord, ViewOnly: !canRecord);
        }
    }
}
