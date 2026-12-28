using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace HemoIQ.Services.Barcodes
{
    /// <summary>What a barcode on a panel box or antigram sheet says about the lot.</summary>
    public sealed class BarcodePayload
    {
        /// <summary>The text as decoded or scanned.</summary>
        public string Raw { get; init; } = string.Empty;
        /// <summary>True when the text was read as GS1 element strings (application identifiers).</summary>
        public bool IsGs1 { get; init; }
        /// <summary>True when the text was read as ISBT 128 data structures (#28).</summary>
        public bool IsIsbt128 { get; init; }
        /// <summary>ISBT 128 manufacturer identifier (Table W1 code), when the barcode carries one.</summary>
        public string? Manufacturer { get; init; }
        /// <summary>ISBT 128 catalog number, when the barcode carries one.</summary>
        public string? CatalogNumber { get; init; }
        /// <summary>Application identifier → value, in the order found (GS1 only).</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Elements { get; init; } = Array.Empty<KeyValuePair<string, string>>();
        /// <summary>AI 01.</summary>
        public string? Gtin { get; init; }
        /// <summary>AI 10, or a "LOT" field in plain text.</summary>
        public string? LotNumber { get; init; }
        /// <summary>AI 17 (or an "EXP" field in plain text) as yyyy-MM-dd.</summary>
        public string? ExpirationDate { get; init; }
        /// <summary>AI 21.</summary>
        public string? SerialNumber { get; init; }
        /// <summary>Problems reading the payload, such as an invalid date or an unknown identifier.</summary>
        public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();

        public bool HasLotOrExpiry => LotNumber != null || ExpirationDate != null;

        public string Describe()
        {
            var parts = new List<string>();
            if (IsIsbt128) parts.Add("ISBT 128");
            if (Gtin != null) parts.Add("GTIN " + Gtin);
            if (CatalogNumber != null) parts.Add($"catalog {CatalogNumber}" + (Manufacturer != null ? $" (manufacturer {Manufacturer})" : ""));
            if (LotNumber != null) parts.Add("lot " + LotNumber);
            if (ExpirationDate != null) parts.Add("expires " + ExpirationDate);
            if (SerialNumber != null) parts.Add("serial " + SerialNumber);
            return parts.Count == 0 || parts.Count == 1 && IsIsbt128 ? $"\"{Raw}\" (no lot or expiry found)" : string.Join(", ", parts);
        }
    }

    /// <summary>
    /// Reads GS1 element strings (GS1-128, GS1 DataMatrix, GS1 QR) and plain-text lot labels.
    /// Handles the AIM symbology prefix scanners add (]C1, ]d2, ]Q3, ]e0), the FNC1 group
    /// separator (ASCII 29) and the human-readable form "(01)…(17)…(10)…". Only GTIN (01),
    /// lot (10), expiry (17, yymmdd) and serial (21) are interpreted; other fixed-length
    /// identifiers are skipped. Decision support for reagent records, not a reagent QC check.
    /// </summary>
    public static class Gs1Parser
    {
        public const char GroupSeparator = '\u001D';

        /// <summary>Fixed-length application identifiers (data length without the AI).</summary>
        private static readonly Dictionary<string, int> FixedLength = new(StringComparer.Ordinal)
        {
            ["00"] = 18, ["01"] = 14, ["02"] = 14,
            ["11"] = 6, ["12"] = 6, ["13"] = 6, ["15"] = 6, ["16"] = 6, ["17"] = 6,
            ["20"] = 2,
        };

        /// <summary>Variable-length identifiers this parser knows, with the GS1 maximum length.</summary>
        private static readonly Dictionary<string, int> VariableLength = new(StringComparer.Ordinal)
        {
            ["10"] = 20, ["21"] = 20, ["22"] = 20, ["240"] = 30, ["241"] = 30, ["30"] = 8, ["37"] = 8,
            ["91"] = 90, ["92"] = 90, ["93"] = 90, ["94"] = 90, ["95"] = 90, ["96"] = 90, ["97"] = 90, ["98"] = 90, ["99"] = 90,
        };

        private static readonly Regex HumanReadable = new(@"^\s*(\(\d{2,4}\)[^()]*)+\s*$", RegexOptions.CultureInvariant);
        private static readonly Regex HumanElement = new(@"\((\d{2,4})\)([^()]*)", RegexOptions.CultureInvariant);
        private static readonly Regex PlainLot = new(@"(?i)\bLOT\s*(?:NO\.?|NUMBER|#)?\s*[:#=]?\s*([A-Z0-9][A-Z0-9\-\.]{1,19})", RegexOptions.CultureInvariant);
        private static readonly Regex PlainExpiry = new(@"(?i)\b(?:EXP(?:IRY|IRES|IRATION)?(?:\s*DATE)?|USE\s*BY)\s*[:#=]?\s*(\d{4}-\d{2}-\d{2}|\d{4}/\d{2}/\d{2}|\d{2}[\./]\d{2}[\./]\d{4}|\d{6})", RegexOptions.CultureInvariant);

        /// <summary>Removes an AIM symbology identifier ("]C1", "]d2", "]Q3", "]e0") and reports whether it marks GS1 data.</summary>
        public static string StripSymbologyPrefix(string text, out bool gs1Prefix)
        {
            gs1Prefix = false;
            if (text.Length > 3 && text[0] == ']' && char.IsLetter(text[1]) && char.IsLetterOrDigit(text[2]))
            {
                var id = text.Substring(1, 2);
                gs1Prefix = id is "C1" or "d2" or "Q3" or "e0" or "J1";
                return text[3..];
            }
            return text;
        }

        public static BarcodePayload Parse(string? scanned)
        {
            var raw = scanned ?? string.Empty;
            var text = StripSymbologyPrefix(raw.Trim('\r', '\n', ' '), out var gs1Prefix);
            if (text.Length > 0 && text[0] == GroupSeparator) { text = text[1..]; gs1Prefix = true; }

            // ISBT 128 (#28): data identifiers start with = or &, which GS1 element strings never do.
            if (!gs1Prefix && Isbt128Parser.LooksLike(text))
                return Isbt128Parser.Parse(raw, text);

            if (HumanReadable.IsMatch(text))
                return FromElements(raw, HumanElement.Matches(text).Select(m => new KeyValuePair<string, string>(m.Groups[1].Value, m.Groups[2].Value.Trim())), new List<string>());

            // Unbracketed element strings: trust them when the scanner said GS1, when a group separator is
            // present, or when the text starts with a 14-digit GTIN (01).
            if (gs1Prefix || text.Contains(GroupSeparator) || Regex.IsMatch(text, @"^01\d{14}"))
            {
                var notes = new List<string>();
                var elements = SplitElementString(text, notes);
                if (elements.Count > 0 || gs1Prefix) return FromElements(raw, elements, notes);
            }

            return FromPlainText(raw, text);
        }

        private static List<KeyValuePair<string, string>> SplitElementString(string text, List<string> notes)
        {
            var list = new List<KeyValuePair<string, string>>();
            var i = 0;
            while (i < text.Length)
            {
                if (text[i] == GroupSeparator) { i++; continue; }
                string? ai = null;
                foreach (var len in new[] { 2, 3, 4 })
                {
                    if (i + len > text.Length) break;
                    var candidate = text.Substring(i, len);
                    if (FixedLength.ContainsKey(candidate) || VariableLength.ContainsKey(candidate)) { ai = candidate; break; }
                }
                if (ai == null)
                {
                    notes.Add($"Unrecognized application identifier at \"{Truncate(text[i..])}\"; the rest was not read.");
                    break;
                }
                i += ai.Length;
                if (FixedLength.TryGetValue(ai, out var fixedLen))
                {
                    if (i + fixedLen > text.Length)
                    {
                        notes.Add($"({ai}) is shorter than {fixedLen} characters.");
                        break;
                    }
                    list.Add(new(ai, text.Substring(i, fixedLen)));
                    i += fixedLen;
                }
                else
                {
                    var end = text.IndexOf(GroupSeparator, i);
                    if (end < 0) end = text.Length;
                    var value = text[i..end];
                    var max = VariableLength[ai];
                    if (value.Length > max) notes.Add($"({ai}) is longer than the GS1 maximum of {max} characters.");
                    list.Add(new(ai, value));
                    i = end;
                }
            }
            return list;
        }

        private static BarcodePayload FromElements(string raw, IEnumerable<KeyValuePair<string, string>> elements, List<string> notes)
        {
            var list = elements.ToList();
            string? Get(string ai) => list.Where(e => e.Key == ai).Select(e => e.Value).FirstOrDefault(v => v.Length > 0);
            var gtin = Get("01");
            if (gtin != null && !IsValidGtin(gtin)) notes.Add($"GTIN {gtin} fails its check digit.");
            string? expiry = null;
            if (Get("17") is string yymmdd)
            {
                expiry = ParseYymmdd(yymmdd);
                if (expiry == null) notes.Add($"Expiry (17) \"{yymmdd}\" is not a valid yymmdd date.");
            }
            return new BarcodePayload
            {
                Raw = raw,
                IsGs1 = true,
                Elements = list,
                Gtin = gtin,
                LotNumber = Get("10"),
                SerialNumber = Get("21"),
                ExpirationDate = expiry,
                Notes = notes,
            };
        }

        private static BarcodePayload FromPlainText(string raw, string text)
        {
            var notes = new List<string>();
            var lot = PlainLot.Match(text) is { Success: true } lm ? lm.Groups[1].Value.TrimEnd('.', '-') : null;
            string? expiry = null;
            if (PlainExpiry.Match(text) is { Success: true } em)
            {
                expiry = ParseDate(em.Groups[1].Value);
                if (expiry == null) notes.Add($"Expiry \"{em.Groups[1].Value}\" is not a date this version reads.");
            }
            return new BarcodePayload { Raw = raw, LotNumber = lot, ExpirationDate = expiry, Notes = notes };
        }

        /// <summary>
        /// GS1 yymmdd: the century is the one that puts the year within -50/+49 years of
        /// <paramref name="today"/> (GS1 General Specifications 7.12); day 00 means the last day of the month.
        /// </summary>
        public static string? ParseYymmdd(string value, DateTime? today = null)
        {
            if (value.Length != 6 || !value.All(char.IsAsciiDigit)) return null;
            var yy = int.Parse(value[..2], CultureInfo.InvariantCulture);
            var mm = int.Parse(value.Substring(2, 2), CultureInfo.InvariantCulture);
            var dd = int.Parse(value.Substring(4, 2), CultureInfo.InvariantCulture);
            if (mm < 1 || mm > 12) return null;
            var current = (today ?? DateTime.Today).Year;
            var year = current / 100 * 100 + yy;
            if (year - current > 49) year -= 100;
            else if (current - year > 50) year += 100;
            if (dd == 0) dd = DateTime.DaysInMonth(year, mm);
            if (dd > DateTime.DaysInMonth(year, mm)) return null;
            return new DateTime(year, mm, dd).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        private static string? ParseDate(string value)
        {
            if (value.Length == 6) return ParseYymmdd(value);
            var formats = new[] { "yyyy-MM-dd", "yyyy/MM/dd", "dd.MM.yyyy", "dd/MM/yyyy" };
            return DateTime.TryParseExact(value, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : null;
        }

        /// <summary>GS1 mod-10 check digit over a GTIN-8/12/13/14.</summary>
        public static bool IsValidGtin(string gtin)
        {
            if (gtin.Length is not (8 or 12 or 13 or 14) || !gtin.All(char.IsAsciiDigit)) return false;
            var sum = 0;
            for (var i = 0; i < gtin.Length - 1; i++)
            {
                var digit = gtin[gtin.Length - 2 - i] - '0';
                sum += i % 2 == 0 ? digit * 3 : digit;
            }
            return (10 - sum % 10) % 10 == gtin[^1] - '0';
        }

        private static string Truncate(string s) => s.Length <= 12 ? s : s[..12] + "…";
    }
}
