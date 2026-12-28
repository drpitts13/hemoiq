using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using HemoIQ.Data;
using HemoIQ.Data.Repositories;
using HemoIQ.Models;

namespace HemoIQ.Services.Lis
{
    /// <summary>The outcome of one send.</summary>
    public sealed record LisSendResult(bool Sent, bool Disabled, string? ControlId, string? FilePath, string? Error)
    {
        public static LisSendResult Off { get; } = new(false, true, null, null,
            "LIS export is off. Set the HL7 outbound folder in Tools > Preferences.");

        public string Describe() =>
            Sent ? $"HL7 message {ControlId} written to {FilePath}."
                 : Error ?? "The HL7 message was not written.";
    }

    /// <summary>One row of the LIS message log (from the audit trail; no patient data).</summary>
    public sealed record LisMessageLogEntry(string At, string Operator, string Accession, string Outcome,
        string? ControlId, string? File, string? Trigger, string? ResultStatus, string? Error);

    /// <summary>
    /// Writes the final identification as an HL7 v2.5 ORU^R01 file to the outbound folder an
    /// interface engine watches (Preferences: HL7 outbound folder; blank = off). Sends
    /// automatically when an identification is confirmed (F, or C when it replaces a cleared one)
    /// and when one is cleared (C, the antibody results marked deleted), and on demand from the
    /// Reports tab. Each file is written under a temporary name and then renamed, so the engine
    /// never reads half a message. Every message written or failed is audited with its control id
    /// and file name only, never the message content. A failed send never undoes the
    /// confirmation; it is logged and shown in the LIS message log.
    /// </summary>
    public sealed class LisExportService : IDisposable
    {
        public const string SentAction = "lis_message_sent";
        public const string FailedAction = "lis_message_failed";
        public const string FileExtension = ".hl7";

        private readonly DatabaseService _db;
        private readonly ISettingsProvider _settings;
        private readonly Func<DateTime> _clock;
        private int _sequence;

        public LisExportService(DatabaseService db, ISettingsProvider settings, Func<DateTime>? clock = null)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _clock = clock ?? (() => DateTime.Now);
            _isTraining = db.IsTrainingDatabase;
            _db.FinalIdentificationChanged += OnFinalIdentificationChanged;
        }

        private readonly bool _isTraining;

        /// <summary>
        /// True when an outbound folder is set. Never in training mode: known-answer training cases
        /// must not reach the laboratory information system.
        /// </summary>
        public bool IsEnabled => !_isTraining && !string.IsNullOrWhiteSpace(_settings.Current.LisOutboundFolder);

        /// <summary>The most recent send (automatic or manual) on this workstation, for the status bar.</summary>
        public LisSendResult? LastResult { get; private set; }

        public void Dispose() => _db.FinalIdentificationChanged -= OnFinalIdentificationChanged;

        private void OnFinalIdentificationChanged(object? sender, FinalIdentificationChangedEventArgs e)
        {
            if (!IsEnabled) return;
            // The confirmation or clear is already saved; a failed send is logged, never thrown back into it.
            try
            {
                LastResult = Send(e.Accession, e.Cleared ? LisTrigger.Cleared : LisTrigger.Confirmed,
                    e.Cleared ? e.PreviousAntibodies : null, e.Reason, e.PreviousIdentifiedBy);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                AppLog.Error("LIS export after an identification change failed", ex);
            }
        }

        /// <summary>
        /// Sends the current result on demand (Reports tab, Send to LIS): the confirmed identification,
        /// or, after a clear, the withdrawal. Needs the Record results permission.
        /// </summary>
        public LisSendResult SendNow(string accession)
        {
            AccessControl.Demand(_db, Permission.RecordResults);
            if (!IsEnabled) return LastResult = LisSendResult.Off;
            var specimen = _db.GetSpecimen(accession)
                           ?? throw new ArgumentException($"Specimen {accession} not found.", nameof(accession));
            if (specimen.HasFinalCall) return LastResult = Send(accession, LisTrigger.Manual, null, null, null);
            var last = AmendmentHistory.For(_db, accession).LastOrDefault();
            if (last == null)
                return LastResult = new LisSendResult(false, false, null, null,
                    $"{accession} has no confirmed identification to send.");
            return LastResult = Send(accession, LisTrigger.Cleared, last.PreviousIdentification, last.Reason, last.PreviouslyConfirmedBy);
        }

        /// <summary>True when Send to LIS has something to send for this specimen.</summary>
        public bool HasSomethingToSend(Specimen? specimen) =>
            specimen != null && (specimen.HasFinalCall || _db.CountAuditEvents("clear_final_call", specimen.AccessionNumber) > 0);

        private LisSendResult Send(string accession, LisTrigger trigger, string? withdrawn, string? reason, string? withdrawnBy)
        {
            var settings = _settings.Current;
            var folder = settings.LisOutboundFolder.Trim();
            if (folder.Length == 0) return LisSendResult.Off;
            var now = _clock();
            var controlId = NextControlId(now);
            var fileName = controlId + FileExtension;
            var path = Path.Combine(folder, fileName);
            string? resultStatus = null;
            string? fhirFile = null;
            try
            {
                var specimen = _db.GetSpecimen(accession)
                               ?? throw new InvalidOperationException($"Specimen {accession} not found.");
                var patient = string.IsNullOrWhiteSpace(specimen.Mrn) ? null : _db.GetPatient(specimen.Mrn);
                var result = new LisResult
                {
                    Specimen = specimen,
                    Patient = patient,
                    Trigger = trigger,
                    Amended = _db.CountAuditEvents("clear_final_call", accession) > 0,
                    WithdrawnAntibodies = withdrawn,
                    WithdrawnReason = reason,
                    WithdrawnConfirmedBy = withdrawnBy,
                };
                var hl7 = Hl7Settings.From(settings);
                var message = Hl7OruBuilder.Build(result, hl7, controlId, now);
                resultStatus = ResultStatusOf(message);
                Encoding encoding = hl7.Ascii ? Encoding.ASCII : new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
                if (settings.LisFhirExport)
                {
                    // #27: the same result as a FHIR R4 bundle beside the HL7 file, sharing its control id.
                    var bundle = FhirReportBuilder.Build(result, hl7, controlId, now);
                    fhirFile = controlId + FhirReportBuilder.FileExtension;
                    WriteAtomically(Path.Combine(folder, fhirFile), new UTF8Encoding(false).GetBytes(bundle));
                }
                try
                {
                    WriteAtomically(path, encoding.GetBytes(message));
                }
                catch when (fhirFile != null)
                {
                    // Never leave a FHIR bundle for a result whose HL7 message was not written.
                    try { File.Delete(Path.Combine(folder, fhirFile)); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    throw;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                           or ArgumentException or NotSupportedException or System.Security.SecurityException)
            {
                AppLog.Error($"HL7 message {controlId} for {accession} was not written", ex);
                _db.AppendAudit(FailedAction, "specimen", accession, Truncate(ex.Message, 300),
                    afterJson: JsonSerializer.Serialize(new { controlId, trigger = TriggerName(trigger) }));
                return new LisSendResult(false, false, controlId, null, $"The HL7 message for {accession} was not written: {ex.Message}");
            }
            _db.AppendAudit(SentAction, "specimen", accession, null,
                afterJson: JsonSerializer.Serialize(new { controlId, file = fileName, trigger = TriggerName(trigger), resultStatus, fhirFile }));
            AppLog.Info($"HL7 message {controlId} written ({fileName})");
            return new LisSendResult(true, false, controlId, path, null);
        }

        /// <summary>Writes to "name.tmp" in the same folder, then renames, so a watcher sees only whole files.</summary>
        public static void WriteAtomically(string path, byte[] content)
        {
            var folder = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                throw new DirectoryNotFoundException($"The HL7 outbound folder {folder} does not exist or cannot be reached.");
            var temp = path + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(content, 0, content.Length);
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temp, path, overwrite: false);
            }
            catch
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (IOException) { /* best effort; the original error is what matters */ }
                catch (UnauthorizedAccessException) { /* same */ }
                throw;
            }
        }

        /// <summary>
        /// "HIQ" + yyMMddHHmmssfff + a two-digit sequence: 20 characters, the MSH-10 maximum, unique on
        /// this workstation and ordered by time.
        /// </summary>
        public string NextControlId(DateTime now)
        {
            var seq = Interlocked.Increment(ref _sequence) % 100;
            return "HIQ" + now.ToString("yyMMddHHmmssfff", CultureInfo.InvariantCulture) + seq.ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>Recent sent and failed messages, newest first, from the audit trail.</summary>
        public static List<LisMessageLogEntry> RecentMessages(IAuditLog log, int max = 200) =>
            log.GetAuditEventsByAction(SentAction, FailedAction)
                .OrderByDescending(e => e.Id)
                .Take(max)
                .Select(e => new LisMessageLogEntry(
                    LocalTime(e.OccurredAtUtc),
                    string.IsNullOrWhiteSpace(e.Operator) ? "unknown" : e.Operator,
                    e.EntityId ?? "",
                    e.Action == SentAction ? "Sent" : "Failed",
                    Prop(e.AfterJson, "controlId"),
                    Prop(e.AfterJson, "file"),
                    Prop(e.AfterJson, "trigger"),
                    Prop(e.AfterJson, "resultStatus"),
                    e.Action == FailedAction ? e.Reason : null))
                .ToList();

        private static string TriggerName(LisTrigger t) => t switch
        {
            LisTrigger.Confirmed => "confirmed",
            LisTrigger.Cleared => "cleared",
            _ => "manual",
        };

        private static string? ResultStatusOf(string message)
        {
            var obr = message.Split('\r').FirstOrDefault(seg => seg.StartsWith("OBR|", StringComparison.Ordinal));
            var fields = obr?.Split('|');
            return fields != null && fields.Length > 25 ? fields[25] : null;
        }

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
