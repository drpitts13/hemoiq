using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HemoIQ.Models
{
    /// <summary>The parts of the Clinical Identification report a laboratory can arrange (item #37).</summary>
    public enum ReportSection
    {
        Patient,
        Specimen,
        Panels,
        Reactions,
        Analysis,
        FinalIdentification,
        Comments,
        History,
        Signatures,
    }

    /// <summary>A section and whether it is printed.</summary>
    public sealed record ReportSectionChoice(ReportSection Section, bool Enabled)
    {
        public bool Mandatory => ReportTemplate.IsMandatory(Section);
        public string Label => ReportTemplate.Label(Section);
    }

    /// <summary>
    /// The laboratory's report layout: header lines, an optional logo, footer text, and which
    /// sections the Clinical Identification report prints and in what order. Stored as plain
    /// <see cref="LabSettings"/> values so it is saved, exported and imported with the Preferences.
    /// <para>Regulatory content cannot be turned off: the patient identifiers (Patient section),
    /// the final identification with who confirmed and reviewed it (Final identification section),
    /// the decision-support disclaimer, and the report version and amendment status (both always
    /// in the fixed report header).</para>
    /// </summary>
    public static class ReportTemplate
    {
        public const int MaxAddressLength = 200;
        public const int MaxAccreditationLength = 80;
        public const int MaxPhoneLength = 40;
        public const int MaxFooterLength = 400;

        /// <summary>Audit action for a change to the report layout (Preferences save or import).</summary>
        public const string AuditAction = "update_report_template";

        /// <summary>The order used when a laboratory has not arranged the sections.</summary>
        public static readonly IReadOnlyList<ReportSection> DefaultOrder =
        [
            ReportSection.Patient, ReportSection.Specimen, ReportSection.Comments, ReportSection.Panels,
            ReportSection.Reactions, ReportSection.FinalIdentification, ReportSection.Analysis,
            ReportSection.History, ReportSection.Signatures,
        ];

        /// <summary>Sections that are always printed (they may be moved, not removed).</summary>
        public static readonly IReadOnlyList<ReportSection> MandatorySections =
            [ReportSection.Patient, ReportSection.FinalIdentification];

        public static bool IsMandatory(ReportSection section) => MandatorySections.Contains(section);

        public static string Label(ReportSection section) => section switch
        {
            ReportSection.Patient => "Patient identifiers and record",
            ReportSection.Specimen => "Specimen details",
            ReportSection.Panels => "Panels used",
            ReportSection.Reactions => "Reactions (antigram and grades)",
            ReportSection.Analysis => "Analysis (decision support)",
            ReportSection.FinalIdentification => "Final identification",
            ReportSection.Comments => "Comments",
            ReportSection.History => "Patient history and timeline",
            ReportSection.Signatures => "Signature lines",
            _ => section.ToString(),
        };

        public static string DefaultSectionsText => Format(DefaultOrder.Select(s => new ReportSectionChoice(s, true)));

        /// <summary>"Patient,Specimen,-Panels,…": the order, with a leading minus for a section that is not printed.</summary>
        public static string Format(IEnumerable<ReportSectionChoice> choices) =>
            string.Join(",", choices.Select(c => (c.Enabled || c.Mandatory ? "" : "-") + c.Section));

        /// <summary>
        /// Reads a sections text leniently (for settings.json): unknown or repeated names are dropped,
        /// sections it leaves out are added at their default place, enabled, and mandatory sections are
        /// always enabled.
        /// </summary>
        public static List<ReportSectionChoice> Parse(string? text)
        {
            var result = new List<ReportSectionChoice>();
            foreach (var raw in (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var disabled = raw.StartsWith('-');
                var name = disabled ? raw[1..].Trim() : raw;
                if (!Enum.TryParse<ReportSection>(name, ignoreCase: false, out var section) || !Enum.IsDefined(section)) continue;
                if (result.Any(c => c.Section == section)) continue;
                result.Add(new ReportSectionChoice(section, !disabled || IsMandatory(section)));
            }
            foreach (var section in DefaultOrder)
            {
                if (result.Any(c => c.Section == section)) continue;
                var at = InsertionIndex(result, section);
                result.Insert(at, new ReportSectionChoice(section, true));
            }
            return result;
        }

        /// <summary>
        /// Reads a sections text strictly (for an imported Preferences file): every name must be a
        /// known section, listed once; a mandatory section cannot be turned off. Missing sections
        /// are added enabled.
        /// </summary>
        public static bool TryParse(string? text, out List<ReportSectionChoice> choices, out string? problem)
        {
            choices = new List<ReportSectionChoice>();
            problem = null;
            var seen = new HashSet<ReportSection>();
            foreach (var raw in (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var disabled = raw.StartsWith('-');
                var name = disabled ? raw[1..].Trim() : raw;
                if (!Enum.TryParse<ReportSection>(name, ignoreCase: false, out var section) || !Enum.IsDefined(section))
                {
                    problem = $"'{name}' is not a report section (use {string.Join(", ", Enum.GetNames<ReportSection>())})";
                    return false;
                }
                if (!seen.Add(section))
                {
                    problem = $"{section} is listed twice";
                    return false;
                }
                if (disabled && IsMandatory(section))
                {
                    problem = $"{section} is required on every report and cannot be turned off";
                    return false;
                }
            }
            choices = Parse(text);
            return true;
        }

        private static int InsertionIndex(List<ReportSectionChoice> current, ReportSection section)
        {
            var defaultIndex = DefaultOrder.ToList().IndexOf(section);
            // After the last section that comes before it in the default order.
            for (var i = current.Count - 1; i >= 0; i--)
                if (DefaultOrder.ToList().IndexOf(current[i].Section) < defaultIndex) return i + 1;
            return 0;
        }

        /// <summary>The sections printed, in order.</summary>
        public static IReadOnlyList<ReportSection> PrintedSections(LabSettings settings) =>
            Parse(settings.ReportSections).Where(c => c.Enabled).Select(c => c.Section).ToList();

        /// <summary>The template values that change a printed report, for the audit trail.</summary>
        public static object Snapshot(LabSettings s) => new
        {
            s.LabName,
            s.Department,
            s.ReportAddress,
            s.ReportAccreditation,
            s.ReportPhone,
            s.ReportFooter,
            ReportSections = Format(Parse(s.ReportSections)),
            s.ReportLogoFile,
        };

        public static string SnapshotJson(LabSettings s) => JsonSerializer.Serialize(Snapshot(s));

        /// <summary>
        /// A short version that changes whenever anything printed by the template changes (the logo
        /// file name carries a hash of the image). Recorded with every issued report.
        /// </summary>
        public static string Version(LabSettings s) =>
            "T-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(SnapshotJson(s))))[..8];

        /// <summary>The header lines under the lab name: department, address, accreditation and phone, when recorded.</summary>
        public static IReadOnlyList<string> HeaderLines(LabSettings s)
        {
            var lines = new List<string>();
            if (!string.IsNullOrWhiteSpace(s.Department)) lines.Add(s.Department.Trim());
            foreach (var line in (s.ReportAddress ?? "").Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                lines.Add(line);
            var contact = new List<string>();
            if (!string.IsNullOrWhiteSpace(s.ReportAccreditation)) contact.Add(s.ReportAccreditation.Trim());
            if (!string.IsNullOrWhiteSpace(s.ReportPhone)) contact.Add("Phone " + s.ReportPhone.Trim());
            if (contact.Count > 0) lines.Add(string.Join("   ", contact));
            return lines;
        }

        /// <summary>Footer lines (blank lines dropped).</summary>
        public static IReadOnlyList<string> FooterLines(LabSettings s) =>
            (s.ReportFooter ?? "").Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        /// <summary>Keeps the template values within their limits (called from <see cref="LabSettings.Clamp"/>).</summary>
        public static void Clamp(LabSettings s)
        {
            s.ReportAddress = Limit(s.ReportAddress, MaxAddressLength);
            s.ReportAccreditation = Limit(s.ReportAccreditation, MaxAccreditationLength);
            s.ReportPhone = Limit(s.ReportPhone, MaxPhoneLength);
            s.ReportFooter = Limit(s.ReportFooter, MaxFooterLength);
            s.ReportSections = Format(Parse(s.ReportSections));
            var logo = (s.ReportLogoFile ?? "").Trim();
            // Only a bare file name in the data folder; anything else (a path) is dropped.
            s.ReportLogoFile = logo.Length == 0 || logo.IndexOfAny(['/', '\\', ':']) >= 0 || logo.Contains("..", StringComparison.Ordinal)
                ? "" : logo;
        }

        private static string Limit(string? text, int max)
        {
            var t = (text ?? "").Trim();
            return t.Length <= max ? t : t[..max];
        }
    }
}
