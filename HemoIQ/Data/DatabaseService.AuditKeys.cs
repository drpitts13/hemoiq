using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using HemoIQ.Data.Providers;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data
{
    /// <summary>
    /// The keyed audit hash (#23). Every audit entry already carries an unkeyed SHA-256 chain hash
    /// (migration 2). From the point a key period starts, each entry also gets <c>row_hmac</c>: the
    /// HMAC-SHA256 of its chain hash under a secret key, so the chain cannot be rebuilt by someone who
    /// can edit the database but does not hold the key. Key periods are rows of <c>audit_keys</c>
    /// (<see cref="AuditKeyEpoch"/>); entries before the first period stay verifiable by the unkeyed chain.
    /// <para>
    /// SQLite: migration 11 starts the first period with a new key kept in the database, protected with
    /// DPAPI for this computer (LocalMachine). SQL Server: the key lives in the file named by
    /// <c>AuditKeyFile</c> in database.json (a share the DBA cannot read); the database stores only its
    /// fingerprint. See docs/SQL_SERVER.md.
    /// </para>
    /// </summary>
    public partial class DatabaseService : Repositories.IAuditKeyRepository
    {
        internal const string AuditKeyMigrationDescription =
            "Keyed audit hash: audit_keys and an HMAC-SHA256 (row_hmac) of each audit entry's chain hash; keyed hashing starts here";

        public const string AuditKeyStartedAction = "audit_key_started";

        /// <summary>Key material by fingerprint (null: not usable on this workstation), read once per key.</summary>
        private readonly Dictionary<string, byte[]?> _auditKeyMaterial = new(StringComparer.Ordinal);

        private bool? _auditHmacEnabled;

        private bool AuditHmacEnabled() =>
            _auditHmacEnabled ??= GetColumnNames("audit_events").Contains("row_hmac");

        /// <summary>SQLite migration 11: the column, the key table and the first key period (DPAPI-protected key).</summary>
        private void MigrateAuditKeys()
        {
            if (!GetColumnNames("audit_events").Contains("row_hmac"))
                ExecNonQuery("ALTER TABLE audit_events ADD COLUMN row_hmac TEXT");
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS audit_keys (
                    key_id INTEGER PRIMARY KEY AUTOINCREMENT,
                    from_audit_id INTEGER NOT NULL CHECK (from_audit_id >= 1),
                    fingerprint TEXT NOT NULL CHECK (length(fingerprint) = 64),
                    storage TEXT NOT NULL CHECK (storage IN ('dpapi_machine','key_file')),
                    protected_key TEXT,
                    created_at_utc TEXT NOT NULL,
                    created_by TEXT NOT NULL
                )");
            _auditHmacEnabled = true;
            // Keyed hashing starts with the next entry (this migration's own schema_migration entry, on
            // an existing database). Entries before it are verified by the unkeyed chain only.
            if (GetAuditKeyEpochs().Count == 0)
                InsertAuditKeyEpoch(GetAuditSequence() + 1, AuditKeys.NewKey(), AuditKeyStorage.DpapiMachine);
        }

        /// <summary>SQL Server migration 11: the column and the key table. A key period starts when a key file is configured.</summary>
        private void SqlServerAuditKeys()
        {
            ExecNonQuery($"ALTER TABLE audit_events ADD row_hmac {TMax} NULL");
            ExecNonQuery($@"
                CREATE TABLE audit_keys (
                    key_id INT IDENTITY(1,1) PRIMARY KEY,
                    from_audit_id BIGINT NOT NULL CHECK (from_audit_id >= 1),
                    fingerprint {T(64)} NOT NULL CHECK (LEN(fingerprint) = 64),
                    storage {T(16)} NOT NULL CHECK (storage IN ('dpapi_machine','key_file')),
                    protected_key {TMax},
                    created_at_utc {TMax} NOT NULL,
                    created_by {TMax} NOT NULL
                )");
            _auditHmacEnabled = true;
        }

        /// <summary>Every key period, oldest first (no key material).</summary>
        public List<AuditKeyEpoch> GetAuditKeyEpochs()
        {
            var list = new List<AuditKeyEpoch>();
            if (!GetTableNames().Contains("audit_keys", StringComparer.Ordinal)) return list;
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT key_id, from_audit_id, fingerprint, storage, created_at_utc, created_by FROM audit_keys ORDER BY from_audit_id, key_id";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new AuditKeyEpoch(r.GetInt32(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5)));
            return list;
        }

        private void InsertAuditKeyEpoch(long fromAuditId, byte[] key, string storage)
        {
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = @"
                    INSERT INTO audit_keys (from_audit_id, fingerprint, storage, protected_key, created_at_utc, created_by)
                    VALUES ($from, $fp, $storage, $key, $at, $by)";
                cmd.Parameters.AddWithValue("$from", fromAuditId);
                cmd.Parameters.AddWithValue("$fp", AuditKeys.Fingerprint(key));
                cmd.Parameters.AddWithValue("$storage", storage);
                cmd.Parameters.AddWithValue("$key", storage == AuditKeyStorage.DpapiMachine
                    ? AuditKeys.ProtectForThisComputer(key) : DBNull.Value);
                cmd.Parameters.AddWithValue("$at", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$by", Session.CurrentLogin);
                cmd.ExecuteNonQuery();
            }
            _auditKeyMaterial[AuditKeys.Fingerprint(key)] = key;
        }

        /// <summary>
        /// The key of a period on this workstation, or null when it cannot be used here (a DPAPI key from
        /// another computer, a missing or different key file). Never logged.
        /// </summary>
        internal byte[]? AuditKeyMaterial(AuditKeyEpoch epoch)
        {
            if (_auditKeyMaterial.TryGetValue(epoch.Fingerprint, out var cached)) return cached;
            byte[]? key = null;
            if (epoch.Storage == AuditKeyStorage.DpapiMachine)
            {
                using var cmd = CreateCommand();
                cmd.CommandText = "SELECT protected_key FROM audit_keys WHERE key_id = $id";
                cmd.Parameters.AddWithValue("$id", epoch.KeyId);
                key = AuditKeys.UnprotectOnThisComputer(cmd.ExecuteScalar() as string);
            }
            else if (AuditKeyFilePath is string path)
            {
                // The current key file, or the copy kept when the key was renewed.
                foreach (var candidate in new[] { path, ArchivedKeyFilePath(path, epoch.Fingerprint) })
                    if (AuditKeys.ReadKeyFile(candidate) is byte[] k && AuditKeys.Fingerprint(k) == epoch.Fingerprint)
                    {
                        key = k;
                        break;
                    }
            }
            if (key != null && AuditKeys.Fingerprint(key) != epoch.Fingerprint) key = null;
            _auditKeyMaterial[epoch.Fingerprint] = key;
            return key;
        }

        /// <summary>The configured SQL Server key file (database.json AuditKeyFile), or null.</summary>
        private string? AuditKeyFilePath =>
            IsSqlServer && !string.IsNullOrWhiteSpace(Connection?.AuditKeyFile) ? Connection!.AuditKeyFile!.Trim() : null;

        private static string ArchivedKeyFilePath(string path, string fingerprint) =>
            path + "." + fingerprint[..12] + ".retired";

        /// <summary>The HMAC for a new audit entry, or null (no key period yet, or its key is not available here).</summary>
        private string? AuditMacFor(long auditId, string rowHash)
        {
            if (!AuditHmacEnabled()) return null;
            AuditKeyEpoch? epoch;
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT key_id, from_audit_id, fingerprint, storage, created_at_utc, created_by
                    FROM audit_keys WHERE from_audit_id <= $id ORDER BY from_audit_id DESC, key_id DESC LIMIT 1";
                cmd.Parameters.AddWithValue("$id", auditId);
                using var r = cmd.ExecuteReader();
                epoch = r.Read()
                    ? new AuditKeyEpoch(r.GetInt32(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5))
                    : null;
            }
            if (epoch == null) return null;
            var key = AuditKeyMaterial(epoch);
            if (key == null)
            {
                if (_auditKeyWarned.Add(epoch.KeyId))
                    AppLog.Info($"Audit key {epoch.Fingerprint[..12]} is not available on this workstation; new audit entries carry the unkeyed chain hash only.");
                return null;
            }
            return AuditKeys.Mac(key, rowHash);
        }

        private readonly HashSet<int> _auditKeyWarned = new();

        /// <summary>
        /// Starts a new key period (Administrator only; audited as <c>audit_key_started</c>). The entry that
        /// announces it is signed by the previous key, so the new key is vouched for by the old one. On
        /// SQLite a new DPAPI-protected key is stored in the database. On SQL Server the key file named in
        /// database.json is used, created when missing; with <paramref name="renew"/> the current file is
        /// kept beside it (*.retired) and replaced with a new key.
        /// </summary>
        public AuditKeyEpoch StartNewAuditKey(string reason, bool renew = true)
        {
            AccessControl.DemandAdministrator(this, "start a new audit key");
            if (string.IsNullOrWhiteSpace(reason))
                throw new ReasonRequiredException("Enter the reason for starting a new audit key.", new[] { "audit key" });
            return StartAuditKeyCore(reason.Trim(), renew);
        }

        private AuditKeyEpoch StartAuditKeyCore(string reason, bool renew)
        {
            byte[] key;
            string storage;
            if (IsSqlServer)
            {
                var path = AuditKeyFilePath ?? throw new InvalidOperationException(
                    "No audit key file is configured. Add \"AuditKeyFile\" (a path on a share the database administrator " +
                    "cannot read) to database.json on every workstation; see the SQL Server notes.");
                storage = AuditKeyStorage.KeyFile;
                var existing = AuditKeys.ReadKeyFile(path);
                if (existing != null && renew)
                {
                    File.Copy(path, ArchivedKeyFilePath(path, AuditKeys.Fingerprint(existing)), overwrite: true);
                    File.Delete(path);
                    existing = null;
                }
                key = existing ?? AuditKeys.CreateKeyFile(path);
            }
            else
            {
                storage = AuditKeyStorage.DpapiMachine;
                key = AuditKeys.NewKey();
            }
            var fingerprint = AuditKeys.Fingerprint(key);
            RunInTransaction(() =>
            {
                AppendAudit(AuditKeyStartedAction, "audit_log", fingerprint[..12], reason,
                    afterJson: JsonSerializer.Serialize(new { fingerprint, storage }));
                InsertAuditKeyEpoch(GetAuditSequence() + 1, key, storage);
            });
            AppLog.Info($"Audit key {fingerprint[..12]} started ({storage}).");
            return GetAuditKeyEpochs().Last();
        }

        /// <summary>
        /// SQL Server, at start-up: when a key file is configured and the newest key period is not that
        /// file's key, starts a period with it (creating the file when no period exists yet). A database
        /// with no audit entries is left alone, so Copy SQLite Data to SQL Server still finds it empty.
        /// </summary>
        private void EnsureSqlServerAuditKey()
        {
            if (AuditKeyFilePath is not string path || !AuditHmacEnabled()) return;
            try
            {
                var epochs = GetAuditKeyEpochs();
                var fileKey = AuditKeys.ReadKeyFile(path);
                var latest = epochs.LastOrDefault();
                if (fileKey != null && latest != null && latest.Fingerprint == AuditKeys.Fingerprint(fileKey)) return;
                if (GetAuditSequence() == 0) return;
                if (fileKey == null && epochs.Any(e => e.Storage == AuditKeyStorage.KeyFile))
                {
                    AppLog.Info($"The audit key file {path} is missing or unreadable; new audit entries carry the unkeyed chain hash only.");
                    return;
                }
                StartAuditKeyCore("Audit key file configured for this database", renew: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Data.Common.DbException)
            {
                AppLog.Error($"Could not start the keyed audit hash with {path}", ex);
            }
        }
    }
}
