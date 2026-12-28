using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using HemoIQ.Data.Providers;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data
{
    /// <summary>Specimens: create, read, update, final call, review, cancel, delete, and the record lock.</summary>
    public partial class DatabaseService
    {
        // ── Specimens ────────────────────────────────────────────────────────

        public void AddSpecimen(string accessionNumber, string type = "serum", string? expirationDate = null, bool? isActive = null,
            string? notes = null, string? phenotype = null, string? previousAntibodies = null, string? datResult = null,
            string? createdDate = null, string? genotype = null)
        {
            EnsureCanRecord();
            var today = DateTime.Now.ToString("yyyy-MM-dd");
            var created = string.IsNullOrWhiteSpace(createdDate) ? today : createdDate.Trim();
            bool active = isActive ?? (expirationDate == null || string.Compare(expirationDate, today) >= 0);
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                INSERT INTO specimens (accession_number, type, expiration_date, created_date, is_active,
                    notes, phenotype, previous_antibodies, dat_result, genotype)
                VALUES ($acc, $type, $exp, $created, $active, $notes, $pheno, $prev, $dat, $geno)";
            cmd.Parameters.AddWithValue("$acc", accessionNumber);
            cmd.Parameters.AddWithValue("$type", type);
            cmd.Parameters.AddWithValue("$exp", (object?)expirationDate ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$created", created);
            cmd.Parameters.AddWithValue("$active", active ? 1 : 0);
            cmd.Parameters.AddWithValue("$notes", (object?)notes ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$pheno", (object?)phenotype ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$prev", (object?)previousAntibodies ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$dat", (object?)datResult ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$geno", (object?)genotype ?? DBNull.Value);
            cmd.ExecuteNonQuery();
            AppendAudit("add_specimen", "specimen", accessionNumber, null, null,
                JsonSerializer.Serialize(new { type, createdDate = created, expirationDate, isActive = active }));
        }

        public Specimen? GetSpecimen(string accessionNumber)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT * FROM specimens WHERE accession_number = $acc";
            cmd.Parameters.AddWithValue("$acc", accessionNumber);
            using var r = cmd.ExecuteReader();
            return r.Read() ? ReadSpecimen(r) : null;
        }

        public List<Specimen> GetAllSpecimens()
        {
            var list = new List<Specimen>();
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT * FROM specimens ORDER BY created_date DESC";
            using var r = new OrdinalCachingReader(cmd.ExecuteReader());
            while (r.Read()) list.Add(ReadSpecimen(r));
            return list;
        }

        /// <summary>
        /// The columns the investigation search matches, for every specimen, in no particular order (#48; the search sorts its rows). Reading only these
        /// keeps a search of 50,000 specimens within its budget; the search reads the whole record of a match only.
        /// </summary>
        public List<SpecimenSearchFields> GetSpecimenSearchFields()
        {
            var list = new List<SpecimenSearchFields>();
            using var cmd = CreateCommand();
            cmd.CommandText = @"SELECT accession_number, created_date, mrn, final_antibodies, identified_by, previous_antibodies, final_comment,
                collector, collection_location, ordering_location, ordering_provider, encounter_number
                FROM specimens";
            using var r = cmd.ExecuteReader();
            string? S(int i) => r.IsDBNull(i) ? null : r.GetString(i);
            while (r.Read())
                list.Add(new SpecimenSearchFields(r.GetString(0), r.GetString(1), S(2), S(3), S(4), S(5), S(6), S(7), S(8), S(9), S(10), S(11)));
            return list;
        }

        public List<Specimen> GetActiveSpecimens()
        {
            var list = new List<Specimen>();
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT * FROM specimens WHERE is_active = 1 ORDER BY created_date DESC";
            using var r = new OrdinalCachingReader(cmd.ExecuteReader());
            while (r.Read()) list.Add(ReadSpecimen(r));
            return list;
        }

        public void UpdateSpecimen(string accessionNumber, string type, string? expirationDate, bool isActive = true,
            string? notes = null, string? phenotype = null, string? previousAntibodies = null, string? datResult = null,
            string? genotype = null)
        {
            EnsureCanRecord();
            var before = GetSpecimen(accessionNumber)
                         ?? throw new ArgumentException($"Specimen {accessionNumber} not found.");
            var changed = new Dictionary<string, (object? before, object? after)>();
            void Diff(string field, object? b, object? a)
            {
                if (!Equals(b, a)) changed[field] = (b, a);
            }
            Diff("type", before.Type, type);
            Diff("expirationDate", before.ExpirationDate, expirationDate);
            Diff("isActive", before.IsActive, isActive);
            Diff("notes", before.Notes, notes);
            Diff("phenotype", before.Phenotype, phenotype);
            Diff("previousAntibodies", before.PreviousAntibodies, previousAntibodies);
            Diff("datResult", before.DatResult, datResult);
            Diff("genotype", before.Genotype, genotype);
            if (changed.Count == 0) return;
            EnsureSpecimenUnlocked(accessionNumber);

            using var cmd = CreateCommand();
            cmd.CommandText = @"
                UPDATE specimens SET type = $type, expiration_date = $exp, is_active = $active,
                    notes = $notes, phenotype = $pheno, previous_antibodies = $prev, dat_result = $dat,
                    genotype = $geno
                WHERE accession_number = $acc";
            cmd.Parameters.AddWithValue("$type", type);
            cmd.Parameters.AddWithValue("$exp", (object?)expirationDate ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$active", isActive ? 1 : 0);
            cmd.Parameters.AddWithValue("$notes", (object?)notes ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$pheno", (object?)phenotype ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$prev", (object?)previousAntibodies ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$dat", (object?)datResult ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$geno", (object?)genotype ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$acc", accessionNumber);
            cmd.ExecuteNonQuery();
            AppendAudit("update_specimen", "specimen", accessionNumber, null,
                JsonSerializer.Serialize(changed.ToDictionary(c => c.Key, c => c.Value.before)),
                JsonSerializer.Serialize(changed.ToDictionary(c => c.Key, c => c.Value.after)));
        }

        /// <summary>
        /// Records which products were transfused and how many units. Kept only while the status is
        /// Transfused. Audited (<c>update_transfusion_products</c>); locked after a confirmed identification.
        /// </summary>
        public void UpdateSpecimenTransfusionProducts(string accessionNumber, IEnumerable<string>? products, int? units)
        {
            EnsureCanRecord();
            var before = GetSpecimen(accessionNumber)
                         ?? throw new ArgumentException($"Specimen {accessionNumber} not found.");
            var transfused = TransfusionStatus.Normalize(before.TransfusionStatus) == TransfusionStatus.Transfused;
            if (units is < 1 or > 999)
                throw new ArgumentException("Units transfused must be between 1 and 999.");
            var codes = transfused ? Models.TransfusionProducts.Format(products) : null;
            var count = transfused ? units : null;
            if (before.TransfusionProducts == codes && before.TransfusionUnits == count) return;
            EnsureSpecimenUnlocked(accessionNumber);
            using var cmd = CreateCommand();
            cmd.CommandText = "UPDATE specimens SET transfusion_products = $p, transfusion_units = $u WHERE accession_number = $acc";
            cmd.Parameters.AddWithValue("$p", (object?)codes ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$u", (object?)count ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$acc", accessionNumber);
            cmd.ExecuteNonQuery();
            AppendAudit("update_transfusion_products", "specimen", accessionNumber, null,
                JsonSerializer.Serialize(new { products = before.TransfusionProducts, units = before.TransfusionUnits }),
                JsonSerializer.Serialize(new { products = codes, units = count }));
        }

        /// <summary>
        /// Records structured transfusion history. Audited with before and
        /// after values because it changes how patient typing is interpreted.
        /// </summary>
        public void UpdateSpecimenTransfusion(string accessionNumber, string? status, string? lastTransfusionDate)
        {
            EnsureCanRecord();
            var code = TransfusionStatus.Normalize(status);
            string? date = null;
            if (code == TransfusionStatus.Transfused && !string.IsNullOrWhiteSpace(lastTransfusionDate))
            {
                if (!DateTime.TryParse(lastTransfusionDate.Trim(), System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var d))
                    throw new ArgumentException($"Last transfusion date '{lastTransfusionDate}' is not a valid date.");
                if (d.Date > DateTime.Today)
                    throw new ArgumentException("Last transfusion date cannot be in the future.");
                date = d.ToString("yyyy-MM-dd");
            }

            var before = GetSpecimen(accessionNumber)
                         ?? throw new ArgumentException($"Specimen {accessionNumber} not found.");
            if (before.TransfusionStatus == code && before.LastTransfusionDate == date) return;
            EnsureSpecimenUnlocked(accessionNumber);

            using var cmd = CreateCommand();
            cmd.CommandText = @"
                UPDATE specimens SET transfusion_status = $status, last_transfusion_date = $date
                WHERE accession_number = $acc";
            cmd.Parameters.AddWithValue("$status", code);
            cmd.Parameters.AddWithValue("$date", (object?)date ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$acc", accessionNumber);
            cmd.ExecuteNonQuery();
            AppendAudit("update_transfusion", "specimen", accessionNumber, null,
                JsonSerializer.Serialize(new { status = before.TransfusionStatus, lastTransfusionDate = before.LastTransfusionDate }),
                JsonSerializer.Serialize(new { status = code, lastTransfusionDate = date }));
        }

        /// <summary>
        /// Records monospecific IgG and C3 DAT results. NT or blank clears a
        /// value. Audited with before and after values.
        /// </summary>
        public void UpdateSpecimenDatSplit(string accessionNumber, string? igg, string? c3)
        {
            EnsureCanRecord();
            static string? Clean(string? v, string name)
            {
                if (string.IsNullOrWhiteSpace(v) || v.Trim().Equals("NT", StringComparison.OrdinalIgnoreCase))
                    return null;
                var match = AntigenConstants.DatResults.FirstOrDefault(
                    d => string.Equals(d, v.Trim(), StringComparison.OrdinalIgnoreCase));
                return match ?? throw new ArgumentException($"DAT {name} value '{v}' is not a recognized grade.");
            }
            var newIgg = Clean(igg, "IgG");
            var newC3 = Clean(c3, "C3");

            var before = GetSpecimen(accessionNumber)
                         ?? throw new ArgumentException($"Specimen {accessionNumber} not found.");
            if (before.DatIgg == newIgg && before.DatC3 == newC3) return;
            EnsureSpecimenUnlocked(accessionNumber);

            using var cmd = CreateCommand();
            cmd.CommandText = "UPDATE specimens SET dat_igg = $igg, dat_c3 = $c3 WHERE accession_number = $acc";
            cmd.Parameters.AddWithValue("$igg", (object?)newIgg ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$c3", (object?)newC3 ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$acc", accessionNumber);
            cmd.ExecuteNonQuery();
            AppendAudit("update_dat", "specimen", accessionNumber, null,
                JsonSerializer.Serialize(new { igg = before.DatIgg, c3 = before.DatC3 }),
                JsonSerializer.Serialize(new { igg = newIgg, c3 = newC3 }));
        }

        /// <summary>Records the specimen's visual hemolysis. Audited; locked after a confirmed identification.</summary>
        public void UpdateSpecimenHemolysis(string accessionNumber, string? hemolysis)
        {
            EnsureCanRecord();
            var level = Services.SpecimenHemolysis.Normalize(hemolysis);
            var before = GetSpecimen(accessionNumber)
                         ?? throw new ArgumentException($"Specimen {accessionNumber} not found.");
            if (before.Hemolysis == level) return;
            EnsureSpecimenUnlocked(accessionNumber);
            using var cmd = CreateCommand();
            cmd.CommandText = "UPDATE specimens SET hemolysis = $h WHERE accession_number = $acc";
            cmd.Parameters.AddWithValue("$h", level.Length == 0 ? DBNull.Value : level);
            cmd.Parameters.AddWithValue("$acc", accessionNumber);
            cmd.ExecuteNonQuery();
            AppendAudit("update_hemolysis", "specimen", accessionNumber, null,
                JsonSerializer.Serialize(new { hemolysis = before.Hemolysis }),
                JsonSerializer.Serialize(new { hemolysis = level }));
        }

        /// <summary>Eluate specimens linked to <paramref name="sourceAccession"/>, oldest first.</summary>
        public List<Specimen> GetEluatesFor(string sourceAccession)
        {
            var list = new List<Specimen>();
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT * FROM specimens WHERE source_accession = $src ORDER BY created_date, accession_number";
            cmd.Parameters.AddWithValue("$src", sourceAccession);
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(ReadSpecimen(r));
            return list;
        }

        /// <summary>
        /// Links an eluate specimen to the specimen whose red cells were eluted, or clears
        /// the link with null. Only eluate specimens may be linked; the source must exist,
        /// must not be the eluate itself, and must not be another eluate. Audited.
        /// </summary>
        public void SetEluateSource(string eluateAccession, string? sourceAccession)
        {
            EnsureCanRecord();
            var eluate = GetSpecimen(eluateAccession)
                         ?? throw new ArgumentException($"Specimen {eluateAccession} not found.");
            var src = string.IsNullOrWhiteSpace(sourceAccession) ? null : sourceAccession.Trim();
            if (src != null)
            {
                if (!eluate.IsEluate)
                    throw new ArgumentException("Only an eluate specimen can be linked to a source specimen.");
                if (string.Equals(src, eluateAccession, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("An eluate cannot be its own source.");
                var source = GetSpecimen(src)
                             ?? throw new ArgumentException($"Source specimen {src} not found.");
                if (source.IsEluate)
                    throw new ArgumentException("The source must be the patient's serum or plasma specimen, not another eluate.");
                src = source.AccessionNumber;
            }
            if (eluate.SourceAccession == src) return;
            EnsureSpecimenUnlocked(eluateAccession);

            using var cmd = CreateCommand();
            cmd.CommandText = "UPDATE specimens SET source_accession = $src WHERE accession_number = $acc";
            cmd.Parameters.AddWithValue("$src", (object?)src ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$acc", eluateAccession);
            cmd.ExecuteNonQuery();
            AppendAudit("link_eluate", "specimen", eluateAccession, null,
                JsonSerializer.Serialize(new { source = eluate.SourceAccession }),
                JsonSerializer.Serialize(new { source = src }));
        }

        /// <summary>
        /// Records collection and receipt date-times. Neither may be in the future and
        /// receipt may not precede collection. Blank clears a value. Audited; locked
        /// after a final call.
        /// </summary>
        public const int OriginMaxLength = 128;

        /// <summary>
        /// Records who collected the specimen, where, and who ordered it from where.
        /// Values are trimmed with inner whitespace collapsed; blank clears a value; each
        /// is at most 128 characters. Audited; locked after a final call.
        /// </summary>
        public void UpdateSpecimenOrigin(string accessionNumber, string? collector, string? collectionLocation,
            string? orderingLocation, string? orderingProvider)
        {
            EnsureCanRecord();
            static string? Clean(string? v, string label)
            {
                var t = string.IsNullOrWhiteSpace(v) ? null : System.Text.RegularExpressions.Regex.Replace(v.Trim(), @"\s+", " ");
                if (t != null && t.Length > OriginMaxLength)
                    throw new ArgumentException($"{label} is longer than {OriginMaxLength} characters.");
                return t;
            }
            var c = Clean(collector, "Collector");
            var cl = Clean(collectionLocation, "Collection location");
            var ol = Clean(orderingLocation, "Ordering location");
            var op = Clean(orderingProvider, "Ordering provider");
            var before = GetSpecimen(accessionNumber)
                         ?? throw new ArgumentException($"Specimen {accessionNumber} not found.");
            if (before.Collector == c && before.CollectionLocation == cl &&
                before.OrderingLocation == ol && before.OrderingProvider == op) return;
            EnsureSpecimenUnlocked(accessionNumber);

            using var cmd = CreateCommand();
            cmd.CommandText = @"UPDATE specimens SET collector = $c, collection_location = $cl,
                ordering_location = $ol, ordering_provider = $op WHERE accession_number = $acc";
            cmd.Parameters.AddWithValue("$c", (object?)c ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$cl", (object?)cl ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ol", (object?)ol ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$op", (object?)op ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$acc", accessionNumber);
            cmd.ExecuteNonQuery();
            AppendAudit("update_origin", "specimen", accessionNumber, null,
                JsonSerializer.Serialize(new { collector = before.Collector, collectionLocation = before.CollectionLocation,
                    orderingLocation = before.OrderingLocation, orderingProvider = before.OrderingProvider }),
                JsonSerializer.Serialize(new { collector = c, collectionLocation = cl, orderingLocation = ol, orderingProvider = op }));
        }

        public const int EncounterMaxLength = 64;

        /// <summary>
        /// Records the encounter or account number the specimen was drawn under. Trimmed,
        /// inner whitespace removed; blank clears it; at most 64 characters. Audited as
        /// update_encounter; locked after a final call.
        /// </summary>
        public void UpdateSpecimenEncounter(string accessionNumber, string? encounter)
        {
            EnsureCanRecord();
            var value = NormalizeEncounter(encounter);
            var before = GetSpecimen(accessionNumber)
                         ?? throw new ArgumentException($"Specimen {accessionNumber} not found.");
            if (before.EncounterNumber == value) return;
            EnsureSpecimenUnlocked(accessionNumber);

            using var cmd = CreateCommand();
            cmd.CommandText = "UPDATE specimens SET encounter_number = $e WHERE accession_number = $acc";
            cmd.Parameters.AddWithValue("$e", (object?)value ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$acc", accessionNumber);
            cmd.ExecuteNonQuery();
            AppendAudit("update_encounter", "specimen", accessionNumber, null,
                JsonSerializer.Serialize(new { encounter = before.EncounterNumber }),
                JsonSerializer.Serialize(new { encounter = value }));
        }

        public static string? NormalizeEncounter(string? encounter)
        {
            if (string.IsNullOrWhiteSpace(encounter)) return null;
            var t = System.Text.RegularExpressions.Regex.Replace(encounter, @"\s+", "");
            if (t.Length > EncounterMaxLength)
                throw new ArgumentException($"Encounter / account number is longer than {EncounterMaxLength} characters.");
            return t;
        }

        /// <summary>
        /// Other specimens recorded under the same encounter number (ignoring case),
        /// oldest first. Used to catch an encounter shared across different MRNs.
        /// </summary>
        public List<Specimen> GetSpecimensByEncounter(string encounter)
        {
            var list = new List<Specimen>();
            var value = NormalizeEncounter(encounter);
            if (value == null) return list;
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT * FROM specimens WHERE encounter_number = $e COLLATE NOCASE ORDER BY created_date, accession_number";
            cmd.Parameters.AddWithValue("$e", value);
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(ReadSpecimen(r));
            return list;
        }

        public void UpdateSpecimenCollection(string accessionNumber, string? collectedAt, string? receivedAt)
        {
            EnsureCanRecord();
            var now = DateTime.Now;
            var collected = Services.SpecimenDating.Normalize(collectedAt, "Collection time", now);
            var received = Services.SpecimenDating.Normalize(receivedAt, "Received time", now);
            if (collected != null && received != null && string.CompareOrdinal(received, collected) < 0)
                throw new ArgumentException("Received time cannot be before collection time.");
            var before = GetSpecimen(accessionNumber)
                         ?? throw new ArgumentException($"Specimen {accessionNumber} not found.");
            if (before.CollectedAt == collected && before.ReceivedAt == received) return;
            EnsureSpecimenUnlocked(accessionNumber);

            using var cmd = CreateCommand();
            cmd.CommandText = "UPDATE specimens SET collected_at = $c, received_at = $r WHERE accession_number = $acc";
            cmd.Parameters.AddWithValue("$c", (object?)collected ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$r", (object?)received ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$acc", accessionNumber);
            cmd.ExecuteNonQuery();
            AppendAudit("update_collection", "specimen", accessionNumber, null,
                JsonSerializer.Serialize(new { collectedAt = before.CollectedAt, receivedAt = before.ReceivedAt }),
                JsonSerializer.Serialize(new { collectedAt = collected, receivedAt = received }));
        }

        /// <summary>
        /// Records pregnancy context and Rh immune globulin. A recent pregnancy requires an
        /// end date; other statuses drop it. Dates may not be in the future. Audited; locked
        /// after a final call.
        /// </summary>
        public void UpdateSpecimenPregnancy(string accessionNumber, string? status, string? endDate, string? rhigDate)
        {
            EnsureCanRecord();
            static string? Day(string? text, string label)
            {
                if (string.IsNullOrWhiteSpace(text)) return null;
                if (!DateTime.TryParse(text.Trim(), System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var d))
                    throw new ArgumentException($"{label} '{text}' is not a valid date.");
                if (d.Date > DateTime.Today) throw new ArgumentException($"{label} cannot be in the future.");
                return d.ToString("yyyy-MM-dd");
            }
            var code = PregnancyStatus.Normalize(status);
            var end = code == PregnancyStatus.Recent ? Day(endDate, "Pregnancy end date") : null;
            if (code == PregnancyStatus.Recent && end == null)
                throw new ArgumentException("Enter the date the recent pregnancy ended.");
            var rhig = Day(rhigDate, "RhIG date");

            var before = GetSpecimen(accessionNumber)
                         ?? throw new ArgumentException($"Specimen {accessionNumber} not found.");
            if (before.PregnancyStatus == code && before.PregnancyEndDate == end && before.RhigDate == rhig) return;
            EnsureSpecimenUnlocked(accessionNumber);

            using var cmd = CreateCommand();
            cmd.CommandText = @"UPDATE specimens SET pregnancy_status = $s, pregnancy_end_date = $e, rhig_date = $r
                WHERE accession_number = $acc";
            cmd.Parameters.AddWithValue("$s", code);
            cmd.Parameters.AddWithValue("$e", (object?)end ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$r", (object?)rhig ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$acc", accessionNumber);
            cmd.ExecuteNonQuery();
            AppendAudit("update_pregnancy", "specimen", accessionNumber, null,
                JsonSerializer.Serialize(new { status = before.PregnancyStatus, endDate = before.PregnancyEndDate, rhigDate = before.RhigDate }),
                JsonSerializer.Serialize(new { status = code, endDate = end, rhigDate = rhig }));
        }

        public List<Specimen> GetSpecimensByMrn(string mrn)
        {
            var list = new List<Specimen>();
            var key = Services.PatientHistory.NormalizeMrn(mrn);
            if (key == null) return list;
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT * FROM specimens WHERE mrn = $mrn ORDER BY created_date DESC";
            cmd.Parameters.AddWithValue("$mrn", key);
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(ReadSpecimen(r));
            return list;
        }

        /// <summary>
        /// Sets the MRN that links this specimen to the patient's other
        /// specimens. Audited because it changes which history analysis uses.
        /// </summary>
        public void UpdateSpecimenMrn(string accessionNumber, string? mrn)
        {
            EnsureCanRecord();
            var key = Services.PatientHistory.NormalizeMrn(mrn);
            if (key != null && key.Length > 64)
                throw new ArgumentException("MRN cannot be longer than 64 characters.");
            var before = GetSpecimen(accessionNumber)
                         ?? throw new ArgumentException($"Specimen {accessionNumber} not found.");
            if (before.Mrn == key) return;
            EnsureSpecimenUnlocked(accessionNumber);

            using var cmd = CreateCommand();
            cmd.CommandText = "UPDATE specimens SET mrn = $mrn WHERE accession_number = $acc";
            cmd.Parameters.AddWithValue("$mrn", (object?)key ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$acc", accessionNumber);
            cmd.ExecuteNonQuery();
            AppendAudit("update_mrn", "specimen", accessionNumber, null,
                JsonSerializer.Serialize(new { mrn = before.Mrn }),
                JsonSerializer.Serialize(new { mrn = key }));
        }

        public void SetSpecimenActive(string accessionNumber, bool active)
        {
            EnsureCanRecord();
            var before = GetSpecimen(accessionNumber);
            if (before == null || before.IsActive == active) return;
            AppendAudit("set_specimen_active", "specimen", accessionNumber, null,
                JsonSerializer.Serialize(new { isActive = before.IsActive }),
                JsonSerializer.Serialize(new { isActive = active }));
            using var cmd = CreateCommand();
            cmd.CommandText = "UPDATE specimens SET is_active = $active WHERE accession_number = $acc";
            cmd.Parameters.AddWithValue("$active", active ? 1 : 0);
            cmd.Parameters.AddWithValue("$acc", accessionNumber);
            cmd.ExecuteNonQuery();
        }

        public void SetSpecimenFinalCall(string accessionNumber,
            string? antibodies, string? comment, string? identifiedBy,
            DateTime? identifiedAt = null, IReadOnlyList<string>? overrides = null, long? expectedRowVersion = null)
        {
            EnsureCanRecord();
            if (antibodies != null && GetSpecimen(accessionNumber)?.IsCancelled == true)
                throw new RecordLockedException(accessionNumber, cancelled: true);
            // One unit: the identification, its audit entry and its signature (#25) are saved together or
            // not at all. Round 2 #16: when the lab requires it, a second technologist must have verified the
            // current grid; checked inside the transaction (under the write lock on SQL Server), before
            // anything is written, so no signature is ever recorded for a refused confirmation.
            RunInTransaction(() =>
            {
                if (antibodies != null)
                    Services.GridReviewService.EnsureVerifiedForConfirmation(this, accessionNumber, Settings.Current);
                SetSpecimenFinalCallCore(accessionNumber, antibodies, comment, identifiedBy,
                    identifiedAt, overrides, expectedRowVersion);
            });
        }

        private void SetSpecimenFinalCallCore(string accessionNumber,
            string? antibodies, string? comment, string? identifiedBy,
            DateTime? identifiedAt, IReadOnlyList<string>? overrides, long? expectedRowVersion)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                UPDATE specimens SET
                    final_antibodies = $ab,
                    final_comment = $comment,
                    identified_by = $by,
                    identified_at = $at,
                    reviewed_by = NULL,
                    reviewed_at = NULL
                WHERE accession_number = $acc" + (expectedRowVersion is long ? " AND row_version = $rv" : "");
            if (expectedRowVersion is long rv)
                cmd.Parameters.AddWithValue("$rv", rv);
            cmd.Parameters.AddWithValue("$ab", (object?)antibodies ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$comment", (object?)comment ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$by", (object?)identifiedBy ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$at", antibodies == null
                ? DBNull.Value
                : (identifiedAt ?? DateTime.Now).ToString("yyyy-MM-dd HH:mm"));
            cmd.Parameters.AddWithValue("$acc", accessionNumber);
            if (cmd.ExecuteNonQuery() == 0 && expectedRowVersion is long)
                throw SpecimenChangedConflict(accessionNumber);
            // A new or cleared identification withdraws the signatures on the one before it (#25).
            WithdrawSignatures(accessionNumber, antibodies == null ? "Identification cleared" : "Identification confirmed again");
            if (antibodies != null)
            {
                // Warnings confirmed past are part of the confirmation record (one entry, written together).
                var overridden = overrides?.Where(o => !string.IsNullOrWhiteSpace(o)).ToList();
                AppendAudit("confirm_final_call", "specimen", accessionNumber,
                    overridden is { Count: > 0 } ? $"Confirmed past {overridden.Count} warning(s)" : null,
                    afterJson: overridden is { Count: > 0 }
                        ? JsonSerializer.Serialize(new { antibodies, comment, identifiedBy, overrides = overridden })
                        : JsonSerializer.Serialize(new { antibodies, comment, identifiedBy }));
                RecordSignature(accessionNumber, ElectronicSignature.IdentifiedBy, identifiedBy, antibodies);
                OnFinalIdentificationChanged(new FinalIdentificationChangedEventArgs(accessionNumber, cleared: false));
            }
        }

        /// <summary>
        /// Records a supervisor review of the confirmed identification. The
        /// reviewer must differ from the person who confirmed it. Allowed on a
        /// locked specimen because it signs off the locked record without
        /// changing it. Audited.
        /// </summary>
        public void SetSpecimenSupervisorReview(string accessionNumber, string reviewer, string? comment = null)
        {
            Services.AccessControl.Demand(this, Services.Permission.SupervisorReview);
            var initials = LabSettings.NormalizeInitials(reviewer);
            if (string.IsNullOrEmpty(initials))
                throw new ArgumentException("Reviewer initials are required.", nameof(reviewer));
            if (Services.AccessControl.CurrentUser(this) is AppUser me &&
                !string.Equals(me.Initials, initials, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    $"Enter your own initials ({me.Initials}); the review is recorded under the signed-in user.");
            var s = GetSpecimen(accessionNumber)
                    ?? throw new ArgumentException($"Specimen {accessionNumber} not found.");
            if (!s.HasFinalCall)
                throw new InvalidOperationException("There is no confirmed identification to review.");
            if (s.IsReviewed)
                throw new InvalidOperationException($"Already reviewed by {s.ReviewedBy} on {s.ReviewedAt}.");
            if (string.Equals(initials, LabSettings.NormalizeInitials(s.IdentifiedBy), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    "The supervisor review must be recorded by someone other than the person who confirmed the identification.");

            var at = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            // One unit: the review, its audit entry and its signature (#25) are saved together or not at all.
            RunInTransaction(() =>
            {
                using (var cmd = CreateCommand())
                {
                    cmd.CommandText = "UPDATE specimens SET reviewed_by = $by, reviewed_at = $at WHERE accession_number = $acc";
                    cmd.Parameters.AddWithValue("$by", initials);
                    cmd.Parameters.AddWithValue("$at", at);
                    cmd.Parameters.AddWithValue("$acc", accessionNumber);
                    cmd.ExecuteNonQuery();
                }
                AppendAudit("supervisor_review", "specimen", accessionNumber,
                    string.IsNullOrWhiteSpace(comment) ? null : comment.Trim(),
                    afterJson: JsonSerializer.Serialize(new
                    {
                        reviewedBy = initials,
                        reviewedAt = at,
                        finalAntibodies = s.FinalAntibodies,
                        identifiedBy = s.IdentifiedBy,
                    }));
                RecordSignature(accessionNumber, ElectronicSignature.ReviewedBy, initials, s.FinalAntibodies);
            });
        }

        /// <summary>
        /// Cancels an investigation (e.g. mislabeled or unacceptable specimen, cancelled order).
        /// Requires a reason and no confirmed identification. The record is kept, locked, and
        /// removed from work queues. Audited.
        /// </summary>
        public void CancelInvestigation(string accessionNumber, string reason)
        {
            EnsureCanRecord();
            if (string.IsNullOrWhiteSpace(reason))
                throw new ArgumentException("A reason is required to cancel an investigation.", nameof(reason));
            var s = GetSpecimen(accessionNumber)
                    ?? throw new ArgumentException($"Specimen {accessionNumber} not found.");
            if (s.IsCancelled)
                throw new InvalidOperationException($"{accessionNumber} is already cancelled.");
            if (s.HasFinalCall)
                throw new InvalidOperationException(
                    "Clear the confirmed identification with a reason before cancelling the investigation.");
            var at = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            using var cmd = CreateCommand();
            cmd.CommandText = "UPDATE specimens SET cancelled_at = $at, cancel_reason = $r WHERE accession_number = $acc";
            cmd.Parameters.AddWithValue("$at", at);
            cmd.Parameters.AddWithValue("$r", reason.Trim());
            cmd.Parameters.AddWithValue("$acc", accessionNumber);
            cmd.ExecuteNonQuery();
            AppendAudit("cancel_investigation", "specimen", accessionNumber, reason.Trim(),
                afterJson: JsonSerializer.Serialize(new { cancelledAt = at }));
        }

        /// <summary>Reinstates a cancelled investigation. Requires a reason. Audited.</summary>
        public void ReinstateInvestigation(string accessionNumber, string reason)
        {
            if (string.IsNullOrWhiteSpace(reason))
                throw new ArgumentException("A reason is required to reinstate an investigation.", nameof(reason));
            Services.AccessControl.Demand(this, Services.Permission.ReinstateInvestigation);
            var s = GetSpecimen(accessionNumber)
                    ?? throw new ArgumentException($"Specimen {accessionNumber} not found.");
            if (!s.IsCancelled)
                throw new InvalidOperationException($"{accessionNumber} is not cancelled.");
            using var cmd = CreateCommand();
            cmd.CommandText = "UPDATE specimens SET cancelled_at = NULL, cancel_reason = NULL WHERE accession_number = $acc";
            cmd.Parameters.AddWithValue("$acc", accessionNumber);
            cmd.ExecuteNonQuery();
            AppendAudit("reinstate_investigation", "specimen", accessionNumber, reason.Trim(),
                beforeJson: JsonSerializer.Serialize(new { s.CancelledAt, s.CancelReason }));
        }

        public void ClearSpecimenFinalCall(string accessionNumber, string reason)
        {
            if (string.IsNullOrWhiteSpace(reason))
                throw new ArgumentException("A reason is required to clear a confirmed identification.", nameof(reason));
            Services.AccessControl.Demand(this, Services.Permission.ClearIdentification);

            var before = GetSpecimen(accessionNumber);
            SetSpecimenFinalCall(accessionNumber, null, null, null);
            AppendAudit("clear_final_call", "specimen", accessionNumber, reason.Trim(),
                beforeJson: before == null ? null : JsonSerializer.Serialize(new
                {
                    before.FinalAntibodies,
                    before.FinalComment,
                    before.IdentifiedBy,
                    before.IdentifiedAt
                }));
            if (before?.HasFinalCall == true)
                OnFinalIdentificationChanged(new FinalIdentificationChangedEventArgs(accessionNumber, cleared: true,
                    reason.Trim(), before.FinalAntibodies, before.IdentifiedBy));
        }

        /// <summary>
        /// Deletes a specimen and, by cascade, its panel links, runs, reactions and
        /// analysis. Refused when the specimen has a confirmed identification (cancel the
        /// investigation or clear the identification first) or when eluates name it as
        /// their source. Audited with what was removed. Missing accessions are ignored.
        /// </summary>
        public void DeleteSpecimen(string accessionNumber)
        {
            EnsureCanRecord();
            var s = GetSpecimen(accessionNumber);
            if (s == null) return;
            if (s.HasFinalCall)
                throw new InvalidOperationException(
                    $"Specimen {accessionNumber} has a confirmed identification ({s.FinalAntibodies}) and cannot be deleted. " +
                    "Cancel the investigation instead, or have a supervisor clear the identification first.");
            var eluates = GetEluatesFor(accessionNumber);
            if (eluates.Count > 0)
                throw new InvalidOperationException(
                    $"Specimen {accessionNumber} is the source of eluate(s) {string.Join(", ", eluates.Select(e => e.AccessionNumber))}. " +
                    "Remove those links before deleting it.");

            int reactionRows;
            using (var count = CreateCommand())
            {
                count.CommandText = @"
                    SELECT COUNT(*) FROM reactions r JOIN panel_runs pr ON pr.run_id = r.run_id
                    WHERE pr.specimen_id = $acc";
                count.Parameters.AddWithValue("$acc", accessionNumber);
                reactionRows = Convert.ToInt32(count.ExecuteScalar());
            }
            var panels = GetSpecimenPanels(accessionNumber).Select(p => p.PanelId).ToList();

            RunInTransaction(() =>
            {
                using var cmd = CreateCommand();
                cmd.CommandText = "DELETE FROM specimens WHERE accession_number = $acc";
                cmd.Parameters.AddWithValue("$acc", accessionNumber);
                cmd.ExecuteNonQuery();
                AppendAudit("delete_specimen", "specimen", accessionNumber, null,
                    JsonSerializer.Serialize(new
                    {
                        mrn = s.Mrn, type = s.Type, createdDate = s.CreatedDate,
                        linkedPanels = panels, reactionRows, cancelled = s.IsCancelled,
                    }),
                    null);
            });
        }

        public bool IsSpecimenLocked(string specimenId)
        {
            var specimen = GetSpecimen(specimenId);
            return specimen?.HasFinalCall == true || specimen?.IsCancelled == true;
        }

        public void EnsureSpecimenUnlocked(string specimenId)
        {
            var specimen = GetSpecimen(specimenId);
            if (specimen?.IsCancelled == true)
                throw new RecordLockedException(specimenId, cancelled: true);
            if (specimen?.HasFinalCall == true)
                throw new RecordLockedException(specimenId);
        }
    }
}
