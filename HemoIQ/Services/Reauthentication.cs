using System;
using System.Text.Json;
using HemoIQ.Data;

namespace HemoIQ.Services
{
    public enum ReauthOutcome
    {
        /// <summary>The password was correct for the signed-in Windows account.</summary>
        Verified,
        /// <summary>The person closed or cancelled the prompt.</summary>
        Cancelled,
        /// <summary>Windows did not accept the password.</summary>
        WrongPassword,
        /// <summary>A password was accepted, but for a different account than the session's.</summary>
        WrongUser,
        /// <summary>The prompt or the check could not run (for example the API failed).</summary>
        Unavailable,
    }

    /// <param name="Outcome">What happened.</param>
    /// <param name="Account">The account the person entered (never the password), when known.</param>
    /// <param name="Detail">A technical detail for the log, such as a Windows error code; never secret.</param>
    public sealed record ReauthResult(ReauthOutcome Outcome, string? Account = null, string? Detail = null);

    /// <summary>
    /// Asks the person at the workstation for their Windows password again and verifies it (#14).
    /// The application uses <see cref="WindowsReauthenticator"/>; tests use a fake. An implementation
    /// must never store, log or return the password.
    /// </summary>
    public interface IReauthenticator
    {
        /// <param name="expectedLogin">The session's Windows login; a password for another account is <see cref="ReauthOutcome.WrongUser"/>.</param>
        /// <param name="caption">Prompt title.</param>
        /// <param name="message">What the password confirms.</param>
        ReauthResult Prompt(string expectedLogin, string caption, string message);
    }

    /// <summary>
    /// Asks for the HemoIQ password of an in-app account (#24) and checks it with
    /// <see cref="DatabaseService.VerifyUserPassword"/>. The application shows a sign-in dialog;
    /// tests use a fake. Returns null when the person cancels. Never stores the password.
    /// </summary>
    public interface IInAppPasswordPrompt
    {
        SignInResult? Verify(DatabaseService db, string login, string caption, string message);
    }

    /// <param name="Allowed">The action may go ahead.</param>
    /// <param name="Message">What to tell the person when it may not (null after a cancel).</param>
    public sealed record ReauthDecision(bool Allowed, string? Message)
    {
        public static ReauthDecision Allow { get; } = new(true, null);
    }

    /// <summary>
    /// Applies the lab setting "Require Windows password to confirm and review identifications"
    /// (<see cref="Models.LabSettings.RequireReauthentication"/>). When it is on, Confirm ID and the
    /// supervisor review ask for the Windows password first: a cancel aborts with no change, and each
    /// failure is audited as <c>reauth_failed</c> (the outcome only, never what was typed). After
    /// <see cref="FailureLimit"/> failures in a row the message says so plainly. One instance per
    /// application (registered in <see cref="AppServices"/>), so the count belongs to this session.
    /// </summary>
    public sealed class ReauthenticationGate
    {
        public const string FailedAuditAction = "reauth_failed";
        public const int FailureLimit = 3;

        private readonly IReauthenticator _authenticator;
        private readonly ISettingsProvider _settings;
        private readonly IInAppPasswordPrompt? _inAppPrompt;
        private int _consecutiveFailures;

        /// <param name="inAppPrompt">Used instead of the Windows prompt when the laboratory uses HemoIQ accounts (#24).</param>
        public ReauthenticationGate(IReauthenticator authenticator, ISettingsProvider settings, IInAppPasswordPrompt? inAppPrompt = null)
        {
            _authenticator = authenticator ?? throw new ArgumentNullException(nameof(authenticator));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _inAppPrompt = inAppPrompt;
        }

        public bool Required => _settings.Current.RequireReauthentication;

        public int ConsecutiveFailures => _consecutiveFailures;

        /// <summary>
        /// Asks for the Windows password when the setting requires it, before <paramref name="action"/>
        /// on <paramref name="entityType"/> <paramref name="entityId"/>. Returns whether to continue.
        /// </summary>
        /// <param name="action">What is being signed, in words: "confirm the identification for 2026-001".</param>
        public ReauthDecision Confirm(DatabaseService db, string action, string entityType, string entityId)
        {
            ArgumentNullException.ThrowIfNull(db);
            if (!Required) return ReauthDecision.Allow;
            var login = db.Session.CurrentLogin;
            if (db.InAppAccountsEnabled) return ConfirmInApp(db, login, action);
            ReauthResult result;
            try
            {
                result = _authenticator.Prompt(login, "HemoIQ: confirm with your Windows password",
                    $"Enter the Windows password for {login} to {action}.");
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception
                                           or DllNotFoundException or EntryPointNotFoundException)
            {
                result = new ReauthResult(ReauthOutcome.Unavailable, Detail: ex.GetType().Name);
            }

            if (result.Outcome == ReauthOutcome.Verified &&
                !string.IsNullOrEmpty(result.Account) &&
                !SameAccount(result.Account, login))
                result = result with { Outcome = ReauthOutcome.WrongUser };

            switch (result.Outcome)
            {
                case ReauthOutcome.Verified:
                    _consecutiveFailures = 0;
                    db.Session.LastReauthenticatedUtc = DateTime.UtcNow;
                    return ReauthDecision.Allow;
                case ReauthOutcome.Cancelled:
                    return new ReauthDecision(false, null);
            }

            var failures = ++_consecutiveFailures;
            db.AppendAudit(FailedAuditAction, entityType, entityId, $"Windows password not verified to {action}",
                afterJson: JsonSerializer.Serialize(new
                {
                    outcome = result.Outcome.ToString(),
                    consecutiveFailures = failures,
                    expectedLogin = login,
                    enteredAccount = result.Account,
                    detail = result.Detail,
                }));
            AppLog.Info($"Re-authentication failed ({result.Outcome}) for {login}; {failures} in a row");
            var why = result.Outcome switch
            {
                ReauthOutcome.WrongUser =>
                    $"The password was for a different account ({result.Account}). Only the signed-in Windows user, {login}, can sign here.",
                ReauthOutcome.WrongPassword => "Windows did not accept the password.",
                _ => "The Windows password could not be checked on this workstation" +
                     (string.IsNullOrEmpty(result.Detail) ? "." : $" ({result.Detail})."),
            };
            var message = failures >= FailureLimit
                ? $"{why}\n\n{failures} attempts in a row have failed, and each one is recorded in the audit log. " +
                  "Check Caps Lock and the keyboard layout, and make sure you are the person signed in to Windows. " +
                  "If you have forgotten your password, ask your system administrator; nothing was changed."
                : $"{why} Nothing was changed. Try again.";
            return new ReauthDecision(false, message);
        }

        /// <summary>
        /// In-app accounts: the HemoIQ password of the signed-in account. Failures are counted, audited and
        /// can lock the account exactly as at sign-in (by <see cref="DatabaseService.VerifyUserPassword"/>).
        /// </summary>
        private ReauthDecision ConfirmInApp(DatabaseService db, string login, string action)
        {
            if (string.IsNullOrEmpty(login))
                return new ReauthDecision(false, "No one is signed in. Sign in first (File > Switch User).");
            if (_inAppPrompt == null)
                return new ReauthDecision(false, "The HemoIQ password could not be checked on this workstation. Nothing was changed.");
            var result = _inAppPrompt.Verify(db, login, "HemoIQ: confirm with your HemoIQ password",
                $"Enter the HemoIQ password for {login} to {action}.");
            if (result == null) return new ReauthDecision(false, null);
            if (result.Succeeded)
            {
                _consecutiveFailures = 0;
                db.Session.LastReauthenticatedUtc = DateTime.UtcNow;
                return ReauthDecision.Allow;
            }
            _consecutiveFailures++;
            return new ReauthDecision(false, result.Message + " Nothing was changed.");
        }

        /// <summary>"DOMAIN\user", "user@domain" and "user" match the login "user" (case-insensitive).</summary>
        public static bool SameAccount(string account, string login)
        {
            static string Bare(string a)
            {
                var s = a.Trim();
                var slash = s.LastIndexOf('\\');
                if (slash >= 0) s = s[(slash + 1)..];
                var at = s.IndexOf('@', StringComparison.Ordinal);
                if (at > 0) s = s[..at];
                return s;
            }
            return string.Equals(Bare(account), Bare(login), StringComparison.OrdinalIgnoreCase);
        }
    }
}
