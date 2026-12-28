using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>The outcome of walking the audit hash chain.</summary>
    /// <param name="Intact">True when every entry is unchanged and in its place.</param>
    /// <param name="Entries">Entries in the log.</param>
    /// <param name="VerifiedEntries">Entries checked before the first broken link (all of them when intact).</param>
    /// <param name="FirstBadId">The id of the first entry that fails, or null.</param>
    /// <param name="Problem">Why it fails, in plain words; empty when intact.</param>
    public sealed record AuditVerification(bool Intact, int Entries, int VerifiedEntries, long? FirstBadId, string Problem)
    {
        /// <summary>The keyed hash check (#23), reported beside the unkeyed chain; null when not run.</summary>
        public KeyedAuditVerification? Keyed { get; init; }

        /// <summary>Both checks passed (the keyed one when the database uses a key).</summary>
        public bool FullyVerified => Intact && (Keyed == null || !Keyed.Configured || Keyed.Intact);

        public string Summary => (Intact
            ? $"Audit log verified: all {Entries} entries are unchanged and in order."
            : $"Audit log check FAILED at entry {FirstBadId?.ToString(CultureInfo.InvariantCulture) ?? "(end)"}: {Problem} " +
              $"{VerifiedEntries} of {Entries} entries verified before it.") +
            (Keyed == null ? "" : "\n" + Keyed.Summary);
    }

    /// <summary>The outcome of checking the keyed hash (HMAC) of every entry written under an audit key (#23).</summary>
    /// <param name="Configured">The database has at least one key period.</param>
    /// <param name="Intact">Every keyed entry carries a valid HMAC and every key period is announced as it should be.</param>
    /// <param name="Checked">Entries whose HMAC was checked and found valid.</param>
    /// <param name="Unverifiable">Entries that could not be checked because their key is not available on this workstation.</param>
    /// <param name="KeyedFromId">The first entry of the first key period (keyed hashing starts here).</param>
    /// <param name="FirstBadId">The first entry that fails, or null.</param>
    /// <param name="Problem">Why it fails; empty when intact.</param>
    /// <param name="KeyPeriods">Key periods in the database.</param>
    public sealed record KeyedAuditVerification(bool Configured, bool Intact, int Checked, int Unverifiable,
        long? KeyedFromId, long? FirstBadId, string Problem, int KeyPeriods)
    {
        public static KeyedAuditVerification NotConfigured { get; } = new(false, true, 0, 0, null, null, "", 0);

        public string Summary => !Configured
            ? "Keyed audit hash: not in use for this database (no audit key), so only the unkeyed chain was checked."
            : Intact
                ? $"Keyed audit hash verified: {Checked} entries from entry {KeyedFromId?.ToString(CultureInfo.InvariantCulture)} on carry a valid HMAC " +
                  $"({KeyPeriods} key period(s)). Entries before {KeyedFromId?.ToString(CultureInfo.InvariantCulture)} were written before keyed hashing started and are covered by the unkeyed chain."
                : $"Keyed audit hash check FAILED{(FirstBadId is long id ? " at entry " + id.ToString(CultureInfo.InvariantCulture) : "")}: {Problem}";
    }

    /// <summary>
    /// The tamper-evident audit log (#15). Each audit row stores the SHA-256 of a canonical
    /// serialization of its own fields (id, time, operator, action, entity type and id, reason,
    /// before and after JSON) together with the previous row's hash, so editing, deleting or
    /// inserting a row with SQL breaks the chain from that row on. <see cref="Verify"/> walks the
    /// chain and reports the first broken link. The hashes prove integrity, not secrecy: anyone who
    /// can rewrite the whole table and recompute every hash could still forge it, so backups and
    /// file permissions remain the primary protection.
    /// </summary>
    public static class AuditChain
    {
        public const string VerifyAuditAction = "verify_audit_log";

        /// <summary>The canonical text that is hashed: a JSON array of the fields in a fixed order.</summary>
        public static string Canonical(AuditChainEntry e, string prevHash) => JsonSerializer.Serialize(new string?[]
        {
            e.Id.ToString(CultureInfo.InvariantCulture), e.OccurredAtUtc, e.Operator, e.Action,
            e.EntityType, e.EntityId, e.Reason, e.BeforeJson, e.AfterJson, prevHash,
        });

        /// <summary>Lower-case hex SHA-256 of <see cref="Canonical"/>.</summary>
        public static string Hash(AuditChainEntry e, string prevHash) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Canonical(e, prevHash)))).ToLowerInvariant();

        /// <summary>
        /// Walks <paramref name="entries"/> (in id order). <paramref name="highestIdEverIssued"/> is
        /// SQLite's AUTOINCREMENT counter for the table; when it is above the last id, the newest
        /// entries were deleted.
        /// </summary>
        public static AuditVerification Verify(IReadOnlyList<AuditChainEntry> entries, long highestIdEverIssued)
        {
            var prev = "";
            for (var i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                string? problem = null;
                if (string.IsNullOrEmpty(e.RowHash))
                    problem = "the entry has no hash, so it was added outside HemoIQ (for example directly with SQL).";
                else if (!string.Equals(e.PrevHash ?? "", prev, StringComparison.Ordinal))
                    problem = i == 0
                        ? "the first remaining entry was not the first one written: earlier entries were deleted."
                        : $"the entry does not follow entry {entries[i - 1].Id.ToString(CultureInfo.InvariantCulture)}: " +
                          "an entry between them was deleted or inserted, or entries were reordered.";
                else if (!string.Equals(Hash(e, prev), e.RowHash, StringComparison.Ordinal))
                    problem = "the entry was changed after it was written: its content no longer matches its hash.";
                if (problem != null)
                    return new AuditVerification(false, entries.Count, i, e.Id, problem);
                prev = e.RowHash!;
            }
            var lastId = entries.Count == 0 ? 0 : entries[^1].Id;
            if (highestIdEverIssued > lastId)
                return new AuditVerification(false, entries.Count, entries.Count, null,
                    $"the newest entries were deleted: entry ids up to {highestIdEverIssued.ToString(CultureInfo.InvariantCulture)} " +
                    $"were issued but the log ends at {lastId.ToString(CultureInfo.InvariantCulture)}.");
            return new AuditVerification(true, entries.Count, entries.Count, null, "");
        }

        /// <summary>Verifies the database's audit log: the unkeyed chain and, from where it starts, the keyed hash.</summary>
        public static AuditVerification Verify(DatabaseService db)
        {
            ArgumentNullException.ThrowIfNull(db);
            return db.RunExclusive(() =>
            {
                // The sequence first: on a shared SQL Server database another workstation may add an
                // entry between the two reads, which must not look like a deleted tail.
                var issued = db.GetAuditSequence();
                var entries = db.GetAuditChain();
                return Verify(entries, issued) with
                {
                    Keyed = VerifyKeyed(entries, db.GetAuditKeyEpochs(), db.AuditKeyMaterial),
                };
            });
        }

        /// <summary>
        /// Checks the HMAC of every entry from the first key period on. Each key period after the first
        /// must be announced by an <c>audit_key_started</c> entry (signed by the previous key) naming its
        /// fingerprint, immediately before the period starts, so a key cannot be swapped in unnoticed.
        /// </summary>
        /// <param name="keyFor">The key of a period on this workstation, or null when it is not available here.</param>
        public static KeyedAuditVerification VerifyKeyed(IReadOnlyList<AuditChainEntry> entries,
            IReadOnlyList<AuditKeyEpoch> epochs, Func<AuditKeyEpoch, byte[]?> keyFor)
        {
            ArgumentNullException.ThrowIfNull(entries);
            ArgumentNullException.ThrowIfNull(epochs);
            ArgumentNullException.ThrowIfNull(keyFor);
            if (epochs.Count == 0) return KeyedAuditVerification.NotConfigured;
            var ordered = epochs.OrderBy(e => e.FromAuditId).ThenBy(e => e.KeyId).ToList();
            var from = ordered[0].FromAuditId;
            KeyedAuditVerification Fail(long? id, string problem, int ok, int unverifiable) =>
                new(true, false, ok, unverifiable, from, id, problem, ordered.Count);

            for (var k = 1; k < ordered.Count; k++)
            {
                var announce = entries.LastOrDefault(e => e.Id < ordered[k].FromAuditId);
                if (announce == null || announce.Action != DatabaseService.AuditKeyStartedAction ||
                    announce.AfterJson == null || !announce.AfterJson.Contains(ordered[k].Fingerprint, StringComparison.Ordinal))
                    return Fail(announce?.Id, $"key period {ordered[k].Fingerprint[..12]} (from entry {ordered[k].FromAuditId.ToString(CultureInfo.InvariantCulture)}) " +
                        "was not started by HemoIQ: no audit_key_started entry announces it. A key may have been added to the database directly.", 0, 0);
            }

            int ok = 0, unverifiable = 0;
            var keys = new Dictionary<int, byte[]?>();
            foreach (var e in entries.Where(e => e.Id >= from))
            {
                var epoch = ordered.Last(p => p.FromAuditId <= e.Id);
                if (!keys.TryGetValue(epoch.KeyId, out var key)) keys[epoch.KeyId] = key = keyFor(epoch);
                if (key == null)
                {
                    unverifiable++;
                    continue;
                }
                if (string.IsNullOrEmpty(e.RowHmac))
                    return Fail(e.Id, "the entry has no keyed hash although its key is available: it was written outside HemoIQ, " +
                        "or by a workstation that does not have the audit key (check AuditKeyFile in database.json on every workstation).", ok, unverifiable);
                if (!AuditKeys.SameMac(AuditKeys.Mac(key, e.RowHash ?? ""), e.RowHmac))
                    return Fail(e.Id, "the entry's keyed hash does not match: the entry or the chain before it was changed or rebuilt " +
                        "by someone who does not hold the audit key.", ok, unverifiable);
                ok++;
            }
            if (unverifiable > 0)
                return Fail(null, $"{unverifiable.ToString(CultureInfo.InvariantCulture)} keyed entr{(unverifiable == 1 ? "y" : "ies")} could not be checked " +
                    "because the audit key is not available on this workstation (a DPAPI key from another computer, or a missing key file). " +
                    "Run the check on the workstation that holds the key.", ok, unverifiable);
            return new KeyedAuditVerification(true, true, ok, 0, from, null, "", ordered.Count);
        }

        // ── Signed chain head (#23): for anchoring outside the database ─────

        public const string ChainHeadFormat = "HemoIQ audit chain head";

        /// <summary>
        /// A small JSON document naming the newest audit entry and its chain hash, signed with HMAC under the
        /// current audit key. Printed, e-mailed to the quality unit or sent to a timestamp service, it anchors
        /// the log outside the database: a later rebuild of the chain cannot reproduce the exported hash.
        /// Holds no patient data. Audited as <c>export_audit_chain_head</c>.
        /// </summary>
        public static string ExportHead(DatabaseService db)
        {
            ArgumentNullException.ThrowIfNull(db);
            var text = db.RunExclusive(() =>
            {
                var entries = db.GetAuditChain();
                var last = entries.LastOrDefault();
                var epoch = db.GetAuditKeyEpochs().LastOrDefault(e => last != null && e.FromAuditId <= last.Id);
                var key = epoch == null ? null : db.AuditKeyMaterial(epoch);
                var head = new ChainHead
                {
                    Format = ChainHeadFormat,
                    Version = 1,
                    ExportedAtUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                    Database = db.IsSqlServer ? db.DatabaseDisplayName : System.IO.Path.GetFileName(db.DbPath),
                    Entries = entries.Count,
                    LastId = last?.Id ?? 0,
                    LastRowHash = last?.RowHash ?? "",
                    KeyFingerprint = key == null ? null : epoch!.Fingerprint,
                };
                head.Signature = key == null ? null : AuditKeys.Mac(key, head.Canonical());
                return JsonSerializer.Serialize(head, new JsonSerializerOptions { WriteIndented = true });
            });
            db.AppendAudit("export_audit_chain_head", "audit_log", null, null, afterJson: text);
            return text;
        }

        /// <summary>
        /// Checks an exported chain head against the database: the entry it names must still exist with the
        /// same chain hash, and its signature must be valid under the key it names (when that key is
        /// available here). Returns null when it matches, otherwise the problem in words.
        /// </summary>
        public static string? CheckHead(DatabaseService db, string exported)
        {
            ArgumentNullException.ThrowIfNull(db);
            ChainHead? head;
            try
            {
                head = JsonSerializer.Deserialize<ChainHead>(exported);
            }
            catch (JsonException)
            {
                return "The file is not an exported audit chain head.";
            }
            if (head == null || head.Format != ChainHeadFormat)
                return "The file is not an exported audit chain head.";
            var entry = db.GetAuditChain().FirstOrDefault(e => e.Id == head.LastId);
            var id = head.LastId.ToString(CultureInfo.InvariantCulture);
            if (head.LastId > 0 && entry == null)
                return $"Entry {id}, the newest entry when the head was exported, is no longer in the audit log.";
            if (entry != null && !string.Equals(entry.RowHash, head.LastRowHash, StringComparison.Ordinal))
                return $"Entry {id} no longer has the chain hash that was exported: the log up to that entry was changed or rebuilt.";
            if (head.Signature != null && head.KeyFingerprint != null)
            {
                var epoch = db.GetAuditKeyEpochs().FirstOrDefault(e => e.Fingerprint == head.KeyFingerprint);
                var key = epoch == null ? null : db.AuditKeyMaterial(epoch);
                if (key != null && !AuditKeys.SameMac(AuditKeys.Mac(key, head.Canonical()), head.Signature))
                    return "The exported head's signature is not valid: the file was edited after it was exported.";
            }
            return null;
        }

        /// <summary>The exported chain head document.</summary>
        public sealed class ChainHead
        {
            public string Format { get; set; } = "";
            public int Version { get; set; }
            public string ExportedAtUtc { get; set; } = "";
            public string Database { get; set; } = "";
            public int Entries { get; set; }
            public long LastId { get; set; }
            public string LastRowHash { get; set; } = "";
            public string? KeyFingerprint { get; set; }
            public string? Signature { get; set; }

            /// <summary>The signed text: every field but the signature, in a fixed order.</summary>
            public string Canonical() => JsonSerializer.Serialize(new string?[]
            {
                Format, Version.ToString(CultureInfo.InvariantCulture), ExportedAtUtc, Database,
                Entries.ToString(CultureInfo.InvariantCulture), LastId.ToString(CultureInfo.InvariantCulture), LastRowHash, KeyFingerprint,
            });
        }

        /// <summary>Records that the log was verified, with the outcome (counts and the first bad entry; no content).</summary>
        public static void Record(DatabaseService db, AuditVerification result)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(result);
            db.AppendAudit(VerifyAuditAction, "audit_log", null, null, afterJson: JsonSerializer.Serialize(new
            {
                intact = result.Intact,
                entries = result.Entries,
                verified = result.VerifiedEntries,
                firstBadId = result.FirstBadId,
                problem = result.Intact ? null : result.Problem,
                keyed = result.Keyed == null ? null : new
                {
                    configured = result.Keyed.Configured,
                    intact = result.Keyed.Intact,
                    verified = result.Keyed.Checked,
                    unverifiable = result.Keyed.Unverifiable,
                    keyedFromId = result.Keyed.KeyedFromId,
                    firstBadId = result.Keyed.FirstBadId,
                },
            }));
        }

        /// <summary>The consistency-report finding for a broken chain, or null when the chain is intact.</summary>
        public static ConsistencyFinding? Finding(AuditVerification result) => result.Intact
            ? result.Keyed is { Configured: true, Intact: false, FirstBadId: not null } keyed
                ? new ConsistencyFinding("", 0, "Audit log: keyed hash check failed", keyed.Summary,
                    "Do not rely on the audit trail from this entry until it is explained. Someone may have changed the " +
                    "database and rebuilt the unkeyed chain. Compare with a backup and record what you find.",
                    TargetTab: "Worklist")
                : null
            : new ConsistencyFinding("", 0, "Audit log: hash chain broken",
                result.Summary,
                "Do not rely on the audit trail after this point until it is explained. Compare with a backup, " +
                "find out who changed the database file outside HemoIQ, and record what you find.",
                TargetTab: "Worklist");
    }
}
