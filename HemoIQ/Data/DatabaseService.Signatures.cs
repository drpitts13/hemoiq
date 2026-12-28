using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using HemoIQ.Data.Providers;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data
{
    /// <summary>Electronic signature manifestations (#25, 21 CFR 11.50 and 11.70).</summary>
    public partial class DatabaseService : Repositories.ISignatureRepository
    {
        internal const string SignaturesMigrationDescription =
            "Electronic signatures: signer name, date and time (UTC and local) and meaning, linked to the record signed";

        public const string SignatureAuditAction = "electronic_signature";

        /// <summary>A password re-entered this recently counts as re-authentication for a signature.</summary>
        public static readonly TimeSpan SignatureReauthenticationWindow = TimeSpan.FromMinutes(2);

        /// <summary>SQLite migration 14.</summary>
        private void MigrateSignatures()
        {
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS signatures (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    entity_type TEXT NOT NULL CHECK (length(entity_type) BETWEEN 1 AND 32),
                    entity_id TEXT NOT NULL CHECK (length(entity_id) BETWEEN 1 AND 64),
                    meaning TEXT NOT NULL CHECK (length(meaning) BETWEEN 1 AND 64),
                    signer_login TEXT NOT NULL,
                    signer_name TEXT NOT NULL,
                    signer_initials TEXT,
                    signed_at_utc TEXT NOT NULL,
                    signed_at_local TEXT NOT NULL,
                    reauthenticated INTEGER NOT NULL DEFAULT 0,
                    signed_content TEXT,
                    status TEXT NOT NULL DEFAULT 'valid' CHECK (status IN ('valid','withdrawn')),
                    withdrawn_at_utc TEXT,
                    withdrawn_reason TEXT
                )");
            ExecNonQuery("CREATE INDEX IF NOT EXISTS idx_signatures_entity ON signatures(entity_type, entity_id)");
        }

        /// <summary>SQL Server migration 14.</summary>
        private void SqlServerSignatures()
        {
            ExecNonQuery($@"
                CREATE TABLE signatures (
                    id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                    entity_type {T(32)} NOT NULL CHECK (LEN(entity_type) BETWEEN 1 AND 32),
                    entity_id {T(64)} NOT NULL CHECK (LEN(entity_id) BETWEEN 1 AND 64),
                    meaning {T(64)} NOT NULL CHECK (LEN(meaning) BETWEEN 1 AND 64),
                    signer_login {T(128)} NOT NULL,
                    signer_name {T(256)} NOT NULL,
                    signer_initials {T(12)} NULL,
                    signed_at_utc {T(40)} NOT NULL,
                    signed_at_local {T(40)} NOT NULL,
                    reauthenticated INT NOT NULL DEFAULT 0,
                    signed_content {TMax} NULL,
                    status {T(16)} NOT NULL DEFAULT 'valid' CHECK (status IN ('valid','withdrawn')),
                    withdrawn_at_utc {T(40)} NULL,
                    withdrawn_reason {TMax} NULL
                )");
            ExecNonQuery("CREATE INDEX idx_signatures_entity ON signatures(entity_type, entity_id)");
        }

        public List<ElectronicSignature> GetSignatures(string entityType, string entityId)
        {
            var list = new List<ElectronicSignature>();
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT * FROM signatures WHERE entity_type = $t AND entity_id = $id ORDER BY id";
            cmd.Parameters.AddWithValue("$t", entityType);
            cmd.Parameters.AddWithValue("$id", entityId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new ElectronicSignature
                {
                    Id = SafeGetLong(r, "id") ?? 0,
                    EntityType = SafeGetString(r, "entity_type") ?? "",
                    EntityId = SafeGetString(r, "entity_id") ?? "",
                    Meaning = SafeGetString(r, "meaning") ?? "",
                    SignerLogin = SafeGetString(r, "signer_login") ?? "",
                    SignerName = SafeGetString(r, "signer_name") ?? "",
                    SignerInitials = SafeGetString(r, "signer_initials"),
                    SignedAtUtc = SafeGetString(r, "signed_at_utc") ?? "",
                    SignedAtLocal = SafeGetString(r, "signed_at_local") ?? "",
                    Reauthenticated = (SafeGetLong(r, "reauthenticated") ?? 0) != 0,
                    Signed = SafeGetString(r, "signed_content"),
                    Status = SafeGetString(r, "status") ?? ElectronicSignature.Valid,
                    WithdrawnAtUtc = SafeGetString(r, "withdrawn_at_utc"),
                    WithdrawnReason = SafeGetString(r, "withdrawn_reason"),
                });
            return list;
        }

        /// <summary>
        /// Records a signature by the session's user on a specimen, inside the caller's transaction, with its
        /// audit entry. The name is the registered user's full name (the login and initials when users are not
        /// registered).
        /// </summary>
        private ElectronicSignature RecordSignature(string accession, string meaning, string? initials, string? signedContent)
        {
            var now = DateTimeOffset.Now;
            var me = AccessControl.CurrentUser(this);
            var login = Session.CurrentLogin;
            var sig = new ElectronicSignature
            {
                EntityType = "specimen",
                EntityId = accession,
                Meaning = meaning,
                SignerLogin = string.IsNullOrEmpty(login) ? "(unknown)" : login,
                SignerName = !string.IsNullOrWhiteSpace(me?.Name) ? me!.Name!.Trim()
                    : !string.IsNullOrWhiteSpace(initials) ? initials! : (string.IsNullOrEmpty(login) ? "(unknown)" : login),
                SignerInitials = me?.Initials ?? initials,
                SignedAtUtc = now.UtcDateTime.ToString("o", CultureInfo.InvariantCulture),
                SignedAtLocal = now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
                Reauthenticated = Session.LastReauthenticatedUtc is DateTime at &&
                                  now.UtcDateTime - at <= SignatureReauthenticationWindow && now.UtcDateTime >= at,
                Signed = signedContent,
            };
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = @"
                    INSERT INTO signatures (entity_type, entity_id, meaning, signer_login, signer_name, signer_initials,
                        signed_at_utc, signed_at_local, reauthenticated, signed_content, status)
                    VALUES ($t, $id, $m, $login, $name, $ini, $utc, $local, $re, $content, 'valid');
                    SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$t", sig.EntityType);
                cmd.Parameters.AddWithValue("$id", sig.EntityId);
                cmd.Parameters.AddWithValue("$m", sig.Meaning);
                cmd.Parameters.AddWithValue("$login", sig.SignerLogin);
                cmd.Parameters.AddWithValue("$name", sig.SignerName);
                cmd.Parameters.AddWithValue("$ini", (object?)sig.SignerInitials ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$utc", sig.SignedAtUtc);
                cmd.Parameters.AddWithValue("$local", sig.SignedAtLocal);
                cmd.Parameters.AddWithValue("$re", sig.Reauthenticated ? 1 : 0);
                cmd.Parameters.AddWithValue("$content", (object?)signedContent ?? DBNull.Value);
                sig.Id = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
            AppendAudit(SignatureAuditAction, "specimen", accession, sig.Meaning,
                afterJson: JsonSerializer.Serialize(new
                {
                    signatureId = sig.Id,
                    meaning = sig.Meaning,
                    signerName = sig.SignerName,
                    signerLogin = sig.SignerLogin,
                    signedAtUtc = sig.SignedAtUtc,
                    signedAtLocal = sig.SignedAtLocal,
                    reauthenticated = sig.Reauthenticated,
                    signed = signedContent,
                }));
            return sig;
        }

        /// <summary>Withdraws a specimen's valid signatures (its identification was cleared or replaced), inside the caller's transaction.</summary>
        private void WithdrawSignatures(string accession, string reason)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = @"UPDATE signatures SET status = 'withdrawn', withdrawn_at_utc = $at, withdrawn_reason = $r
                                WHERE entity_type = 'specimen' AND entity_id = $id AND status = 'valid'";
            cmd.Parameters.AddWithValue("$at", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$r", reason);
            cmd.Parameters.AddWithValue("$id", accession);
            cmd.ExecuteNonQuery();
        }
    }
}
