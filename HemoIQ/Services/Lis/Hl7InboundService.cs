using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HemoIQ.Data;
using HemoIQ.Data.Repositories;
using HemoIQ.Models;

namespace HemoIQ.Services.Lis
{
    /// <summary>A message HemoIQ refuses (AE): the reason goes into the ACK and the log.</summary>
    public sealed class Hl7InboundRefusal : Exception
    {
        public Hl7InboundRefusal(string message, string code = Hl7AckBuilder.ApplicationError) : base(message) => ErrorCode = code;
        public string ErrorCode { get; }
    }

    /// <summary>The outcome of one inbound message.</summary>
    public sealed record Hl7InboundResult(
        string File, string? ControlId, string? MessageType, string AckCode,
        string? Accession, IReadOnlyList<string> Changes, string? Error)
    {
        public bool Accepted => AckCode == "AA";
    }

    /// <summary>One row of the inbound message log (from the audit trail).</summary>
    public sealed record Hl7InboundLogEntry(string At, string Operator, string Outcome, string? MessageType,
        string? ControlId, string? File, string? Accession, string? Changes, string? Error);

    /// <summary>
    /// HL7 v2 inbound (#26): reads ADT^A01/A04/A08 (patient admitted, registered, updated) and
    /// ORM^O01 or OML^O21 (blood bank orders) from a folder the interface engine writes to. File drop
    /// only; HemoIQ opens no network port. Each message creates or updates the patient and, for an
    /// order, the specimen, through the same validated, permission-checked and audited database
    /// methods the Specimen and Patient dialogs use, all in one transaction: a refused value applies
    /// nothing. A specimen with a confirmed identification is never changed, and an order whose MRN
    /// differs from the specimen's is refused. Each file gets an ACK (AA, AE or AR) in the ack
    /// subfolder and is moved to processed or error. Every message is audited by control id, type
    /// and file name; the log in Tools &gt; LIS message log reads those entries.
    /// Never in the training workspace.
    /// </summary>
    public sealed class Hl7InboundService
    {
        public const string AcceptedAction = "lis_inbound_accepted";
        public const string RefusedAction = "lis_inbound_refused";
        public const string ProcessedFolder = "processed";
        public const string ErrorFolder = "error";
        public const string AckFolder = "ack";
        public const int MaxAccessionLength = 40;
        public const long MaxFileBytes = 1_000_000;

        private static readonly Regex AccessionPattern = new(@"^[A-Za-z0-9][A-Za-z0-9._/\-]*$", RegexOptions.CultureInvariant);
        private static readonly string[] MessageExtensions = { ".hl7", ".txt", ".msg" };

        private readonly DatabaseService _db;
        private readonly ISettingsProvider _settings;
        private readonly Func<DateTime> _clock;
        private readonly bool _isTraining;
        private int _sequence;

        public Hl7InboundService(DatabaseService db, ISettingsProvider settings, Func<DateTime>? clock = null)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _clock = clock ?? (() => DateTime.Now);
            _isTraining = db.IsTrainingDatabase;
        }

        /// <summary>True when an inbound folder is set, never in the training workspace.</summary>
        public bool IsEnabled => !_isTraining && !string.IsNullOrWhiteSpace(_settings.Current.LisInboundFolder);

        /// <summary>The messages waiting in the inbound folder (oldest first).</summary>
        public IReadOnlyList<string> PendingFiles()
        {
            var folder = _settings.Current.LisInboundFolder.Trim();
            if (folder.Length == 0 || !Directory.Exists(folder)) return Array.Empty<string>();
            return new DirectoryInfo(folder).GetFiles()
                .Where(f => MessageExtensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase))
                .OrderBy(f => f.LastWriteTimeUtc).ThenBy(f => f.Name, StringComparer.Ordinal)
                .Select(f => f.FullName)
                .ToList();
        }

        /// <summary>
        /// Processes every waiting message. Needs Record results: nothing is read when the signed-in
        /// user may not record. A file another workstation has already claimed is skipped.
        /// </summary>
        public IReadOnlyList<Hl7InboundResult> ProcessPending()
        {
            if (!IsEnabled) return Array.Empty<Hl7InboundResult>();
            AccessControl.Demand(_db, Permission.RecordResults);
            var folder = _settings.Current.LisInboundFolder.Trim();
            var results = new List<Hl7InboundResult>();
            foreach (var path in PendingFiles())
            {
                // Claim the file by renaming it, so two workstations watching one folder never both apply it.
                var claimed = path + ".working";
                try { File.Move(path, claimed); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }

                var name = Path.GetFileName(path);
                Hl7InboundResult result;
                string? ack;
                try
                {
                    var info = new FileInfo(claimed);
                    if (info.Length > MaxFileBytes)
                        (result, ack) = Refuse(null, name, "AR", $"The file is larger than {MaxFileBytes / 1000} KB.", Hl7AckBuilder.ApplicationError);
                    else
                        (result, ack) = ProcessCore(ReadText(claimed), name);
                }
                catch (IOException ex)
                {
                    (result, ack) = Refuse(null, name, "AE", "The file could not be read: " + ex.Message, Hl7AckBuilder.ApplicationError);
                }
                results.Add(result);
                try
                {
                    var ackFolder = Path.Combine(folder, AckFolder);
                    Directory.CreateDirectory(ackFolder);
                    LisExportService.WriteAtomically(UniquePath(ackFolder, Path.GetFileNameWithoutExtension(name) + ".ack" + LisExportService.FileExtension),
                        new UTF8Encoding(false).GetBytes(ack));
                    var target = Path.Combine(folder, result.Accepted ? ProcessedFolder : ErrorFolder);
                    Directory.CreateDirectory(target);
                    File.Move(claimed, UniquePath(target, name));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    AppLog.Error($"HL7 inbound {name}: the ACK or the move to {(result.Accepted ? ProcessedFolder : ErrorFolder)} failed", ex);
                }
            }
            return results;
        }

        /// <summary>Applies one message (the text of a file) and returns the outcome and the ACK text. Needs Record results.</summary>
        public (Hl7InboundResult Result, string Ack) Process(string text, string fileName)
        {
            AccessControl.Demand(_db, Permission.RecordResults);
            if (_isTraining)
                throw new InvalidOperationException("Training mode: HL7 messages are never read into the training workspace.");
            return ProcessCore(text, fileName);
        }

        private (Hl7InboundResult, string) ProcessCore(string text, string fileName)
        {
            Hl7Message message;
            try
            {
                message = Hl7Message.Parse(text);
            }
            catch (Hl7ParseException ex)
            {
                return Refuse(null, fileName, "AR", "Not a readable HL7 v2 message: " + ex.Message, Hl7AckBuilder.ApplicationError);
            }

            var type = message.MessageType;
            var supported = message.MessageCode switch
            {
                "ADT" => message.TriggerEvent is "A01" or "A04" or "A08",
                "ORM" => message.TriggerEvent == "O01",
                "OML" => message.TriggerEvent == "O21",
                _ => false,
            };
            if (!supported)
                return Refuse(message, fileName, "AR",
                    $"{(type.Length == 0 ? "A message without MSH-9" : type)} is not read by HemoIQ (ADT^A01, A04, A08, ORM^O01 and OML^O21 are).",
                    Hl7AckBuilder.UnsupportedMessageType);

            var changes = new List<string>();
            string? accession = null;
            try
            {
                if (message.MessageCode != "ADT") accession = OrderAccession(message);
                _db.RunInTransaction(() =>
                {
                    var mrn = ApplyPatient(message, changes);
                    if (accession != null) ApplyOrder(message, accession, mrn, changes);
                });
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Hl7InboundRefusal)
            {
                return Refuse(message, fileName, "AE", ex.Message, ex is Hl7InboundRefusal r ? r.ErrorCode : Hl7AckBuilder.ApplicationError, accession);
            }

            var summary = changes.Count == 0 ? "No change (the records already match)." : string.Join("; ", changes);
            _db.AppendAudit(AcceptedAction, accession == null ? "lis" : "specimen", accession, null,
                afterJson: JsonSerializer.Serialize(new { controlId = message.ControlId, type, file = fileName, changes = summary }));
            var result = new Hl7InboundResult(fileName, message.ControlId, type, "AA", accession, changes, null);
            return (result, Ack(message, "AA", summary, null));
        }

        /// <summary>PID: creates or updates the patient (name, date of birth, sex only). Returns the MRN.</summary>
        private string ApplyPatient(Hl7Message message, List<string> changes)
        {
            var pid = message.First("PID") ?? throw new Hl7InboundRefusal("The message has no PID segment.", Hl7AckBuilder.RequiredFieldMissing);
            var mrn = Mrn(pid) ?? throw new Hl7InboundRefusal("PID-3 (patient identifier) is empty.", Hl7AckBuilder.RequiredFieldMissing);
            var name = PersonName(pid.Get(5, 1), pid.Get(5, 2), pid.Get(5, 3), familyFirst: true);
            var dob = Hl7Message.StoredDate(pid.Get(7), dateOnly: true);
            if (pid.Get(7).Length > 0 && dob == null)
                throw new Hl7InboundRefusal($"PID-7 date of birth \"{pid.Get(7)}\" is not an HL7 date.");
            var sex = SexOf(pid.Get(8));

            var before = _db.GetPatient(mrn);
            var after = new Patient
            {
                Mrn = mrn,
                // Only what ADT carries changes; blank fields keep what the laboratory recorded.
                Name = name ?? before?.Name,
                DateOfBirth = dob ?? before?.DateOfBirth,
                Sex = sex ?? before?.Sex ?? PatientSex.Unknown,
                BloodBankComments = before?.BloodBankComments,
                TransfusionRequirements = before?.TransfusionRequirements,
                AntigenNegative = before?.AntigenNegative,
                HpcTransplant = before?.HpcTransplant ?? HpcTransplant.None,
                HpcTransplantDate = before?.HpcTransplantDate,
            };
            _db.SavePatient(after);
            var saved = _db.GetPatient(mrn);
            if (before == null) changes.Add($"patient {mrn} added");
            else if (saved != null && (saved.Name != before.Name || saved.DateOfBirth != before.DateOfBirth || saved.Sex != before.Sex))
                changes.Add($"patient {mrn} updated");
            return mrn;
        }

        /// <summary>
        /// The specimen's accession: SPM-2 (OML), then the filler order number OBR-3 or ORC-3, then the
        /// placer order number OBR-2 or ORC-2.
        /// </summary>
        public static string OrderAccession(Hl7Message message)
        {
            var orc = message.First("ORC");
            var obr = message.First("OBR");
            var spm = message.First("SPM");
            var accession = FirstNonEmpty(spm?.Get(2, 1), obr?.Get(3, 1), orc?.Get(3, 1), obr?.Get(2, 1), orc?.Get(2, 1))
                            ?? throw new Hl7InboundRefusal("The order has no accession: SPM-2, OBR-3, ORC-3, OBR-2 and ORC-2 are empty.",
                                Hl7AckBuilder.RequiredFieldMissing);
            if (accession.Length > MaxAccessionLength || !AccessionPattern.IsMatch(accession))
                throw new Hl7InboundRefusal($"Accession \"{accession}\" is not valid (letters, digits, . _ / - ; at most {MaxAccessionLength} characters).");
            return accession;
        }

        /// <summary>ORC/OBR (and SPM for OML): creates, updates or cancels the specimen.</summary>
        private void ApplyOrder(Hl7Message message, string accession, string mrn, List<string> changes)
        {
            var orc = message.First("ORC");
            var obr = message.First("OBR");
            var spm = message.First("SPM");
            var pv1 = message.First("PV1");
            var control = orc?.Get(1) ?? "NW";
            if (control.Length == 0) control = "NW";

            var existing = _db.GetSpecimen(accession);
            if (existing != null)
            {
                if (existing.HasFinalCall || _db.IsSpecimenLocked(accession))
                    throw new Hl7InboundRefusal($"{accession} has a confirmed identification; HemoIQ never changes it from an inbound message.");
                if (!string.IsNullOrWhiteSpace(existing.Mrn) && PatientHistory.NormalizeMrn(existing.Mrn) != mrn)
                    throw new Hl7InboundRefusal($"{accession} belongs to another MRN in HemoIQ; the order was not applied. Check the patient before correcting it by hand.");
            }

            if (control is "CA" or "OC" or "DC")
            {
                if (existing == null) throw new Hl7InboundRefusal($"Cancel for {accession}, which is not in HemoIQ.");
                if (existing.IsCancelled) { changes.Add($"{accession} already cancelled"); return; }
                _db.CancelInvestigation(accession, $"Order cancelled by the LIS (ORC-1 {control}, message {message.ControlId}).");
                changes.Add($"{accession} cancelled");
                return;
            }
            if (control is not ("NW" or "XO" or "SC" or "RP" or "SN"))
                throw new Hl7InboundRefusal($"Order control ORC-1 \"{control}\" is not handled (NW, XO, SC, RP, SN and CA are).");

            var settings = _settings.Current;
            var collected = Hl7Message.StoredDate(FirstNonEmpty(spm?.Get(17, 1), obr?.Get(7, 1)));
            var received = Hl7Message.StoredDate(FirstNonEmpty(spm?.Get(18, 1), obr?.Get(14, 1)));
            var type = SpecimenType(FirstNonEmpty(spm?.Get(4, 1), obr?.Get(15, 1)), settings.DefaultSpecimenType);
            var provider = obr == null ? null : PersonName(obr.Get(16, 2), obr.Get(16, 3), null, familyFirst: false);
            var location = pv1 == null ? null : FirstNonEmpty(string.Join(" ", new[] { pv1.Get(3, 1), pv1.Get(3, 2), pv1.Get(3, 3) }.Where(p => p.Length > 0)), pv1.Get(3, 4));
            var encounter = FirstNonEmpty(pv1?.Get(19, 1), message.First("PID")?.Get(18, 1));

            if (existing == null)
            {
                var day = collected != null && DateTime.TryParse(collected[..10], CultureInfo.InvariantCulture, DateTimeStyles.None, out var c) ? c : _clock().Date;
                var expires = LabSettings.DefaultExpirationDate(day, settings.DefaultSpecimenDatingDays)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                _db.AddSpecimen(accession, type, expires, notes: $"Created from LIS order {message.ControlId} ({message.MessageType}).");
                changes.Add($"specimen {accession} added ({type})");
                existing = _db.GetSpecimen(accession)!;
            }
            else if (existing.Type != type && FirstNonEmpty(spm?.Get(4, 1), obr?.Get(15, 1)) != null)
            {
                _db.UpdateSpecimen(accession, type, existing.ExpirationDate, existing.IsActive, existing.Notes, existing.Phenotype,
                    existing.PreviousAntibodies, existing.DatResult, existing.Genotype);
                changes.Add($"{accession} type {type}");
            }

            if (existing.Mrn == null) { _db.UpdateSpecimenMrn(accession, mrn); changes.Add($"{accession} linked to {mrn}"); }
            var newCollected = collected ?? existing.CollectedAt;
            var newReceived = received ?? existing.ReceivedAt;
            if (newCollected != existing.CollectedAt || newReceived != existing.ReceivedAt)
            {
                _db.UpdateSpecimenCollection(accession, newCollected, newReceived);
                changes.Add($"{accession} collection/receipt times");
            }
            var newProvider = provider ?? existing.OrderingProvider;
            var newLocation = location ?? existing.OrderingLocation;
            if (newProvider != existing.OrderingProvider || newLocation != existing.OrderingLocation)
            {
                _db.UpdateSpecimenOrigin(accession, existing.Collector, existing.CollectionLocation, newLocation, newProvider);
                changes.Add($"{accession} ordering provider/location");
            }
            if (encounter != null && DatabaseService.NormalizeEncounter(encounter) != existing.EncounterNumber)
            {
                _db.UpdateSpecimenEncounter(accession, encounter);
                changes.Add($"{accession} encounter");
            }
        }

        private (Hl7InboundResult, string) Refuse(Hl7Message? message, string fileName, string ackCode, string error, string errorCode,
            string? accession = null)
        {
            _db.AppendAudit(RefusedAction, accession == null ? "lis" : "specimen", accession, Truncate(error, 300),
                afterJson: JsonSerializer.Serialize(new { controlId = message?.ControlId, type = message?.MessageType, file = fileName, ack = ackCode }));
            AppLog.Info($"HL7 inbound {fileName} refused ({ackCode}): {error}");
            var result = new Hl7InboundResult(fileName, message?.ControlId, message?.MessageType, ackCode, accession, Array.Empty<string>(), error);
            return (result, Ack(message, ackCode, error, errorCode));
        }

        private string Ack(Hl7Message? message, string code, string text, string? errorCode)
        {
            var now = _clock();
            var seq = System.Threading.Interlocked.Increment(ref _sequence) % 100;
            var controlId = "HIA" + now.ToString("yyMMddHHmmssfff", CultureInfo.InvariantCulture) + seq.ToString("00", CultureInfo.InvariantCulture);
            return Hl7AckBuilder.Build(message, code, text, errorCode, Hl7Settings.From(_settings.Current), controlId, now);
        }

        /// <summary>PID-3: the repetition whose identifier type (CX-5) is MR, else the first.</summary>
        public static string? Mrn(Hl7Segment pid)
        {
            var reps = pid.Repetitions(3);
            var pick = reps.FirstOrDefault(r => pid.Part(r, 5) == "MR") ?? reps.FirstOrDefault();
            if (pick == null) return null;
            var mrn = PatientHistory.NormalizeMrn(pid.Part(pick, 1));
            if (mrn != null && mrn.Length > 64) throw new Hl7InboundRefusal("PID-3 MRN is longer than 64 characters.");
            return mrn;
        }

        /// <summary>"FAMILY, Given Middle" (or "Given Family" for a provider); null when empty.</summary>
        public static string? PersonName(string? family, string? given, string? middle, bool familyFirst)
        {
            var f = (family ?? "").Trim();
            var g = string.Join(" ", new[] { given, middle }.Select(x => (x ?? "").Trim()).Where(x => x.Length > 0));
            if (f.Length == 0 && g.Length == 0) return null;
            if (!familyFirst) return string.Join(" ", new[] { g, f }.Where(x => x.Length > 0));
            return g.Length == 0 ? f : f.Length == 0 ? g : $"{f}, {g}";
        }

        /// <summary>HL7 table 0001 to <see cref="PatientSex"/>; null when not sent.</summary>
        public static string? SexOf(string? code) => (code ?? "").Trim().ToUpperInvariant() switch
        {
            "" => null,
            "F" => PatientSex.Female,
            "M" => PatientSex.Male,
            "O" or "A" or "X" => PatientSex.Other,
            _ => PatientSex.Unknown,
        };

        /// <summary>HL7 table 0487 (and common LIS codes) to serum or plasma; anything else is the lab's default type.</summary>
        public static string SpecimenType(string? code, string fallback)
        {
            var c = (code ?? "").Trim().ToUpperInvariant();
            if (c is "SER" or "SERUM" or "SR") return "serum";
            if (c is "PLAS" or "PLASMA" or "PLS" or "PLB" or "BLDV" or "EDTA" or "WB" or "BLD") return "plasma";
            return AntigenConstants.SpecimenTypes.Contains(fallback) && fallback != "eluate" ? fallback : "serum";
        }

        /// <summary>Recent inbound messages, newest first, from the audit trail.</summary>
        public static List<Hl7InboundLogEntry> RecentMessages(IAuditLog log, int max = 200) =>
            log.GetAuditEventsByAction(AcceptedAction, RefusedAction)
                .OrderByDescending(e => e.Id)
                .Take(max)
                .Select(e => new Hl7InboundLogEntry(
                    LocalTime(e.OccurredAtUtc),
                    string.IsNullOrWhiteSpace(e.Operator) ? "unknown" : e.Operator,
                    e.Action == AcceptedAction ? "Accepted" : "Refused (" + (Prop(e.AfterJson, "ack") ?? "AE") + ")",
                    Prop(e.AfterJson, "type"),
                    Prop(e.AfterJson, "controlId"),
                    Prop(e.AfterJson, "file"),
                    e.EntityId,
                    Prop(e.AfterJson, "changes"),
                    e.Action == RefusedAction ? e.Reason : null))
                .ToList();

        private static string ReadText(string path)
        {
            var bytes = File.ReadAllBytes(path);
            try
            {
                return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                return Encoding.Latin1.GetString(bytes); // 8859-1, the usual non-UTF-8 HL7 character set
            }
        }

        private static string UniquePath(string folder, string name)
        {
            var path = Path.Combine(folder, name);
            for (var n = 2; File.Exists(path) || File.Exists(path + ".tmp"); n++)
                path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)}-{n.ToString(CultureInfo.InvariantCulture)}{Path.GetExtension(name)}");
            return path;
        }

        private static string? FirstNonEmpty(params string?[] values) =>
            values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

        private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

        private static string? Prop(string? json, string name)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                return doc.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            }
            catch (JsonException) { return null; }
        }

        private static string LocalTime(string utc) =>
            DateTime.TryParse(utc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var t)
                ? t.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                : utc;
    }
}
