using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace HemoIQ.Services.Lis
{
    /// <summary>A message that is not readable HL7 v2 (no MSH, bad delimiters).</summary>
    public sealed class Hl7ParseException : Exception
    {
        public Hl7ParseException(string message) : base(message) { }
    }

    /// <summary>The five delimiters a message declares in MSH-1 and MSH-2 (normally |^~\&amp;).</summary>
    public sealed record Hl7Delimiters(char Field, char Component, char Repetition, char Escape, char Subcomponent)
    {
        public static Hl7Delimiters Standard { get; } = new('|', '^', '~', '\\', '&');
    }

    /// <summary>
    /// One segment. Fields are numbered as in the HL7 standard: <c>Field(3)</c> is PID-3. For MSH,
    /// field 1 is the field separator and field 2 the encoding characters, so MSH-9 is <c>Field(9)</c>
    /// as for every other segment. Values returned by <see cref="Get"/> are unescaped.
    /// </summary>
    public sealed class Hl7Segment
    {
        private readonly string[] _fields;
        private readonly Hl7Delimiters _d;

        internal Hl7Segment(string id, string[] fields, Hl7Delimiters delimiters)
        {
            Id = id;
            _fields = fields;
            _d = delimiters;
        }

        /// <summary>The segment id, such as PID.</summary>
        public string Id { get; }

        /// <summary>The highest field number present.</summary>
        public int FieldCount => _fields.Length - 1;

        /// <summary>Field <paramref name="n"/> as sent (still escaped, with its repetitions and components).</summary>
        public string Raw(int n) => n >= 0 && n < _fields.Length ? _fields[n] : string.Empty;

        /// <summary>The repetitions of field <paramref name="n"/> (still escaped); an empty field has none.</summary>
        public IReadOnlyList<string> Repetitions(int n)
        {
            var raw = Raw(n);
            if (raw.Length == 0) return Array.Empty<string>();
            if (Id == "MSH" && n <= 2) return new[] { raw };
            return raw.Split(_d.Repetition);
        }

        /// <summary>
        /// Field <paramref name="field"/>, repetition <paramref name="repetition"/>, component
        /// <paramref name="component"/>, subcomponent <paramref name="sub"/> (all counted from 1), unescaped.
        /// Empty when absent.
        /// </summary>
        public string Get(int field, int component = 1, int repetition = 1, int sub = 1)
        {
            if (Id == "MSH" && field <= 2) return repetition == 1 && component == 1 && sub == 1 ? Raw(field) : string.Empty;
            var reps = Repetitions(field);
            if (repetition < 1 || repetition > reps.Count) return string.Empty;
            return Part(reps[repetition - 1], component, sub);
        }

        /// <summary>Component <paramref name="component"/> (and subcomponent) of one escaped repetition, unescaped.</summary>
        public string Part(string repetition, int component = 1, int sub = 1)
        {
            var comps = repetition.Split(_d.Component);
            if (component < 1 || component > comps.Length) return string.Empty;
            var subs = comps[component - 1].Split(_d.Subcomponent);
            if (sub < 1 || sub > subs.Length) return string.Empty;
            return Hl7Text.Unescape(subs[sub - 1], _d);
        }
    }

    /// <summary>
    /// A parsed HL7 v2 message: segments split on carriage returns (line feeds and CR LF are
    /// accepted from files edited by hand), delimiters taken from MSH, repetitions, components
    /// and subcomponents split before escape sequences are decoded, so an escaped delimiter
    /// (\F\ \S\ \R\ \T\ \E\) never splits a value.
    /// </summary>
    public sealed class Hl7Message
    {
        private Hl7Message(Hl7Delimiters delimiters, List<Hl7Segment> segments)
        {
            Delimiters = delimiters;
            Segments = segments;
        }

        public Hl7Delimiters Delimiters { get; }
        public IReadOnlyList<Hl7Segment> Segments { get; }

        public Hl7Segment Header => Segments[0];
        /// <summary>MSH-9.1, such as ADT or ORM.</summary>
        public string MessageCode => Header.Get(9, 1);
        /// <summary>MSH-9.2, such as A04 or O01.</summary>
        public string TriggerEvent => Header.Get(9, 2);
        public string MessageType => TriggerEvent.Length == 0 ? MessageCode : MessageCode + "^" + TriggerEvent;
        /// <summary>MSH-10.</summary>
        public string ControlId => Header.Get(10);
        /// <summary>MSH-11.1: P, T or D.</summary>
        public string ProcessingId => Header.Get(11);
        /// <summary>MSH-12.1.</summary>
        public string Version => Header.Get(12);

        public Hl7Segment? First(string id) => Segments.FirstOrDefault(s => s.Id == id);
        public IEnumerable<Hl7Segment> All(string id) => Segments.Where(s => s.Id == id);

        public static Hl7Message Parse(string? text)
        {
            var t = (text ?? string.Empty).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            // MLLP framing characters, if a file was captured from a socket.
            t = t.Trim('\u000B', '\u001C');
            if (!t.StartsWith("MSH", StringComparison.Ordinal) || t.Length < 8)
                throw new Hl7ParseException("The file does not start with an MSH segment.");
            var field = t[3];
            var encodingEnd = t.IndexOf(field, 4);
            if (encodingEnd < 0) throw new Hl7ParseException("MSH-2 (encoding characters) is not terminated.");
            var encoding = t[4..encodingEnd];
            if (encoding.Length < 4)
                throw new Hl7ParseException("MSH-2 must declare the component, repetition, escape and subcomponent characters.");
            var d = new Hl7Delimiters(field, encoding[0], encoding[1], encoding[2], encoding[3]);
            if (new[] { d.Field, d.Component, d.Repetition, d.Escape, d.Subcomponent }.Distinct().Count() != 5 ||
                new[] { d.Field, d.Component, d.Repetition, d.Escape, d.Subcomponent }.Any(c => char.IsLetterOrDigit(c) || char.IsWhiteSpace(c)))
                throw new Hl7ParseException("The message delimiters in MSH-1 and MSH-2 are not valid.");

            var segments = new List<Hl7Segment>();
            foreach (var line in t.Replace("\r\n", "\r", StringComparison.Ordinal).Replace('\n', '\r').Split('\r'))
            {
                if (line.Trim().Length == 0) continue;
                if (line.Length < 3) throw new Hl7ParseException($"Segment \"{line}\" is too short.");
                var id = line[..3];
                if (!id.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c)))
                    throw new Hl7ParseException($"\"{id}\" is not a segment id.");
                string[] fields;
                if (id == "MSH")
                {
                    if (segments.Count > 0) throw new Hl7ParseException("The file holds more than one message (a second MSH).");
                    var rest = line.Length > encodingEnd + 1 ? line[(encodingEnd + 1)..].Split(field) : Array.Empty<string>();
                    fields = new[] { "MSH", field.ToString(), encoding }.Concat(rest).ToArray();
                }
                else
                {
                    if (line.Length > 3 && line[3] != field) throw new Hl7ParseException($"Segment {id} is not followed by the field separator.");
                    fields = line.Split(field);
                }
                segments.Add(new Hl7Segment(id, fields, d));
            }
            if (segments.Count == 0 || segments[0].Id != "MSH") throw new Hl7ParseException("The first segment is not MSH.");
            return new Hl7Message(d, segments);
        }

        /// <summary>
        /// An HL7 DTM/TS ("yyyyMMdd", "yyyyMMddHHmm", "yyyyMMddHHmmss.SSSS+zzzz") as the stored text
        /// "yyyy-MM-dd" or "yyyy-MM-dd HH:mm" (the time zone offset is dropped: times are local).
        /// Null when empty or unreadable.
        /// </summary>
        public static string? StoredDate(string? hl7, bool dateOnly = false)
        {
            if (string.IsNullOrWhiteSpace(hl7)) return null;
            var t = hl7.Trim();
            var cut = t.IndexOfAny(new[] { '+', '-' }, 8 > t.Length ? t.Length : 8);
            if (cut > 0) t = t[..cut];
            var dot = t.IndexOf('.');
            if (dot > 0) t = t[..dot];
            if (!t.All(char.IsAsciiDigit)) return null;
            if (t.Length >= 8 && DateTime.TryParseExact(t[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            {
                if (dateOnly || t.Length < 12) return day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (DateTime.TryParseExact(t[..12], "yyyyMMddHHmm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
                    return at.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                return day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
            return null;
        }
    }

    /// <summary>Builds the HL7 v2.5 ACK written for each inbound message.</summary>
    public static class Hl7AckBuilder
    {
        /// <summary>HL7 table 0357 codes used in ERR-3.</summary>
        public const string UnsupportedMessageType = "200";
        public const string ApplicationError = "207";
        public const string RequiredFieldMissing = "101";

        /// <param name="ackCode">AA (accepted), AE (error, not applied) or AR (rejected: unreadable or unsupported).</param>
        public static string Build(Hl7Message? original, string ackCode, string text, string? errorCode,
            Hl7Settings settings, string controlId, DateTime now)
        {
            string E(string? v) => Hl7Text.Escape(settings.Ascii ? Hl7Text.ToAscii(v ?? "") : v);
            var trigger = original?.TriggerEvent ?? "";
            var sb = new StringBuilder();
            sb.Append("MSH|^~\\&|").Append(E(settings.SendingApplication)).Append('|').Append(E(settings.SendingFacility)).Append('|')
              .Append(E(original?.Header.Get(3))).Append('|').Append(E(original?.Header.Get(4))).Append('|')
              .Append(now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)).Append("||ACK^").Append(E(trigger)).Append("^ACK|")
              .Append(E(controlId)).Append('|').Append(settings.ProcessingId).Append('|').Append(Hl7OruBuilder.Version)
              .Append(Hl7Text.SegmentTerminator);
            sb.Append("MSA|").Append(ackCode).Append('|').Append(E(original?.ControlId)).Append('|').Append(E(Truncate(text, 80)))
              .Append(Hl7Text.SegmentTerminator);
            if (errorCode != null)
                sb.Append("ERR|||").Append(errorCode).Append('^').Append(E(ErrorName(errorCode))).Append("^HL70357|E||||")
                  .Append(E(Truncate(text, 250))).Append(Hl7Text.SegmentTerminator);
            return sb.ToString();
        }

        private static string ErrorName(string code) => code switch
        {
            UnsupportedMessageType => "Unsupported message type",
            RequiredFieldMissing => "Required field missing",
            _ => "Application internal error",
        };

        private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
    }
}
