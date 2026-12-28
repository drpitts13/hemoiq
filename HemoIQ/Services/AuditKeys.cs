using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace HemoIQ.Services
{
    /// <summary>Where an audit key is kept (<c>audit_keys.storage</c>).</summary>
    public static class AuditKeyStorage
    {
        /// <summary>
        /// SQLite: the key is in the database, encrypted with Windows DPAPI in LocalMachine scope, so only
        /// a program running on the computer that created it can use it. A copy of the database file
        /// taken to another computer cannot be re-signed there.
        /// </summary>
        public const string DpapiMachine = "dpapi_machine";

        /// <summary>
        /// SQL Server: the key is in a file outside the database (database.json <c>AuditKeyFile</c>, on a
        /// share the database administrator cannot read); the database holds only its fingerprint.
        /// </summary>
        public const string KeyFile = "key_file";
    }

    /// <summary>One audit key period: entries from <see cref="FromAuditId"/> on carry an HMAC under this key.</summary>
    public sealed record AuditKeyEpoch(int KeyId, long FromAuditId, string Fingerprint, string Storage,
        string CreatedAtUtc, string CreatedBy)
    {
        public string StorageLabel => Storage == AuditKeyStorage.DpapiMachine
            ? "in the database, protected for this computer (DPAPI)"
            : "in the key file named in database.json";
    }

    /// <summary>
    /// The keyed audit hash (#23): each audit entry's chain hash (<c>row_hash</c>, which already covers the
    /// entry and every entry before it) is signed with HMAC-SHA256 under a 256-bit secret key. Someone
    /// who can edit the database but does not hold the key can no longer rebuild a consistent chain after
    /// changing an entry. Keys are never logged; only their fingerprint (SHA-256 of the key) is stored
    /// in the database and shown.
    /// </summary>
    public static class AuditKeys
    {
        public const int KeyBytes = 32;

        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("HemoIQ.AuditKey.v1");

        public static byte[] NewKey() => RandomNumberGenerator.GetBytes(KeyBytes);

        /// <summary>Lower-case hex SHA-256 of the key: identifies it without revealing it.</summary>
        public static string Fingerprint(byte[] key) =>
            Convert.ToHexString(SHA256.HashData(key)).ToLowerInvariant();

        /// <summary>Lower-case hex HMAC-SHA256 of <paramref name="text"/> (UTF-8) under <paramref name="key"/>.</summary>
        public static string Mac(byte[] key, string text) =>
            Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

        /// <summary>Constant-time comparison of two hex MACs.</summary>
        public static bool SameMac(string? a, string? b) =>
            a != null && b != null && a.Length == b.Length &&
            CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a), Encoding.ASCII.GetBytes(b));

        /// <summary>Encrypts a key with DPAPI, LocalMachine scope (base64), for <see cref="AuditKeyStorage.DpapiMachine"/>.</summary>
        public static string ProtectForThisComputer(byte[] key) =>
            Convert.ToBase64String(ProtectedData.Protect(key, Entropy, DataProtectionScope.LocalMachine));

        /// <summary>Decrypts a DPAPI-protected key, or null when it cannot be (another computer, or damaged).</summary>
        public static byte[]? UnprotectOnThisComputer(string? protectedKey)
        {
            if (string.IsNullOrEmpty(protectedKey)) return null;
            try
            {
                var key = ProtectedData.Unprotect(Convert.FromBase64String(protectedKey), Entropy, DataProtectionScope.LocalMachine);
                return key.Length == KeyBytes ? key : null;
            }
            catch (CryptographicException)
            {
                return null;
            }
            catch (FormatException)
            {
                return null;
            }
        }

        /// <summary>Reads a key file (the key in base64 on one line), or null when it is missing or unreadable.</summary>
        public static byte[]? ReadKeyFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var key = Convert.FromBase64String(File.ReadAllText(path).Trim());
                return key.Length == KeyBytes ? key : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
            {
                return null;
            }
        }

        /// <summary>Creates a new key file; refuses to replace an existing one.</summary>
        public static byte[] CreateKeyFile(string path)
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var key = NewKey();
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                writer.Write(Convert.ToBase64String(key));
            return key;
        }
    }
}
