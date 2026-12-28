using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace HemoIQ.Services.Barcodes
{
    /// <summary>
    /// Reads the ISBT 128 data structures that carry a lot number or an expiry (#28), as defined in the
    /// ISBT 128 Standard Technical Specification (ICCBBA ST-001): each starts with a two-character data
    /// identifier, the first "=" or "&amp;".
    /// <list type="bullet">
    /// <item>004 Expiration Date, <c>=&gt;cyyjjj</c> (century, year, day of the year).</item>
    /// <item>005 Expiration Date and Time, <c>&amp;&gt;cyyjjjhhmm</c>.</item>
    /// <item>017 Container Manufacturer and Catalog Number, <c>=)</c> + 10.</item>
    /// <item>018 Container Lot Number, <c>&amp;)</c> + 10 (zero-padded).</item>
    /// <item>021 Manufacturer and Catalog Number: Items Other Than Containers, <c>=-NNOOOOOOOO</c>.</item>
    /// <item>022 Lot Number: Items Other Than Containers, <c>&amp;-</c> + 10 (zero-padded).</item>
    /// </list>
    /// Red cell antigen structures (011, 012 <c>=\</c>, 013 <c>&amp;\</c>) describe a donor unit's phenotype and
    /// are recognised but not decoded: no reagent-cell vendor publishes antigram typing in them.
    /// Several structures may be concatenated (a compound message), and Code 128 scanners may add "]C0".
    /// </summary>
    public static class Isbt128Parser
    {
        private static readonly Dictionary<string, (int Length, string Name)> Structures = new(StringComparer.Ordinal)
        {
            ["=>"] = (6, "expiration date (004)"),
            ["&>"] = (10, "expiration date and time (005)"),
            ["=)"] = (10, "container manufacturer and catalog number (017)"),
            ["&)"] = (10, "container lot number (018)"),
            ["=-"] = (10, "manufacturer and catalog number (021)"),
            ["&-"] = (10, "lot number (022)"),
            ["=<"] = (8, "product code (003)"),
            ["=\\"] = (18, "red cell antigens (012)"),
            ["&\\"] = (18, "red cell antigens, Finnish (013)"),
            ["={"] = (18, "red cell antigens (011, retired)"),
        };

        /// <summary>True when the text starts with a data identifier this parser reads.</summary>
        public static bool LooksLike(string text) =>
            text.Length >= 3 && text[0] is '=' or '&' && Structures.ContainsKey(text[..2]);

        public static BarcodePayload Parse(string raw, string text)
        {
            var notes = new List<string>();
            var elements = new List<KeyValuePair<string, string>>();
            var i = 0;
            while (i < text.Length)
            {
                if (char.IsWhiteSpace(text[i])) { i++; continue; }
                if (i + 2 > text.Length || !Structures.TryGetValue(text.Substring(i, 2), out var s))
                {
                    notes.Add($"ISBT 128: unrecognized data at \"{(text.Length - i > 12 ? text.Substring(i, 12) + "…" : text[i..])}\"; the rest was not read.");
                    break;
                }
                var id = text.Substring(i, 2);
                i += 2;
                if (i + s.Length > text.Length)
                {
                    notes.Add($"ISBT 128 {s.Name} is shorter than {s.Length} characters.");
                    break;
                }
                elements.Add(new(id, text.Substring(i, s.Length)));
                i += s.Length;
            }

            string? Get(string id) => elements.Where(e => e.Key == id).Select(e => e.Value).FirstOrDefault();
            string? expiry = null;
            if (Get("&>") is string dt)
            {
                expiry = ParseCyyjjj(dt[..6]);
                if (expiry == null) notes.Add($"ISBT 128 expiration date and time \"{dt}\" is not a valid cyyjjjhhmm value.");
            }
            else if (Get("=>") is string d)
            {
                expiry = ParseCyyjjj(d);
                if (expiry == null) notes.Add($"ISBT 128 expiration date \"{d}\" is not a valid cyyjjj value.");
            }

            var lotRaw = Get("&-") ?? Get("&)");
            string? lot = null;
            if (lotRaw != null)
            {
                lot = lotRaw.TrimStart('0');
                if (lot.Length == 0) lot = lotRaw;
                if (lot.Length != lotRaw.Length)
                    notes.Add($"ISBT 128 lot \"{lotRaw}\" is zero-padded to ten characters; read as {lot}. Check it against the box.");
            }
            string? manufacturer = null, catalog = null;
            if ((Get("=-") ?? Get("=)")) is string mc)
            {
                manufacturer = mc[..2];
                catalog = mc[2..].TrimStart('0') is { Length: > 0 } c ? c : mc[2..];
            }
            if (elements.Any(e => e.Key is "=\\" or "&\\" or "={"))
                notes.Add("ISBT 128 red cell antigen data describes a donor unit and is not read as antigram typing; enter the typing from the sheet.");

            return new BarcodePayload
            {
                Raw = raw,
                IsIsbt128 = true,
                Elements = elements,
                LotNumber = lot,
                ExpirationDate = expiry,
                Manufacturer = manufacturer,
                CatalogNumber = catalog,
                Notes = notes,
            };
        }

        /// <summary>ISBT 128 cyyjjj: the last three digits of the year and the day of the year (001–366), as yyyy-MM-dd.</summary>
        public static string? ParseCyyjjj(string value)
        {
            if (value.Length != 6 || !value.All(char.IsAsciiDigit)) return null;
            var year = 2000 + int.Parse(value[..3], CultureInfo.InvariantCulture);
            var day = int.Parse(value[3..], CultureInfo.InvariantCulture);
            if (day < 1 || day > (DateTime.IsLeapYear(year) ? 366 : 365)) return null;
            return new DateTime(year, 1, 1).AddDays(day - 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
    }
}
