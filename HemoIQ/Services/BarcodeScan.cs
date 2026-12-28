using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HemoIQ.Data;

namespace HemoIQ.Services
{
    /// <summary>
    /// Tells a keyboard-wedge barcode scanner from a person typing. A scanner sends its
    /// characters a few milliseconds apart and ends with Enter; a person is far slower.
    /// Feed every printable character and Enter with its timestamp; a completed scan is
    /// returned once Enter ends a fast burst of at least <see cref="MinLength"/> characters.
    /// </summary>
    public sealed class BarcodeScanBuffer
    {
        public const int MinLength = 4;
        public const int MaxLength = 128;
        /// <summary>Longest gap between two scanned characters.</summary>
        public static readonly TimeSpan MaxGap = TimeSpan.FromMilliseconds(50);

        private readonly StringBuilder _chars = new();
        private DateTime _last;

        /// <summary>True while a fast burst is in progress (callers may hide those keys from the focused control).</summary>
        public bool InBurst => _chars.Length >= 2;

        public void Reset() => _chars.Clear();

        /// <summary>Adds a typed character; a gap longer than <see cref="MaxGap"/> starts a new burst.</summary>
        public void Feed(char c, DateTime at)
        {
            if (_chars.Length > 0 && at - _last > MaxGap) _chars.Clear();
            // The GS1 group separator (FNC1) is part of a GS1 payload; other control characters end the burst.
            if (char.IsControl(c) && c != Barcodes.Gs1Parser.GroupSeparator) { _chars.Clear(); return; }
            if (_chars.Length >= MaxLength) _chars.Clear();
            _chars.Append(c);
            _last = at;
        }

        /// <summary>Enter pressed: returns the scanned text when it ended a fast burst, otherwise null.</summary>
        public string? Enter(DateTime at)
        {
            var text = _chars.ToString();
            var fast = _chars.Length > 0 && at - _last <= MaxGap;
            _chars.Clear();
            return fast && text.Length >= MinLength ? text : null;
        }
    }

    public enum BarcodeTargetKind { None, Specimen, Panel, Patient }

    public sealed record BarcodeTarget(BarcodeTargetKind Kind, string Value, int? PanelId, string Description);

    /// <summary>
    /// Finds what a scanned label refers to: a specimen accession, a panel lot, or a patient MRN,
    /// in that order. A GS1 payload (for example "(01)…(17)…(10)LOT", or the same with FNC1 group
    /// separators) is also tried as its lot number. Symbology wrappers some scanners pass through (an AIM "]C1" identifier, or
    /// Codabar A–D start/stop characters) are tried with and without, and only a value that matches
    /// a stored record is used, so an accession that really starts with "A" still matches.
    /// </summary>
    public static class BarcodeLookup
    {
        public static IEnumerable<string> Candidates(string scanned)
        {
            var raw = (scanned ?? "").Trim();
            if (raw.Length == 0) yield break;
            yield return raw;
            var v = raw;
            if (v.Length > 3 && v[0] == ']' && char.IsLetter(v[1]) && char.IsLetterOrDigit(v[2]))
            {
                v = v[3..];
                yield return v;
            }
            if (v.Length > 2 && IsCodabarGuard(v[0]) && IsCodabarGuard(v[^1]))
                yield return v[1..^1];
            // A GS1 label on a panel box (GTIN, lot, expiry): the lot (AI 10) finds the panel.
            if (Barcodes.Gs1Parser.Parse(raw) is { LotNumber: string lot } payload && (payload.IsGs1 || payload.IsIsbt128))
                yield return lot;
        }

        private static bool IsCodabarGuard(char c) => c is 'A' or 'B' or 'C' or 'D' or 'a' or 'b' or 'c' or 'd';

        public static BarcodeTarget Resolve(DatabaseService db, string scanned)
        {
            var candidates = Candidates(scanned).Distinct(StringComparer.Ordinal).ToList();
            foreach (var c in candidates)
                if (db.GetSpecimen(c) is { } s)
                    return new BarcodeTarget(BarcodeTargetKind.Specimen, s.AccessionNumber, null, $"specimen {s.AccessionNumber}");

            var panels = db.GetAllPanels();
            foreach (var c in candidates)
            {
                var lots = panels.Where(p => string.Equals(p.LotNumber?.Trim(), c, StringComparison.OrdinalIgnoreCase)).ToList();
                if (lots.Count == 0) continue;
                var panel = lots.FirstOrDefault(p => p.IsActive) ?? lots[0];
                return new BarcodeTarget(BarcodeTargetKind.Panel, c, panel.PanelId, $"panel {panel.Name} (lot {c})");
            }

            foreach (var c in candidates)
                if (db.GetPatient(c) != null || db.GetSpecimensByMrn(c).Count > 0)
                    return new BarcodeTarget(BarcodeTargetKind.Patient, c, null, $"patient MRN {c}");

            return new BarcodeTarget(BarcodeTargetKind.None, candidates.FirstOrDefault() ?? "", null,
                "no specimen, panel lot or MRN matches");
        }
    }
}
