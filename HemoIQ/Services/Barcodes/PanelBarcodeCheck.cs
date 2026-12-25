using System;
using System.Collections.Generic;
using System.Linq;

namespace HemoIQ.Services.Barcodes
{
    /// <summary>The barcode cross-check for one panel import: what to prefill and what disagrees.</summary>
    public sealed class PanelBarcodeFindings
    {
        /// <summary>Lot the barcodes carry (all barcodes agree), or null.</summary>
        public string? BarcodeLot { get; init; }
        /// <summary>Expiry the barcodes carry (yyyy-MM-dd; all barcodes agree), or null.</summary>
        public string? BarcodeExpiry { get; init; }
        /// <summary>Lot to fill in because the sheet text gave none.</summary>
        public string? PrefillLot { get; init; }
        public string? PrefillExpiry { get; init; }
        /// <summary>Disagreements between the barcodes and the sheet text, or between barcodes. Never resolved automatically.</summary>
        public List<string> Mismatches { get; } = new();
        /// <summary>Agreement and reading notes for the preview.</summary>
        public List<string> Notes { get; } = new();
        public bool HasMismatch => Mismatches.Count > 0;

        /// <summary>The text for the import preview; empty when nothing was read and nothing needs saying.</summary>
        public string Summary()
        {
            var lines = new List<string>();
            if (HasMismatch)
            {
                lines.Add("BARCODE MISMATCH: check the sheet and the box before using this lot.");
                lines.AddRange(Mismatches.Select(m => "  - " + m));
            }
            lines.AddRange(Notes);
            return string.Join(Environment.NewLine, lines);
        }
    }

    /// <summary>
    /// Compares the lot and expiry decoded from barcodes with those parsed from the antigram text
    /// (or typed). A value is prefilled only where the text has none; a disagreement is listed as a
    /// mismatch and the typed or parsed value is kept. The person decides.
    /// </summary>
    public static class PanelBarcodeCheck
    {
        public static PanelBarcodeFindings Compare(BarcodeReadResult read, string? textLot, string? textExpiry)
        {
            var payloads = read.Barcodes.Select(b => b.Payload).ToList();
            var lots = payloads.Select(p => p.LotNumber).Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var expiries = payloads.Select(p => p.ExpirationDate).Where(v => v != null)
                .Select(v => v!).Distinct(StringComparer.Ordinal).ToList();

            var lot = lots.Count == 1 ? lots[0] : null;
            var expiry = expiries.Count == 1 ? expiries[0] : null;
            var textLotClean = string.IsNullOrWhiteSpace(textLot) ? null : textLot.Trim();
            var textExpiryClean = NormalizeDate(textExpiry);

            var findings = new PanelBarcodeFindings
            {
                BarcodeLot = lot,
                BarcodeExpiry = expiry,
                PrefillLot = textLotClean == null ? lot : null,
                PrefillExpiry = textExpiryClean == null ? expiry : null,
            };

            if (lots.Count > 1)
                findings.Mismatches.Add($"The barcodes carry different lots: {string.Join(", ", lots)}.");
            if (expiries.Count > 1)
                findings.Mismatches.Add($"The barcodes carry different expiry dates: {string.Join(", ", expiries)}.");
            if (lot != null && textLotClean != null && !SameLot(lot, textLotClean))
                findings.Mismatches.Add($"Lot: barcode {lot}, sheet or entry {textLotClean}.");
            if (expiry != null && textExpiryClean != null && expiry != textExpiryClean)
                findings.Mismatches.Add($"Expiry: barcode {expiry}, sheet or entry {textExpiryClean}.");

            foreach (var b in read.Barcodes)
                findings.Notes.Add($"Read {b.Format} on page {b.Page}: {b.Payload.Describe()}." +
                                   (b.Payload.Notes.Count > 0 ? " " + string.Join(" ", b.Payload.Notes) : ""));
            if (read.Barcodes.Count > 0 && lot == null && expiry == null && lots.Count <= 1 && expiries.Count <= 1)
                findings.Notes.Add("No barcode carried a lot number or expiry date.");
            if (findings.PrefillLot != null) findings.Notes.Add($"Lot {findings.PrefillLot} filled in from the barcode; confirm it against the box.");
            if (findings.PrefillExpiry != null) findings.Notes.Add($"Expiry {findings.PrefillExpiry} filled in from the barcode; confirm it against the box.");
            if (!findings.HasMismatch && lot != null && textLotClean != null)
                findings.Notes.Add("The barcode lot matches the sheet" + (expiry != null && textExpiryClean != null ? " and so does the expiry." : "."));
            findings.Notes.AddRange(read.Notes);
            return findings;
        }

        /// <summary>Lots compare ignoring case, spaces and dashes, since sheets print "LOT 12-345" and barcodes carry "12345".</summary>
        public static bool SameLot(string a, string b) =>
            string.Equals(Squash(a), Squash(b), StringComparison.OrdinalIgnoreCase);

        private static string Squash(string s) => new(s.Where(char.IsLetterOrDigit).ToArray());

        private static string? NormalizeDate(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            return DateTime.TryParse(text.Trim(), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var d)
                ? d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
                : text.Trim();
        }
    }
}
