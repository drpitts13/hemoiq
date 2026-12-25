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
        public string Summary => Intact
            ? $"Audit log verified: all {Entries} entries are unchanged and in order."
            : $"Audit log check FAILED at entry {FirstBadId?.ToString(CultureInfo.InvariantCulture) ?? "(end)"}: {Problem} " +
              $"{VerifiedEntries} of {Entries} entries verified before it.";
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

        /// <summary>Verifies the database's audit log.</summary>
        public static AuditVerification Verify(DatabaseService db)
        {
            ArgumentNullException.ThrowIfNull(db);
            return db.RunExclusive(() =>
            {
                // The sequence first: on a shared SQL Server database another workstation may add an
                // entry between the two reads, which must not look like a deleted tail.
                var issued = db.GetAuditSequence();
                return Verify(db.GetAuditChain(), issued);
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
            }));
        }

        /// <summary>The consistency-report finding for a broken chain, or null when the chain is intact.</summary>
        public static ConsistencyFinding? Finding(AuditVerification result) => result.Intact
            ? null
            : new ConsistencyFinding("", 0, "Audit log: hash chain broken",
                result.Summary,
                "Do not rely on the audit trail after this point until it is explained. Compare with a backup, " +
                "find out who changed the database file outside HemoIQ, and record what you find.",
                TargetTab: "Worklist");
    }
}
