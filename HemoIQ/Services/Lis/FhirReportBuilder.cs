using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HemoIQ.Models;

namespace HemoIQ.Services.Lis
{
    /// <summary>
    /// Builds a FHIR R4 Bundle (type collection) for a specimen's final antibody identification (#27):
    /// a DiagnosticReport (category BLB, blood bank) that references a Patient, a Specimen and one
    /// Observation per antibody, plus Observations for the antigen-negative requirement and who
    /// confirmed and reviewed. It carries the same content and status as the HL7 v2 ORU^R01 message
    /// (<see cref="Hl7OruBuilder"/>): final, corrected after an earlier clear, or entered-in-error
    /// when a confirmed identification is withdrawn. Codes are local (the same as the HL7 message);
    /// the interface engine maps them to LOINC or SNOMED CT where the receiving system needs it.
    /// Written with System.Text.Json; no FHIR library is used.
    /// </summary>
    public static class FhirReportBuilder
    {
        public const string FileExtension = ".json";
        public const string CodeSystem = "urn:hemoiq:observation";
        public const string AntibodySystem = "urn:hemoiq:antibody";
        public const string ReportIdSystem = "urn:hemoiq:report";
        public const string AccessionSystem = "urn:hemoiq:accession";
        public const string MrnSystem = "urn:hemoiq:mrn";
        private const string V2IdentifierType = "http://terminology.hl7.org/CodeSystem/v2-0203";
        private const string V2DiagnosticService = "http://terminology.hl7.org/CodeSystem/v2-0074";

        /// <summary>The bundle as indented JSON. <paramref name="controlId"/> is the HL7 message's control id (both files share it).</summary>
        public static string Build(LisResult result, Hl7Settings settings, string controlId, DateTime now)
        {
            ArgumentNullException.ThrowIfNull(result);
            ArgumentNullException.ThrowIfNull(settings);
            var s = result.Specimen;
            var withdrawn = result.Trigger == LisTrigger.Cleared || (!s.HasFinalCall && result.WithdrawnAntibodies != null);
            if (!withdrawn && !s.HasFinalCall)
                throw new InvalidOperationException($"Specimen {s.AccessionNumber} has no confirmed identification to send.");
            var reportStatus = withdrawn ? "entered-in-error" : result.Amended ? "corrected" : "final";
            var obsStatus = withdrawn ? "entered-in-error" : result.Amended ? "corrected" : "final";

            var patientUrl = Urn("patient", s.Mrn ?? s.AccessionNumber);
            var specimenUrl = Urn("specimen", s.AccessionNumber);
            var reportUrl = Urn("report", controlId);
            var effective = DateTimeText(s.CollectedAt);
            var issued = Instant(now);
            var entries = new JsonArray();
            var resultRefs = new JsonArray();

            var p = result.Patient;
            var mrn = s.Mrn ?? p?.Mrn;
            var patient = new JsonObject { ["resourceType"] = "Patient" };
            if (!string.IsNullOrWhiteSpace(mrn))
                patient["identifier"] = new JsonArray(new JsonObject
                {
                    ["type"] = Concept(V2IdentifierType, "MR", "Medical record number"),
                    ["system"] = MrnSystem,
                    ["value"] = mrn,
                });
            var (family, given) = Hl7OruBuilder.SplitName(p?.Name);
            if (family.Length > 0 || given.Length > 0)
            {
                var name = new JsonObject();
                if (family.Length > 0) name["family"] = family;
                if (given.Length > 0) name["given"] = new JsonArray(given.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(g => (JsonNode?)g).ToArray());
                patient["name"] = new JsonArray(name);
            }
            patient["gender"] = Gender(p?.Sex);
            if (!string.IsNullOrWhiteSpace(p?.DateOfBirth)) patient["birthDate"] = p!.DateOfBirth;
            entries.Add(Entry(patientUrl, patient));

            var specimen = new JsonObject
            {
                ["resourceType"] = "Specimen",
                ["identifier"] = new JsonArray(new JsonObject { ["system"] = AccessionSystem, ["value"] = s.AccessionNumber }),
                ["accessionIdentifier"] = new JsonObject { ["system"] = AccessionSystem, ["value"] = s.AccessionNumber },
                ["type"] = new JsonObject { ["text"] = s.Type },
                ["subject"] = Ref(patientUrl),
            };
            if (DateTimeText(s.ReceivedAt) is string receivedAt) specimen["receivedTime"] = receivedAt;
            if (effective != null) specimen["collection"] = new JsonObject { ["collectedDateTime"] = effective };
            entries.Add(Entry(specimenUrl, specimen));

            var resultTime = withdrawn ? issued : DateTimeText(s.IdentifiedAt) ?? issued;
            var index = 0;
            JsonObject Observation(string code, string display, JsonObject value, string status, string? time)
            {
                var url = Urn("observation", controlId + "-" + (++index).ToString(CultureInfo.InvariantCulture));
                var obs = new JsonObject
                {
                    ["resourceType"] = "Observation",
                    ["status"] = status,
                    ["category"] = new JsonArray(new JsonObject { ["coding"] = new JsonArray(new JsonObject
                    {
                        ["system"] = "http://terminology.hl7.org/CodeSystem/observation-category", ["code"] = "laboratory",
                    }) }),
                    ["code"] = Concept(CodeSystem, code, display),
                    ["subject"] = Ref(patientUrl),
                    ["specimen"] = Ref(specimenUrl),
                };
                if (time != null) obs["effectiveDateTime"] = time;
                foreach (var (k, v) in value.ToList())
                {
                    value.Remove(k);
                    obs[k] = v;
                }
                entries.Add(Entry(url, obs));
                resultRefs.Add(Ref(url));
                return obs;
            }

            var antibodies = FinalAntibodyParser.Split(withdrawn ? result.WithdrawnAntibodies : s.FinalAntibodies);
            foreach (var ab in antibodies)
                Observation(Hl7OruBuilder.ObsIdentification, "Antibody identified",
                    new JsonObject { ["valueCodeableConcept"] = Concept(AntibodySystem, Hl7OruBuilder.AntibodyCode(ab), ab) },
                    obsStatus, resultTime);

            if (AntigenNegativeRequirement.Antigens(p?.AntigenNegative) is { Count: > 0 } negatives)
                Observation(Hl7OruBuilder.ObsAntigenNegative, "Antigen-negative blood required",
                    new JsonObject { ["valueString"] = string.Join(", ", negatives.Select(Hl7OruBuilder.AntigenNegativeText)) },
                    withdrawn ? "corrected" : obsStatus, resultTime);

            var confirmedBy = withdrawn ? result.WithdrawnConfirmedBy : s.IdentifiedBy;
            if (!string.IsNullOrWhiteSpace(confirmedBy))
                Observation(Hl7OruBuilder.ObsConfirmedBy, "Identification confirmed by",
                    new JsonObject { ["valueString"] = confirmedBy }, obsStatus, resultTime);
            if (!withdrawn && !string.IsNullOrWhiteSpace(s.ReviewedBy))
                Observation(Hl7OruBuilder.ObsReviewedBy, "Supervisor review by",
                    new JsonObject { ["valueString"] = s.ReviewedBy }, obsStatus, DateTimeText(s.ReviewedAt));

            string conclusion;
            if (withdrawn)
                conclusion = "The identification previously reported for this specimen is withdrawn" +
                             (string.IsNullOrWhiteSpace(result.WithdrawnAntibodies) ? "" : $" ({result.WithdrawnAntibodies})") + "." +
                             (string.IsNullOrWhiteSpace(result.WithdrawnReason) ? "" : $" Reason: {result.WithdrawnReason}") +
                             " No identification is currently confirmed.";
            else
                conclusion = string.IsNullOrWhiteSpace(s.FinalComment) ? string.Join("; ", antibodies) : s.FinalComment!;

            var report = new JsonObject
            {
                ["resourceType"] = "DiagnosticReport",
                ["identifier"] = new JsonArray(new JsonObject { ["system"] = ReportIdSystem, ["value"] = controlId }),
                ["status"] = reportStatus,
                ["category"] = new JsonArray(Concept(V2DiagnosticService, "BLB", "Blood Bank")),
                ["code"] = Concept(CodeSystem, Hl7OruBuilder.ObsIdentification, "Antibody identification"),
                ["subject"] = Ref(patientUrl),
            };
            if (effective != null) report["effectiveDateTime"] = effective;
            report["issued"] = issued;
            report["performer"] = new JsonArray(new JsonObject
            {
                ["display"] = string.IsNullOrWhiteSpace(settings.SendingFacility) ? settings.SendingApplication : settings.SendingFacility,
            });
            if (!string.IsNullOrWhiteSpace(confirmedBy))
                report["resultsInterpreter"] = new JsonArray(new JsonObject { ["display"] = confirmedBy });
            report["specimen"] = new JsonArray(Ref(specimenUrl));
            report["result"] = resultRefs;
            report["conclusion"] = conclusion + "\n\n" + Hl7OruBuilder.Disclaimer;
            entries.Insert(0, Entry(reportUrl, report));

            var bundle = new JsonObject
            {
                ["resourceType"] = "Bundle",
                ["identifier"] = new JsonObject { ["system"] = ReportIdSystem, ["value"] = controlId },
                ["type"] = "collection",
                ["timestamp"] = issued,
                ["entry"] = entries,
            };
            return bundle.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }

        /// <summary>FHIR administrative gender.</summary>
        public static string Gender(string? sex) => PatientSex.Normalize(sex) switch
        {
            PatientSex.Female => "female",
            PatientSex.Male => "male",
            PatientSex.Other => "other",
            _ => "unknown",
        };

        /// <summary>A stored "yyyy-MM-dd" (a FHIR date) or "yyyy-MM-dd HH:mm" (a dateTime with the workstation's offset); null when unreadable.</summary>
        public static string? DateTimeText(string? stored)
        {
            if (string.IsNullOrWhiteSpace(stored)) return null;
            var t = stored.Trim();
            if (DateTime.TryParseExact(t, new[] { "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss" },
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dt))
                return Instant(dt);
            if (DateTime.TryParseExact(t, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return null;
        }

        /// <summary>A FHIR instant: seconds and the local offset (a time without a zone is not allowed).</summary>
        public static string Instant(DateTime local) =>
            new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZoneInfo.Local.GetUtcOffset(local))
                .ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);

        /// <summary>A stable urn:uuid for a resource within one bundle (a name-based UUID, so the file carries no random state).</summary>
        private static string Urn(string kind, string key)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes("hemoiq:" + kind + ":" + key));
            hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
            hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
            return "urn:uuid:" + new Guid(hash.AsSpan(0, 16), bigEndian: true).ToString("D");
        }

        private static JsonObject Entry(string fullUrl, JsonObject resource) => new() { ["fullUrl"] = fullUrl, ["resource"] = resource };

        private static JsonObject Ref(string url) => new() { ["reference"] = url };

        private static JsonObject Concept(string system, string code, string display) => new()
        {
            ["coding"] = new JsonArray(new JsonObject { ["system"] = system, ["code"] = code, ["display"] = display }),
            ["text"] = display,
        };
    }
}
