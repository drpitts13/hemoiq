using HemoIQ.Services;

namespace HemoIQ.Data.Repositories
{
    /// <summary>
    /// In-app user accounts and the laboratory's sign-in mode (#24). Implemented by
    /// <see cref="DatabaseService"/> (DatabaseService.Accounts.cs). Passwords pass through these methods
    /// only to be hashed or checked; none is stored, logged or audited.
    /// </summary>
    public interface IAccountRepository
    {
        /// <summary>The laboratory's sign-in mode (<see cref="SignInMode"/>); Windows logins when not set.</summary>
        string GetSignInMode();

        /// <summary>Changes the sign-in mode. Administrator only, with a reason; audited.</summary>
        void SetSignInMode(string mode, string reason);

        /// <summary>Sets a user's HemoIQ password (Manage users); by default the user must change it at the next sign-in.</summary>
        void SetUserPassword(string login, string newPassword, bool mustChange = true);

        /// <summary>The user changes their own password; the current one must be right.</summary>
        SignInResult ChangeOwnPassword(string login, string currentPassword, string newPassword);

        /// <summary>Signs in with a HemoIQ account; on success the session acts as that user.</summary>
        SignInResult SignIn(string login, string password);

        /// <summary>Ends the session's sign-in (switch user); audited.</summary>
        void SignOut();

        /// <summary>Checks a password without changing who is signed in (re-authentication).</summary>
        SignInResult VerifyUserPassword(string login, string password);

        /// <summary>Clears a lockout (Manage users); audited.</summary>
        void UnlockAccount(string login);
    }
}
