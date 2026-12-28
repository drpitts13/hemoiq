using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using HemoIQ.Data.Providers;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data
{
    /// <summary>
    /// In-app user accounts (#24): an optional laboratory mode in which people sign in to HemoIQ with their
    /// own HemoIQ login and password instead of being identified by the Windows logon (for bench PCs that
    /// share one Windows account). Users and roles are the same registry and role-permission matrix as in
    /// Windows mode; only how the session's login is established changes. Passwords are hashed with
    /// <see cref="PasswordHasher"/> (PBKDF2-SHA256); no password is ever stored, logged or audited.
    /// </summary>
    public partial class DatabaseService : Repositories.IAccountRepository
    {
        internal const string AccountsMigrationDescription =
            "In-app user accounts: password hash, salt, iterations, forced change, failed sign-ins and lockout on users; security_settings for the sign-in mode";

        private const string SignInModeSetting = "sign_in_mode";

        /// <summary>SQLite migration 12.</summary>
        private void MigrateInAppAccounts()
        {
            var cols = GetColumnNames("users");
            void Add(string name, string definition)
            {
                if (!cols.Contains(name)) ExecNonQuery($"ALTER TABLE users ADD COLUMN {name} {definition}");
            }
            Add("password_hash", "TEXT");
            Add("password_salt", "TEXT");
            Add("password_iterations", "INTEGER");
            Add("must_change_password", "INTEGER NOT NULL DEFAULT 0");
            Add("failed_sign_ins", "INTEGER NOT NULL DEFAULT 0");
            Add("locked_until_utc", "TEXT");
            Add("password_changed_at_utc", "TEXT");
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS security_settings (
                    name TEXT PRIMARY KEY CHECK (length(name) BETWEEN 1 AND 64),
                    value TEXT NOT NULL CHECK (length(value) <= 256)
                )");
        }

        /// <summary>SQL Server migration 12.</summary>
        private void SqlServerInAppAccounts()
        {
            ExecNonQuery($@"
                ALTER TABLE users ADD
                    password_hash {T(128)} NULL,
                    password_salt {T(64)} NULL,
                    password_iterations INT NULL,
                    must_change_password INT NOT NULL CONSTRAINT df_users_must_change DEFAULT 0,
                    failed_sign_ins INT NOT NULL CONSTRAINT df_users_failed_sign_ins DEFAULT 0,
                    locked_until_utc {TMax} NULL,
                    password_changed_at_utc {TMax} NULL");
            ExecNonQuery($@"
                CREATE TABLE security_settings (
                    name {T(64)} NOT NULL PRIMARY KEY CHECK (LEN(name) BETWEEN 1 AND 64),
                    value {T(256)} NOT NULL
                )");
        }

        /// <summary>The laboratory's sign-in mode (<see cref="SignInMode"/>); Windows logins when not set.</summary>
        public string GetSignInMode()
        {
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT value FROM security_settings WHERE name = $n";
            cmd.Parameters.AddWithValue("$n", SignInModeSetting);
            var v = cmd.ExecuteScalar() as string;
            return SignInMode.IsValid(v) ? v! : SignInMode.Windows;
        }

        /// <summary>True when people sign in with HemoIQ accounts (<see cref="SignInMode.InApp"/>).</summary>
        public bool InAppAccountsEnabled => GetSignInMode() == SignInMode.InApp;

        /// <summary>
        /// Changes the sign-in mode. Administrator only, with a reason; audited (<c>update_sign_in_mode</c>).
        /// Turning HemoIQ accounts on is refused unless the session's user is an active Administrator with a
        /// HemoIQ password, so the laboratory cannot lock itself out.
        /// </summary>
        public void SetSignInMode(string mode, string reason)
        {
            AccessControl.DemandAdministrator(this, "change how people sign in");
            if (!SignInMode.IsValid(mode)) throw new ArgumentException($"Unknown sign-in mode '{mode}'.", nameof(mode));
            if (string.IsNullOrWhiteSpace(reason))
                throw new ReasonRequiredException("Enter the reason for changing how people sign in.", new[] { "sign-in mode" });
            var before = GetSignInMode();
            if (before == mode) return;
            if (mode == SignInMode.InApp)
            {
                var me = AccessControl.CurrentUser(this);
                if (me == null || me.Role != UserRole.Administrator || !me.HasPassword)
                    throw new InvalidOperationException(
                        "Set a HemoIQ password for your own Administrator account first (Set password), so you can sign in once HemoIQ accounts are on.");
            }
            RunInTransaction(() =>
            {
                using (var cmd = CreateCommand())
                {
                    cmd.CommandText = Sql(
                        "INSERT INTO security_settings (name, value) VALUES ($n, $v) ON CONFLICT(name) DO UPDATE SET value = $v",
                        @"UPDATE security_settings WITH (UPDLOCK, SERIALIZABLE) SET value = $v WHERE name = $n;
                          IF @@ROWCOUNT = 0 INSERT INTO security_settings (name, value) VALUES ($n, $v);");
                    cmd.Parameters.AddWithValue("$n", SignInModeSetting);
                    cmd.Parameters.AddWithValue("$v", mode);
                    cmd.ExecuteNonQuery();
                }
                AppendAudit("update_sign_in_mode", "settings", "security", reason.Trim(),
                    JsonSerializer.Serialize(new { signInMode = before }), JsonSerializer.Serialize(new { signInMode = mode }));
            });
        }

        /// <summary>
        /// Sets a user's HemoIQ password (Manage users). With <paramref name="mustChange"/> (the default) the
        /// user must choose a new password at the next sign-in, so the Administrator never knows the password
        /// in use. Clears a lockout. Audited (<c>set_password</c>) without the password.
        /// </summary>
        public void SetUserPassword(string login, string newPassword, bool mustChange = true)
        {
            AccessControl.Demand(this, Permission.ManageUsers);
            var user = FindUser(login) ?? throw new ArgumentException($"There is no user with login '{login}'.", nameof(login));
            if (PasswordPolicy.Problem(newPassword, user.Login) is string problem) throw new ArgumentException(problem, nameof(newPassword));
            RunInTransaction(() =>
            {
                StorePassword(user.Login, newPassword, mustChange);
                AppendAudit("set_password", "user", user.Login, null,
                    afterJson: JsonSerializer.Serialize(new { mustChangePassword = mustChange, setBy = Session.CurrentLogin }));
            });
        }

        /// <summary>
        /// The user changes their own password: the current one must be right (a wrong one counts as a failed
        /// sign-in). Audited (<c>change_password</c>) without either password.
        /// </summary>
        public SignInResult ChangeOwnPassword(string login, string currentPassword, string newPassword)
        {
            var check = CheckPassword(login, currentPassword, "change password");
            if (!check.Succeeded) return check;
            var user = FindUser(login)!;
            if (PasswordPolicy.Problem(newPassword, user.Login) is string problem)
                return new SignInResult(SignInOutcome.WrongPassword, problem);
            if (string.Equals(currentPassword, newPassword, StringComparison.Ordinal))
                return new SignInResult(SignInOutcome.WrongPassword, "Choose a password different from the current one.");
            RunInTransaction(() =>
            {
                StorePassword(user.Login, newPassword, mustChange: false);
                AppendAudit("change_password", "user", user.Login, null);
            });
            return new SignInResult(SignInOutcome.Success, "Password changed.");
        }

        /// <summary>
        /// Signs a person in with a HemoIQ account: on success the session acts as that user from now on
        /// (<see cref="ISessionContext.CurrentLogin"/>) and <c>sign_in</c> is audited. Failures are counted and
        /// audited (<c>sign_in_failed</c>, login only); <see cref="PasswordPolicy.LockoutThreshold"/> failures in a
        /// row lock the account for <see cref="PasswordPolicy.LockoutDuration"/> (<c>account_locked</c>).
        /// </summary>
        public SignInResult SignIn(string login, string password)
        {
            var result = CheckPassword(login, password, "sign in");
            // A password set by an Administrator must be replaced first (ChangeOwnPassword, then sign in again).
            if (result.Outcome != SignInOutcome.Success) return result;
            var user = FindUser(login)!;
            var previous = Session.CurrentLogin;
            Session.CurrentLogin = user.Login;
            AppendAudit("sign_in", "user", user.Login, null,
                afterJson: JsonSerializer.Serialize(new { previousLogin = string.IsNullOrEmpty(previous) ? null : previous, windowsLogin = Environment.UserName }));
            return result;
        }

        /// <summary>Ends the session's sign-in (switch user, sign out): audited, then no one is signed in.</summary>
        public void SignOut()
        {
            var login = Session.CurrentLogin;
            if (string.IsNullOrEmpty(login)) return;
            AppendAudit("sign_out", "user", login, null);
            Session.CurrentLogin = string.Empty;
        }

        /// <summary>
        /// Checks a user's HemoIQ password without changing who is signed in (re-authentication), with the
        /// same failure counting and lockout as <see cref="SignIn"/>.
        /// </summary>
        public SignInResult VerifyUserPassword(string login, string password) => CheckPassword(login, password, "re-authenticate");

        /// <summary>Clears a lockout and the failure count (Manage users). Audited (<c>unlock_account</c>).</summary>
        public void UnlockAccount(string login)
        {
            AccessControl.Demand(this, Permission.ManageUsers);
            var user = FindUser(login) ?? throw new ArgumentException($"There is no user with login '{login}'.", nameof(login));
            RunInTransaction(() =>
            {
                using (var cmd = CreateCommand())
                {
                    cmd.CommandText = "UPDATE users SET failed_sign_ins = 0, locked_until_utc = NULL WHERE login = $l";
                    cmd.Parameters.AddWithValue("$l", user.Login);
                    cmd.ExecuteNonQuery();
                }
                AppendAudit("unlock_account", "user", user.Login, null,
                    JsonSerializer.Serialize(new { user.FailedSignIns, user.LockedUntilUtc }), null);
            });
        }

        private AppUser? FindUser(string? login) =>
            string.IsNullOrWhiteSpace(login) ? null
                : GetUsers().FirstOrDefault(u => string.Equals(u.Login, login.Trim(), StringComparison.OrdinalIgnoreCase));

        private void StorePassword(string login, string password, bool mustChange)
        {
            var hash = PasswordHasher.Hash(password);
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                UPDATE users SET password_hash = $h, password_salt = $s, password_iterations = $i,
                    must_change_password = $m, failed_sign_ins = 0, locked_until_utc = NULL, password_changed_at_utc = $at
                WHERE login = $l";
            cmd.Parameters.AddWithValue("$h", hash.Hash);
            cmd.Parameters.AddWithValue("$s", hash.Salt);
            cmd.Parameters.AddWithValue("$i", hash.Iterations);
            cmd.Parameters.AddWithValue("$m", mustChange ? 1 : 0);
            cmd.Parameters.AddWithValue("$at", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$l", login);
            cmd.ExecuteNonQuery();
        }

        /// <summary>The password check behind sign-in, password change and re-authentication.</summary>
        private SignInResult CheckPassword(string login, string password, string purpose)
        {
            const string generic = "The login or password is not correct.";
            var user = FindUser(login);
            if (user == null || !user.Active)
            {
                AppendAudit("sign_in_failed", "user", string.IsNullOrWhiteSpace(login) ? "(blank)" : login.Trim(), $"Failed to {purpose}",
                    afterJson: JsonSerializer.Serialize(new { outcome = SignInOutcome.UnknownUser.ToString() }));
                return new SignInResult(SignInOutcome.UnknownUser, generic);
            }
            var now = DateTime.UtcNow;
            if (DateTime.TryParse(user.LockedUntilUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var until) && until > now)
                return new SignInResult(SignInOutcome.LockedOut,
                    $"This account is locked after {PasswordPolicy.LockoutThreshold} failed sign-ins until {until.ToLocalTime():HH:mm}. " +
                    "Try again then, or ask an Administrator to unlock it.", until);

            string? hash, salt;
            int iterations;
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = "SELECT password_hash, password_salt, password_iterations FROM users WHERE login = $l";
                cmd.Parameters.AddWithValue("$l", user.Login);
                using var r = cmd.ExecuteReader();
                r.Read();
                hash = r.IsDBNull(0) ? null : r.GetString(0);
                salt = r.IsDBNull(1) ? null : r.GetString(1);
                iterations = r.IsDBNull(2) ? 0 : r.GetInt32(2);
            }
            if (hash == null)
                return new SignInResult(SignInOutcome.NoPassword,
                    "No HemoIQ password has been set for this account. Ask an Administrator to set one (Preferences > Users & roles).");

            if (PasswordHasher.Verify(password, hash, salt, iterations))
            {
                RunInTransaction(() =>
                {
                    using var cmd = CreateCommand();
                    cmd.CommandText = "UPDATE users SET failed_sign_ins = 0, locked_until_utc = NULL WHERE login = $l AND (failed_sign_ins <> 0 OR locked_until_utc IS NOT NULL)";
                    cmd.Parameters.AddWithValue("$l", user.Login);
                    cmd.ExecuteNonQuery();
                    // Stored with fewer iterations than today's standard: re-hash now that the password is known.
                    if (iterations < PasswordHasher.Iterations) StorePassword(user.Login, password, user.MustChangePassword);
                });
                return user.MustChangePassword
                    ? new SignInResult(SignInOutcome.MustChangePassword, "Choose a new password before you continue.")
                    : new SignInResult(SignInOutcome.Success, "Signed in.");
            }

            var failures = user.FailedSignIns + 1;
            var lockNow = failures >= PasswordPolicy.LockoutThreshold;
            var lockedUntil = now + PasswordPolicy.LockoutDuration;
            RunInTransaction(() =>
            {
                using (var cmd = CreateCommand())
                {
                    cmd.CommandText = "UPDATE users SET failed_sign_ins = $f, locked_until_utc = $u WHERE login = $l";
                    cmd.Parameters.AddWithValue("$f", lockNow ? 0 : failures);
                    cmd.Parameters.AddWithValue("$u", lockNow ? lockedUntil.ToString("o", CultureInfo.InvariantCulture) : DBNull.Value);
                    cmd.Parameters.AddWithValue("$l", user.Login);
                    cmd.ExecuteNonQuery();
                }
                AppendAudit("sign_in_failed", "user", user.Login, $"Failed to {purpose}",
                    afterJson: JsonSerializer.Serialize(new { outcome = SignInOutcome.WrongPassword.ToString(), consecutiveFailures = failures }));
                if (lockNow)
                    AppendAudit("account_locked", "user", user.Login, $"{failures} failed sign-ins in a row",
                        afterJson: JsonSerializer.Serialize(new { lockedUntilUtc = lockedUntil.ToString("o", CultureInfo.InvariantCulture) }));
            });
            return lockNow
                ? new SignInResult(SignInOutcome.LockedOut,
                    $"This account is now locked for {PasswordPolicy.LockoutDuration.TotalMinutes:0} minutes after {failures} failed attempts. " +
                    "An Administrator can unlock it sooner.", lockedUntil)
                : new SignInResult(SignInOutcome.WrongPassword,
                    $"{generic} {PasswordPolicy.LockoutThreshold - failures} attempt(s) left before the account is locked.");
        }
    }
}
