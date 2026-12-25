using System.Collections.Generic;
using System.Linq;
using System.Text;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>
    /// A sample Clinical Identification layout for the Preferences preview: the real header and
    /// footer with one placeholder block per printed section, in the template's order.
    /// </summary>
    public static class ReportTemplatePreview
    {
        private static readonly Dictionary<ReportSection, string[]> Samples = new()
        {
            [ReportSection.Patient] = ["Accession: 2026-0001        Type: serum      Date: 2026-01-15", "MRN: 000123", "Patient: DOE, JANE  (sample)"],
            [ReportSection.Specimen] = ["Investigation status: …", "Collected: …   Received: …   Expires: …", "Phenotype / DAT / transfusion / pregnancy …"],
            [ReportSection.Comments] = ["Notes: specimen notes, when recorded"],
            [ReportSection.Panels] = ["PANELS USED (1)", "  Panel name   Lot: …   Vendor: …   Expires: …   Runs: 1"],
            [ReportSection.Reactions] = ["Panel: …   Lot: …", "Cell   D   C   E   c   e  …   IS   37   AHG  CC", "1      +   +   0   0   +  …   0    0    2+   NT"],
            [ReportSection.FinalIdentification] = ["INTERPRETATION", "FINAL IDENTIFICATION (confirmed)", "  anti-E", "  Confirmed by … on …", "  Supervisor reviewed by … on …"],
            [ReportSection.Analysis] = ["Analyzer suspected (for reference) … rule-outs, separation, suggestions", "(decision support, not a diagnosis)"],
            [ReportSection.History] = ["Patient history (other specimens) …", "INVESTIGATION TIMELINE …"],
            [ReportSection.Signatures] = ["Technologist: _______________  Date: ________", "Supervisor:   _______________  Date: ________"],
        };

        public static string Build(LabSettings settings, bool hasLogo)
        {
            var sb = new StringBuilder();
            sb.AppendLine(SoftwareIdentity.ProductName + "  (intended-use and decision-support statement, always printed)");
            sb.AppendLine();
            if (hasLogo) sb.AppendLine("[logo, top right]");
            sb.AppendLine(settings.LabName.ToUpperInvariant());
            foreach (var line in ReportTemplate.HeaderLines(settings)) sb.AppendLine(line);
            sb.AppendLine("ANTIBODY IDENTIFICATION WORKSHEET");
            sb.AppendLine(new string('=', 60));
            sb.AppendLine("(amendment status, software version, report layout " + ReportTemplate.Version(settings) + ")");
            foreach (var section in ReportTemplate.PrintedSections(settings))
            {
                sb.AppendLine();
                sb.AppendLine($"── {ReportTemplate.Label(section)} ──");
                foreach (var line in Samples[section]) sb.AppendLine(line);
            }
            var footer = ReportTemplate.FooterLines(settings);
            if (footer.Count > 0)
            {
                sb.AppendLine();
                foreach (var line in footer) sb.AppendLine(line);
            }
            var hidden = ReportTemplate.Parse(settings.ReportSections).Where(c => !c.Enabled).Select(c => c.Label).ToList();
            if (hidden.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Not printed: " + string.Join(", ", hidden));
            }
            return sb.ToString();
        }
    }
}
