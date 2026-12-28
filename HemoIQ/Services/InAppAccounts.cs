using System;
using System.Linq;
using System.Security.Cryptography;

namespace HemoIQ.Services
{
    /// <summary>
    /// How people sign in to HemoIQ (#24), a laboratory-wide choice stored in the database
    /// (<c>security_settings</c>), so every workstation of a shared database follows it and it cannot be
    /// changed by editing one workstation's files.
    /// </summary>
    public static class SignInMode
    {
        /// <summary>The default: the signed-in Windows login is the HemoIQ user (no HemoIQ password).</summary>
        public const string Windows = "windows";

        /// <summary>
        /// In-app accounts: each person signs in to HemoIQ with their own HemoIQ login and password, for
        /// bench PCs that share one Windows logon. Session lock and re-authentication use that password.
        /// </summary>
        public const string InApp = "in_app";

        public static bool IsValid(string? mode) => mode is Windows or InApp;

        public static string Label(string mode) => mode == InApp
            ? "HemoIQ accounts (each person signs in with a HemoIQ password)"
            : "Windows logins (the signed-in Windows user)";
    }

    /// <summary>
    /// PBKDF2-SHA256 password hashing for in-app accounts (#24): a random 16-byte salt per user, at least
    /// <see cref="Iterations"/> iterations (OWASP 2023 guidance for PBKDF2-HMAC-SHA256), a 32-byte hash and a
    /// constant-time comparison. Only the hash, salt and iteration count are stored; a password is never
    /// stored, logged or written to the audit log.
    /// </summary>
    public static class PasswordHasher
    {
        public const int Iterations = 210_000;
        public const int SaltBytes = 16;
        public const int HashBytes = 32;

        public sealed record PasswordHash(string Hash, string Salt, int Iterations);

        public static PasswordHash Hash(string password)
        {
            ArgumentNullException.ThrowIfNull(password);
            var salt = RandomNumberGenerator.GetBytes(SaltBytes);
            var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashBytes);
            return new PasswordHash(Convert.ToBase64String(hash), Convert.ToBase64String(salt), Iterations);
        }

        /// <summary>True when <paramref name="password"/> matches the stored hash.</summary>
        public static bool Verify(string password, string? hash, string? salt, int iterations)
        {
            if (password == null || string.IsNullOrEmpty(hash) || string.IsNullOrEmpty(salt) || iterations < 1) return false;
            byte[] expected, saltBytes;
            try
            {
                expected = Convert.FromBase64String(hash);
                saltBytes = Convert.FromBase64String(salt);
            }
            catch (FormatException)
            {
                return false;
            }
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, saltBytes, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
    }

    /// <summary>The rules a new in-app password must meet (#24).</summary>
    public static class PasswordPolicy
    {
        public const int MinLength = 10;
        public const int MaxLength = 128;

        /// <summary>Failed sign-ins in a row that lock the account.</summary>
        public const int LockoutThreshold = 5;

        /// <summary>How long a locked account stays locked (an Administrator can unlock it sooner).</summary>
        public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

        /// <summary>Why <paramref name="password"/> may not be used, or null when it may.</summary>
        public static string? Problem(string? password, string login)
        {
            if (string.IsNullOrEmpty(password) || password.Length < MinLength)
                return $"The password must be at least {MinLength} characters long.";
            if (password.Length > MaxLength) return $"The password cannot be longer than {MaxLength} characters.";
            if (!string.IsNullOrWhiteSpace(login) && password.Contains(login.Trim(), StringComparison.OrdinalIgnoreCase))
                return "The password cannot contain the login.";
            if (password.Trim().Length == 0 || password.Distinct().Count() < 4)
                return "The password is too simple: use at least four different characters.";
            return null;
        }
    }

    public enum SignInOutcome
    {
        /// <summary>The password is correct.</summary>
        Success,
        /// <summary>The password is correct, but the user must choose a new one before working.</summary>
        MustChangePassword,
        /// <summary>The password is wrong (the failure is counted).</summary>
        WrongPassword,
        /// <summary>Too many failures: the account is locked until <see cref="SignInResult.LockedUntilUtc"/>.</summary>
        LockedOut,
        /// <summary>No active user has this login (the message does not say which, so logins cannot be probed).</summary>
        UnknownUser,
        /// <summary>The user has no HemoIQ password yet; an Administrator must set one.</summary>
        NoPassword,
    }

    /// <param name="Outcome">What happened.</param>
    /// <param name="Message">What to tell the person.</param>
    /// <param name="LockedUntilUtc">When a lockout ends, for <see cref="SignInOutcome.LockedOut"/>.</param>
    public sealed record SignInResult(SignInOutcome Outcome, string Message, DateTime? LockedUntilUtc = null)
    {
        public bool Succeeded => Outcome is SignInOutcome.Success or SignInOutcome.MustChangePassword;
    }
}
