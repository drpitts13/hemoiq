using System;
using HemoIQ.Data;

namespace HemoIQ.Services
{
    /// <summary>
    /// Who is using the application: the Windows login that permission checks and audit entries
    /// use, and the cached <see cref="SessionInfo"/> that screens use to disable change commands.
    /// One instance per <see cref="DatabaseService"/> (the app registers a single one in
    /// <see cref="AppServices"/>; each test database carries its own), so tests running in
    /// parallel never see each other's login.
    /// </summary>
    public interface ISessionContext
    {
        /// <summary>Windows login of the person using the application. Tests may replace it.</summary>
        string CurrentLogin { get; set; }

        /// <summary>The state last computed by <see cref="Refresh"/>.</summary>
        SessionInfo Info { get; }

        /// <summary>
        /// Cached: whether the session may change laboratory data. Screens use it to disable
        /// commands; the database still checks every write, so a stale value can only hide a
        /// button, never allow a change.
        /// </summary>
        bool CanRecord { get; }

        /// <summary>Re-reads the user registry for <see cref="CurrentLogin"/> and updates <see cref="Info"/>.</summary>
        SessionInfo Refresh(DatabaseService db);

        /// <summary>
        /// When the person last re-entered their password (Windows or HemoIQ account) at a re-authentication
        /// prompt, UTC; null when never. An electronic signature records whether it was made just after one (#25).
        /// </summary>
        DateTime? LastReauthenticatedUtc { get; set; }
    }

    public sealed class SessionContext : ISessionContext
    {
        private volatile string _login;
        private volatile SessionInfo _info =
            new("Users not registered", "", CanRecord: true, ViewOnly: false);

        /// <param name="login">The login to act as; the signed-in Windows user when null.</param>
        public SessionContext(string? login = null)
        {
            _login = login ?? Environment.UserName ?? string.Empty;
        }

        public string CurrentLogin
        {
            get => _login;
            set => _login = value ?? string.Empty;
        }

        public SessionInfo Info => _info;

        public DateTime? LastReauthenticatedUtc { get; set; }

        public bool CanRecord => _info.CanRecord;

        public SessionInfo Refresh(DatabaseService db)
        {
            ArgumentNullException.ThrowIfNull(db);
            return _info = SessionAccess.Describe(db, CurrentLogin);
        }
    }
}
