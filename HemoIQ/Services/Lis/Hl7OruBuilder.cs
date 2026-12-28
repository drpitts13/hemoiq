using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HemoIQ.Models;

namespace HemoIQ.Services.Lis
{
    /// <summary>The interface settings a message is built with (copied from <see cref="LabSettings"/>).</summary>
    public sealed record Hl7Settings(
        string SendingApplication,
        string SendingFacility,
        string ReceivingApplication,
        string ReceivingFacility,
        string ProcessingId,
        bool Ascii)
    {
        public const int MaxNameLength = 50;

        public static Hl7Settings From(LabSettings s) => new(
            CleanName(s.LisSendingApplication, "HemoIQ"), CleanName(s.LisSendingFacility, ""),
            CleanName(s.LisReceivingApplication, ""), CleanName(s.LisReceivingFacility, ""),
            s.LisProcessingId == "T" ? "T" : "P", s.LisEncoding == "ASCII");

        /// <summary>Trims an application or facility name, drops HL7 delimiter characters and caps the length.</summary>
        public static string CleanName(string? value, string fallback)
        {
            var t = new string((value ?? "").Where(c => c is not ('|' or '^' or '~' or '\\' or '&') && !char.IsControl(c)).ToArray()).Trim();
            if (t.Length > MaxNameLength) t = t[..MaxNameLength];
            return t.Length == 0 ? fallback : t;
        }
    }

    /// <summary>Why a message is being sent; decides the result status.</summary>
    public enum LisTrigger
    {
        /// <summary>An identification was confirmed.</summary>
        Confirmed,
        /// <summary>A confirmed identification was cleared (withdrawn).</summary>
        Cleared,
        /// <summary>Sent on demand from the Reports tab.</summary>
        Manual,
    }

    /// <summary>
    /// HL7 v2 text rules: the standard delimiters |^~\&amp;, escape sequences \F\ \S\ \T\ \R\ \E\,
    /// line breaks as \.br\ and segments ended by a carriage return.
    /// </summary>
    public static class Hl7Text
    {
        public const string SegmentTerminator = "\r";

        /// <summary>Escapes delimiters and turns line breaks into \.br\. Other control characters become spaces.</summary>
        public static string Escape(string? value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var text = value.Replace("\r\n", "\n").Replace('\r', '\n');
            var sb = new StringBuilder(text.Length + 8);
            foreach (var c in text)
            {
                switch (c)
                {
                    case '\\': sb.Append(@"\E\"); break;
                    case '|': sb.Append(@"\F\"); break;
                    case '^': sb.Append(@"\S\"); break;
                    case '&': sb.Append(@"\T\"); break;
                    case '~': sb.Append(@"\R\"); break;
                    case '\n': sb.Append(@"\.br\"); break;
                    default: sb.Append(char.IsControl(c) ? ' ' : c); break;
                }
            }
            return sb.ToString();
        }

        /// <summary>Reverses <see cref="Escape"/> (\.br\ becomes a newline).</summary>
        public static string Unescape(string? value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return Regex.Replace(value, @"\\(E|F|S|T|R|\.br)\\", m => m.Groups[1].Value switch
            {
                "E" => "\\",
                "F" => "|",
                "S" => "^",
                "T" => "&",
                "R" => "~",
                _ => "\n",
            });
        }

        /// <summary>
        /// Decodes the escape sequences of an inbound value with the message's own delimiters:
        /// \F\ \S\ \T\ \R\ \E\, \.br\ (a line break), \Xhh…\ (hexadecimal characters). Formatting
        /// sequences (\H\ \N\ \.sp\ and the like) are dropped; an unterminated escape is kept as text.
        /// </summary>
        public static string Unescape(string? value, Hl7Delimiters d)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var esc = d.Escape;
            if (value.IndexOf(esc) < 0) return value;
            var sb = new StringBuilder(value.Length);
            var i = 0;
            while (i < value.Length)
            {
                var c = value[i];
                var end = c == esc ? value.IndexOf(esc, i + 1) : -1;
                if (end < 0)
                {
                    sb.Append(c);
                    i++;
                    continue;
                }
                var code = value[(i + 1)..end];
                switch (code)
                {
                    case "F": sb.Append(d.Field); break;
                    case "S": sb.Append(d.Component); break;
                    case "T": sb.Append(d.Subcomponent); break;
                    case "R": sb.Append(d.Repetition); break;
                    case "E": sb.Append(esc); break;
                    case ".br": sb.Append('\n'); break;
                    default:
                        if (code.Length > 1 && code[0] == 'X' && code.Length % 2 == 1 &&
                            code.Skip(1).All(char.IsAsciiHexDigit))
                        {
                            for (var h = 1; h < code.Length; h += 2)
                                sb.Append((char)int.Parse(code.Substring(h, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        }
                        else if (code.Length == 0 || !(code[0] is 'H' or 'N' or '.' or 'C' or 'M' or 'Z'))
                        {
                            sb.Append(value, i, end - i + 1); // not an escape this reader knows: keep it as sent
                        }
                        break;
                }
                i = end + 1;
            }
            return sb.ToString();
        }

        /// <summary>For ASCII messages: removes accents (é → e), maps typographic dashes and quotes, and replaces anything else with "?".</summary>
        public static string ToAscii(string text)
        {
            var decomposed = text.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(decomposed.Length);
            foreach (var c in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                if (c < 128) { sb.Append(c); continue; }
                sb.Append(c switch
                {
                    '\u2212' or '\u2013' or '\u2014' or '\u2010' or '\u2011' => '-',
                    '\u2018' or '\u2019' => '\'',
                    '\u201C' or '\u201D' => '"',
                    '\u00B0' => ' ',
                    '\u00A0' => ' ',
                    '\u00B7' or '\u2022' => '*',
                    _ => '?',
                });
            }
            return sb.ToString();
        }

        /// <summary>HL7 TS/DTM from a stored "yyyy-MM-dd" or "yyyy-MM-dd HH:mm"; empty when unreadable.</summary>
        public static string Timestamp(string? stored)
        {
            if (string.IsNullOrWhiteSpace(stored)) return string.Empty;
            var t = stored.Trim();
            if (DateTime.TryParseExact(t, new[] { "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss" },
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
                return dt.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
            if (DateTime.TryParseExact(t, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                return d.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            return string.Empty;
        }
    }

    /// <summary>Everything one ORU^R01 message carries.</summary>
    public sealed class LisResult
    {
        public required Specimen Specimen { get; init; }
        public Patient? Patient { get; init; }
        public LisTrigger Trigger { get; init; }
        /// <summary>True when an earlier identification for this specimen was cleared (the result is a correction).</summary>
        public bool Amended { get; init; }
        /// <summary>For <see cref="LisTrigger.Cleared"/>: the identification that was withdrawn, and why.</summary>
        public string? WithdrawnAntibodies { get; init; }
        public string? WithdrawnReason { get; init; }
        public string? WithdrawnConfirmedBy { get; init; }
    }

    /// <summary>
    /// Builds an HL7 v2.5 ORU^R01 message for a specimen's final antibody identification:
    /// MSH, PID, ORC, OBR, one OBX per antibody (CWE, local codes), OBX for the interpretation,
    /// the antigen-negative blood requirement, who confirmed and who reviewed, and an NTE with the
    /// decision-support disclaimer. OBR-25 is F (final) or C (corrected: amended or withdrawn).
    /// The message states the confirmed identification as recorded by a qualified person; it is not
    /// a diagnosis made by the software.
    /// </summary>
    public static class Hl7OruBuilder
    {
        public const string Version = "2.5";
        /// <summary>Local coding system for HemoIQ observation and antibody codes (HL7 table 0396 "L").</summary>
        public const string LocalCodingSystem = "L";
        public const string Disclaimer =
            "HemoIQ is decision-support software. The identification above was confirmed by a qualified " +
            "professional; HemoIQ's analysis is evidence, not a diagnosis, and does not release blood.";

        public const string ObsIdentification = "ABID";
        public const string ObsInterpretation = "ABINT";
        public const string ObsAntigenNegative = "AGNEG";
        public const string ObsConfirmedBy = "CONFBY";
        public const string ObsReviewedBy = "REVBY";
        public const string ObsWithdrawn = "ABWD";

        /// <summary>
        /// The message text: segments joined and ended by \r. <paramref name="controlId"/> is MSH-10
        /// (20 characters at most); <paramref name="now"/> is MSH-7.
        /// </summary>
        public static string Build(LisResult result, Hl7Settings settings, string controlId, DateTime now)
        {
            ArgumentNullException.ThrowIfNull(result);
            ArgumentNullException.ThrowIfNull(settings);
            if (string.IsNullOrWhiteSpace(controlId) || controlId.Length > 20)
                throw new ArgumentException("The message control id must be 1–20 characters.", nameof(controlId));

            var s = result.Specimen;
            var withdrawn = result.Trigger == LisTrigger.Cleared || (!s.HasFinalCall && result.WithdrawnAntibodies != null);
            if (!withdrawn && !s.HasFinalCall)
                throw new InvalidOperationException($"Specimen {s.AccessionNumber} has no confirmed identification to send.");
            var corrected = withdrawn || result.Amended;
            var status = corrected ? "C" : "F";

            string E(string? v) => Hl7Text.Escape(settings.Ascii ? Hl7Text.ToAscii(v ?? "") : v);
            var segments = new List<string>();

            segments.Add(Join("MSH", "^~\\&", E(settings.SendingApplication), E(settings.SendingFacility),
                E(settings.ReceivingApplication), E(settings.ReceivingFacility),
                now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture), "",
                "ORU^R01^ORU_R01", E(controlId), settings.ProcessingId, Version, "", "", "AL", "NE", "",
                settings.Ascii ? "ASCII" : "UNICODE UTF-8"));

            var p = result.Patient;
            var mrn = s.Mrn ?? p?.Mrn ?? "";
            var (family, given) = SplitName(p?.Name);
            segments.Add(Join("PID", "1", "",
                mrn.Length == 0 ? "" : $"{E(mrn)}^^^{E(settings.SendingFacility)}^MR",
                "",
                family.Length == 0 && given.Length == 0 ? "" : $"{E(family)}^{E(given)}",
                "",
                Hl7Text.Timestamp(p?.DateOfBirth),
                Sex(p?.Sex)));

            var filler = $"{E(s.AccessionNumber)}^{E(settings.SendingApplication)}";
            segments.Add(Join("ORC", "RE", "", filler, "", "CM"));

            var resultTime = Hl7Text.Timestamp(withdrawn ? null : s.IdentifiedAt);
            if (resultTime.Length == 0) resultTime = now.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
            var obrFields = new string[25];
            Array.Fill(obrFields, "");
            obrFields[0] = "1";
            obrFields[2] = filler;                                                    // OBR-3 filler order number
            obrFields[3] = $"{ObsIdentification}^Antibody identification^{LocalCodingSystem}"; // OBR-4
            obrFields[6] = Hl7Text.Timestamp(s.CollectedAt);                           // OBR-7 observation (collection) date/time
            obrFields[13] = Hl7Text.Timestamp(s.ReceivedAt);                           // OBR-14 specimen received
            obrFields[14] = E(s.Type);                                                 // OBR-15 specimen source
            obrFields[21] = resultTime;                                                // OBR-22 results reported
            obrFields[24] = status;                                                    // OBR-25 result status
            segments.Add(Join("OBR", obrFields));

            var obx = 0;
            var obsStatus = withdrawn ? "D" : status;
            var antibodies = FinalAntibodyParser.Split(withdrawn ? result.WithdrawnAntibodies : s.FinalAntibodies);
            for (var i = 0; i < antibodies.Count; i++)
            {
                var text = antibodies[i];
                segments.Add(Obx(++obx, "CWE", ObsIdentification, "Antibody identified", (i + 1).ToString(CultureInfo.InvariantCulture),
                    $"{E(AntibodyCode(text))}^{E(text)}^{LocalCodingSystem}", obsStatus, resultTime));
            }

            if (withdrawn)
            {
                var note = "The identification previously reported for this specimen is withdrawn" +
                           (string.IsNullOrWhiteSpace(result.WithdrawnAntibodies) ? "" : $" ({result.WithdrawnAntibodies})") +
                           "." + (string.IsNullOrWhiteSpace(result.WithdrawnReason) ? "" : $"\nReason: {result.WithdrawnReason}") +
                           "\nNo identification is currently confirmed.";
                segments.Add(Obx(++obx, "FT", ObsWithdrawn, "Identification withdrawn", "1", E(note), "C", resultTime));
            }
            else if (!string.IsNullOrWhiteSpace(s.FinalComment))
            {
                segments.Add(Obx(++obx, "FT", ObsInterpretation, "Interpretation", "1", E(s.FinalComment), status, resultTime));
            }

            if (AntigenNegativeRequirement.Antigens(p?.AntigenNegative) is { Count: > 0 } negatives)
                segments.Add(Obx(++obx, "TX", ObsAntigenNegative, "Antigen-negative blood required", "1",
                    E(string.Join(", ", negatives.Select(AntigenNegativeText))), withdrawn ? "C" : status, resultTime));

            var confirmedBy = withdrawn ? result.WithdrawnConfirmedBy : s.IdentifiedBy;
            if (!string.IsNullOrWhiteSpace(confirmedBy))
                segments.Add(Obx(++obx, "ST", ObsConfirmedBy, "Identification confirmed by", "1", E(confirmedBy), obsStatus, resultTime));
            if (!withdrawn && !string.IsNullOrWhiteSpace(s.ReviewedBy))
                segments.Add(Obx(++obx, "ST", ObsReviewedBy, "Supervisor review by", "1", E(s.ReviewedBy), status,
                    Hl7Text.Timestamp(s.ReviewedAt)));

            segments.Add(Join("NTE", "1", "L", E(Disclaimer)));
            return string.Join(Hl7Text.SegmentTerminator, segments) + Hl7Text.SegmentTerminator;
        }

        /// <summary>The local code for an antibody: the text without spaces, case kept (Anti-K and Anti-k differ).</summary>
        public static string AntibodyCode(string antibody)
        {
            var key = PatientHistory.AntibodyKey(antibody);
            if (key != null) return "ANTI-" + key["anti-".Length..];
            var squashed = new string(antibody.Where(c => !char.IsWhiteSpace(c)).ToArray());
            return squashed.Length <= 20 ? squashed : squashed[..20];
        }

        /// <summary>"E-", "Fy(a-)": ASCII-safe antigen-negative wording.</summary>
        public static string AntigenNegativeText(string antigen) =>
            Regex.Match(antigen, "^(Fy|Jk|Kp|Js|Lu|Le)([ab])$") is { Success: true } m
                ? $"{m.Groups[1].Value}({m.Groups[2].Value}-)"
                : antigen + "-";

        /// <summary>HL7 table 0001 administrative sex.</summary>
        public static string Sex(string? code) => PatientSex.Normalize(code) switch
        {
            PatientSex.Female => "F",
            PatientSex.Male => "M",
            PatientSex.Other => "O",
            _ => "U",
        };

        /// <summary>"DOE, JANE" → (DOE, JANE); "Jane Doe" → (Doe, Jane); a single word is the family name.</summary>
        public static (string Family, string Given) SplitName(string? name)
        {
            var n = (name ?? "").Trim();
            if (n.Length == 0) return ("", "");
            var comma = n.IndexOf(',');
            if (comma >= 0) return (n[..comma].Trim(), n[(comma + 1)..].Trim());
            var space = n.LastIndexOf(' ');
            return space < 0 ? (n, "") : (n[(space + 1)..].Trim(), n[..space].Trim());
        }

        private static string Obx(int setId, string type, string code, string text, string subId, string value, string status, string time) =>
            Join("OBX", setId.ToString(CultureInfo.InvariantCulture), type, $"{code}^{text}^{LocalCodingSystem}", subId, value,
                "", "", "", "", "", status, "", "", time);

        private static string Join(string segment, params string[] fields)
        {
            if (segment == "MSH")
                // MSH-1 is the field separator itself, so MSH-2 follows it directly.
                return "MSH|" + string.Join("|", fields);
            return TrimEmpty(segment + "|" + string.Join("|", fields));
        }

        private static string TrimEmpty(string segment) => segment.TrimEnd('|');
    }
}
