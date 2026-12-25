using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;

namespace HemoIQ.Services
{
    /// <summary>
    /// One worksheet to write: its tab name and rows. A cell is a <see cref="string"/>, a number
    /// (int, long, double, decimal) or null (left empty). When <see cref="BoldHeader"/> is true the
    /// first row is written bold.
    /// </summary>
    public sealed record XlsxWorksheet(string Name, IReadOnlyList<IReadOnlyList<object?>> Rows, bool BoldHeader = true);

    /// <summary>
    /// Writes a minimal valid SpreadsheetML (.xlsx) package with <see cref="System.IO.Compression"/>:
    /// content types, package and workbook relationships, the workbook, a style sheet (normal and
    /// bold), and one worksheet part per sheet. Strings are written inline (no shared-string part),
    /// numbers with the invariant culture. No extra package is needed; <see cref="XlsxGridReader"/>
    /// reads the result back.
    /// </summary>
    public static class XlsxWriter
    {
        private const string MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private const string PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";

        /// <summary>Excel's limit on a sheet name.</summary>
        public const int MaxSheetNameLength = 31;

        /// <summary>The parts every package written here contains (worksheets are numbered from 1).</summary>
        public static readonly IReadOnlyList<string> RequiredParts =
        [
            "[Content_Types].xml", "_rels/.rels", "xl/workbook.xml", "xl/_rels/workbook.xml.rels", "xl/styles.xml",
        ];

        public static void Write(string path, IReadOnlyList<XlsxWorksheet> sheets)
        {
            var bytes = ToBytes(sheets);
            File.WriteAllBytes(path, bytes);
        }

        public static byte[] ToBytes(IReadOnlyList<XlsxWorksheet> sheets)
        {
            ArgumentNullException.ThrowIfNull(sheets);
            if (sheets.Count == 0) throw new ArgumentException("A workbook needs at least one worksheet.", nameof(sheets));
            var names = UniqueSheetNames(sheets.Select(s => s.Name).ToList());

            using var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                AddPart(zip, "[Content_Types].xml", w => ContentTypes(w, sheets.Count));
                AddPart(zip, "_rels/.rels", PackageRels);
                AddPart(zip, "xl/workbook.xml", w => Workbook(w, names));
                AddPart(zip, "xl/_rels/workbook.xml.rels", w => WorkbookRels(w, sheets.Count));
                AddPart(zip, "xl/styles.xml", Styles);
                for (var i = 0; i < sheets.Count; i++)
                {
                    var sheet = sheets[i];
                    AddPart(zip, $"xl/worksheets/sheet{i + 1}.xml", w => Worksheet(w, sheet));
                }
            }
            return ms.ToArray();
        }

        /// <summary>
        /// Excel refuses a sheet name that is blank, longer than 31 characters, repeats another
        /// (ignoring case) or contains : \ / ? * [ ]. Such names are cleaned and made unique.
        /// </summary>
        public static List<string> UniqueSheetNames(IReadOnlyList<string> requested)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<string>();
            for (var i = 0; i < requested.Count; i++)
            {
                var name = new string((requested[i] ?? "").Where(c => ":\\/?*[]".IndexOf(c) < 0 && !char.IsControl(c)).ToArray())
                    .Trim().Trim('\'');
                if (name.Length == 0) name = $"Sheet{i + 1}";
                if (name.Length > MaxSheetNameLength) name = name[..MaxSheetNameLength];
                var candidate = name;
                for (var n = 2; !used.Add(candidate); n++)
                {
                    var suffix = $" ({n})";
                    candidate = (name.Length + suffix.Length > MaxSheetNameLength
                        ? name[..(MaxSheetNameLength - suffix.Length)] : name) + suffix;
                }
                result.Add(candidate);
            }
            return result;
        }

        /// <summary>The column letters of a zero-based column index (0 → A, 26 → AA).</summary>
        public static string ColumnName(int index)
        {
            if (index < 0) throw new ArgumentOutOfRangeException(nameof(index));
            var sb = new StringBuilder();
            for (var n = index + 1; n > 0; n = (n - 1) / 26)
                sb.Insert(0, (char)('A' + (n - 1) % 26));
            return sb.ToString();
        }

        private static void AddPart(ZipArchive zip, string name, Action<XmlWriter> write)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using var stream = entry.Open();
            using var xml = XmlWriter.Create(stream, new XmlWriterSettings
            {
                Encoding = new UTF8Encoding(false),
                Indent = false,
            });
            xml.WriteStartDocument(true);
            write(xml);
            xml.WriteEndDocument();
        }

        private static void ContentTypes(XmlWriter w, int sheetCount)
        {
            const string ns = "http://schemas.openxmlformats.org/package/2006/content-types";
            w.WriteStartElement("Types", ns);
            Default(w, ns, "rels", "application/vnd.openxmlformats-package.relationships+xml");
            Default(w, ns, "xml", "application/xml");
            Override(w, ns, "/xl/workbook.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml");
            Override(w, ns, "/xl/styles.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml");
            for (var i = 1; i <= sheetCount; i++)
                Override(w, ns, $"/xl/worksheets/sheet{i}.xml",
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml");
            w.WriteEndElement();

            static void Default(XmlWriter w, string ns, string ext, string type)
            {
                w.WriteStartElement("Default", ns);
                w.WriteAttributeString("Extension", ext);
                w.WriteAttributeString("ContentType", type);
                w.WriteEndElement();
            }

            static void Override(XmlWriter w, string ns, string part, string type)
            {
                w.WriteStartElement("Override", ns);
                w.WriteAttributeString("PartName", part);
                w.WriteAttributeString("ContentType", type);
                w.WriteEndElement();
            }
        }

        private static void PackageRels(XmlWriter w)
        {
            w.WriteStartElement("Relationships", PackageRelNs);
            Relationship(w, "rId1", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument", "xl/workbook.xml");
            w.WriteEndElement();
        }

        private static void WorkbookRels(XmlWriter w, int sheetCount)
        {
            w.WriteStartElement("Relationships", PackageRelNs);
            for (var i = 1; i <= sheetCount; i++)
                Relationship(w, $"rId{i}", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet",
                    $"worksheets/sheet{i}.xml");
            Relationship(w, $"rId{sheetCount + 1}", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles",
                "styles.xml");
            w.WriteEndElement();
        }

        private static void Relationship(XmlWriter w, string id, string type, string target)
        {
            w.WriteStartElement("Relationship", PackageRelNs);
            w.WriteAttributeString("Id", id);
            w.WriteAttributeString("Type", type);
            w.WriteAttributeString("Target", target);
            w.WriteEndElement();
        }

        private static void Workbook(XmlWriter w, IReadOnlyList<string> names)
        {
            w.WriteStartElement("workbook", MainNs);
            w.WriteAttributeString("xmlns", "r", null, RelNs);
            w.WriteStartElement("sheets", MainNs);
            for (var i = 0; i < names.Count; i++)
            {
                w.WriteStartElement("sheet", MainNs);
                w.WriteAttributeString("name", names[i]);
                w.WriteAttributeString("sheetId", (i + 1).ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("id", RelNs, $"rId{i + 1}");
                w.WriteEndElement();
            }
            w.WriteEndElement();
            w.WriteEndElement();
        }

        /// <summary>Style 0 is normal text, style 1 is bold.</summary>
        private static void Styles(XmlWriter w)
        {
            w.WriteStartElement("styleSheet", MainNs);
            w.WriteStartElement("fonts", MainNs);
            w.WriteAttributeString("count", "2");
            Font(w, bold: false);
            Font(w, bold: true);
            w.WriteEndElement();
            w.WriteStartElement("fills", MainNs);
            w.WriteAttributeString("count", "2");
            foreach (var pattern in new[] { "none", "gray125" })
            {
                w.WriteStartElement("fill", MainNs);
                w.WriteStartElement("patternFill", MainNs);
                w.WriteAttributeString("patternType", pattern);
                w.WriteEndElement();
                w.WriteEndElement();
            }
            w.WriteEndElement();
            w.WriteStartElement("borders", MainNs);
            w.WriteAttributeString("count", "1");
            w.WriteStartElement("border", MainNs);
            foreach (var side in new[] { "left", "right", "top", "bottom", "diagonal" })
            {
                w.WriteStartElement(side, MainNs);
                w.WriteEndElement();
            }
            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteStartElement("cellStyleXfs", MainNs);
            w.WriteAttributeString("count", "1");
            Xf(w, 0, applyFont: false);
            w.WriteEndElement();
            w.WriteStartElement("cellXfs", MainNs);
            w.WriteAttributeString("count", "2");
            Xf(w, 0, applyFont: false, xfId: true);
            Xf(w, 1, applyFont: true, xfId: true);
            w.WriteEndElement();
            w.WriteStartElement("cellStyles", MainNs);
            w.WriteAttributeString("count", "1");
            w.WriteStartElement("cellStyle", MainNs);
            w.WriteAttributeString("name", "Normal");
            w.WriteAttributeString("xfId", "0");
            w.WriteAttributeString("builtinId", "0");
            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteEndElement();

            static void Font(XmlWriter w, bool bold)
            {
                w.WriteStartElement("font", MainNs);
                if (bold)
                {
                    w.WriteStartElement("b", MainNs);
                    w.WriteEndElement();
                }
                w.WriteStartElement("sz", MainNs);
                w.WriteAttributeString("val", "11");
                w.WriteEndElement();
                w.WriteStartElement("name", MainNs);
                w.WriteAttributeString("val", "Calibri");
                w.WriteEndElement();
                w.WriteEndElement();
            }

            static void Xf(XmlWriter w, int fontId, bool applyFont, bool xfId = false)
            {
                w.WriteStartElement("xf", MainNs);
                w.WriteAttributeString("numFmtId", "0");
                w.WriteAttributeString("fontId", fontId.ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("fillId", "0");
                w.WriteAttributeString("borderId", "0");
                if (xfId) w.WriteAttributeString("xfId", "0");
                if (applyFont) w.WriteAttributeString("applyFont", "1");
                w.WriteEndElement();
            }
        }

        private static void Worksheet(XmlWriter w, XlsxWorksheet sheet)
        {
            w.WriteStartElement("worksheet", MainNs);
            w.WriteStartElement("sheetData", MainNs);
            for (var r = 0; r < sheet.Rows.Count; r++)
            {
                var row = sheet.Rows[r];
                var rowNumber = (r + 1).ToString(CultureInfo.InvariantCulture);
                w.WriteStartElement("row", MainNs);
                w.WriteAttributeString("r", rowNumber);
                var bold = sheet.BoldHeader && r == 0;
                for (var c = 0; c < row.Count; c++)
                {
                    var value = row[c];
                    if (value == null) continue;
                    w.WriteStartElement("c", MainNs);
                    w.WriteAttributeString("r", ColumnName(c) + rowNumber);
                    if (bold) w.WriteAttributeString("s", "1");
                    if (TryNumber(value, out var number))
                    {
                        w.WriteElementString("v", MainNs, number);
                    }
                    else
                    {
                        w.WriteAttributeString("t", "inlineStr");
                        w.WriteStartElement("is", MainNs);
                        w.WriteStartElement("t", MainNs);
                        var text = CleanText(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");
                        if (text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1])))
                            w.WriteAttributeString("xml", "space", null, "preserve");
                        w.WriteString(text);
                        w.WriteEndElement();
                        w.WriteEndElement();
                    }
                    w.WriteEndElement();
                }
                w.WriteEndElement();
            }
            w.WriteEndElement();
            w.WriteEndElement();
        }

        private static bool TryNumber(object value, out string text)
        {
            switch (value)
            {
                case int i: text = i.ToString(CultureInfo.InvariantCulture); return true;
                case long l: text = l.ToString(CultureInfo.InvariantCulture); return true;
                case decimal m: text = m.ToString(CultureInfo.InvariantCulture); return true;
                case double d when double.IsFinite(d): text = d.ToString("R", CultureInfo.InvariantCulture); return true;
                case float f when float.IsFinite(f): text = ((double)f).ToString("R", CultureInfo.InvariantCulture); return true;
                default: text = ""; return false;
            }
        }

        /// <summary>XML 1.0 cannot carry most control characters; they are dropped (tab and line breaks are kept).</summary>
        private static string CleanText(string text) =>
            text.Any(c => char.IsControl(c) && c is not '\t' and not '\n' and not '\r')
                ? new string(text.Where(c => !char.IsControl(c) || c is '\t' or '\n' or '\r').ToArray())
                : text;
    }
}
