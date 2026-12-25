using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>Customizable report templates (#37): section order, required content, the logo, the PDF, and the audit trail.</summary>
[Collection("PersistentDatabase")]
public class ReportTemplateTests
{
    private static SettingsProvider Provider(Action<LabSettings> configure)
    {
        var s = LabSettings.CreateDefault();
        configure(s);
        s.Clamp();
        return new SettingsProvider { Current = s };
    }

    private static string Report(IsolatedDatabase iso, SettingsProvider settings, string accession) =>
        new ReportService(iso.Db, settings).GeneratePreviewText(ReportType.ClinicalIdentification, accession);

    private static void Seed(IsolatedDatabase iso, string accession, bool confirm = true)
    {
        iso.Db.AddSpecimen(accession, "serum", null);
        iso.Db.UpdateSpecimenMrn(accession, "MRN-77");
        iso.Db.UpdateSpecimen(accession, "serum", null, notes: "Hemolyzed on receipt");
        if (confirm) iso.Db.SetSpecimenFinalCall(accession, "anti-E", "Antigen-negative blood", "DP");
    }

    private static string TempFile(string ext) => Path.Combine(TestDataRoot.Path, $"tpl_{Guid.NewGuid():N}.{ext}");

    private static string WritePng(int width = 40, int height = 20)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4) { pixels[i] = 200; pixels[i + 3] = 255; }
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var path = TempFile("png");
        using (var stream = File.Create(path)) encoder.Save(stream);
        return path;
    }

    // ── Sections ──

    [Fact]
    public void Parse_KeepsOrder_FillsMissingSections_AndNeverDisablesMandatoryOnes()
    {
        var choices = ReportTemplate.Parse("Signatures,-Patient,-Analysis,Bogus,Signatures");
        Assert.Equal(ReportSection.Signatures, choices[0].Section);
        Assert.Equal(Enum.GetValues<ReportSection>().Length, choices.Count);
        Assert.True(choices.Single(c => c.Section == ReportSection.Patient).Enabled);
        Assert.False(choices.Single(c => c.Section == ReportSection.Analysis).Enabled);
        Assert.True(choices.Single(c => c.Section == ReportSection.FinalIdentification).Enabled);
        Assert.Equal(choices, ReportTemplate.Parse(ReportTemplate.Format(choices)));
    }

    [Theory]
    [InlineData("Patient,Nonsense", "not a report section")]
    [InlineData("Patient,Patient", "listed twice")]
    [InlineData("-FinalIdentification", "cannot be turned off")]
    [InlineData("-Patient", "cannot be turned off")]
    public void TryParse_RefusesUnknownRepeatedAndDisabledMandatorySections(string text, string problem)
    {
        Assert.False(ReportTemplate.TryParse(text, out _, out var why));
        Assert.Contains(problem, why);
    }

    [Fact]
    public void DefaultTemplate_PrintsEverySection_InTheDefaultOrder()
    {
        using var iso = new IsolatedDatabase();
        Seed(iso, "TPL-1");
        var text = Report(iso, Provider(_ => { }), "TPL-1");
        var markers = new[] { "Accession: TPL-1", "Investigation status:", "Notes: Hemolyzed", "INTERPRETATION",
            "Analyzer suspected", "INVESTIGATION TIMELINE", "Technologist: ____" };
        var positions = markers.Select(m => text.IndexOf(m, StringComparison.Ordinal)).ToList();
        Assert.All(positions, p => Assert.True(p >= 0));
        Assert.Equal(positions.OrderBy(p => p), positions);
    }

    [Fact]
    public void SectionOrder_FollowsTheTemplate()
    {
        using var iso = new IsolatedDatabase();
        Seed(iso, "TPL-2");
        var settings = Provider(s => s.ReportSections = "FinalIdentification,Signatures,Patient,Specimen,Comments,Panels,Reactions,Analysis,History");
        var text = Report(iso, settings, "TPL-2");
        var final = text.IndexOf("FINAL IDENTIFICATION (confirmed)", StringComparison.Ordinal);
        var signature = text.IndexOf("Technologist: ____", StringComparison.Ordinal);
        var patient = text.IndexOf("Accession: TPL-2", StringComparison.Ordinal);
        Assert.True(final >= 0 && final < signature && signature < patient);
    }

    [Fact]
    public void DisabledSections_AreLeftOut_ButRequiredContentIsAlwaysPrinted()
    {
        using var iso = new IsolatedDatabase();
        Seed(iso, "TPL-3");
        var settings = Provider(s => s.ReportSections = "-Patient,-FinalIdentification,-Specimen,-Comments,-Panels,-Reactions,-Analysis,-History,-Signatures");
        var text = Report(iso, settings, "TPL-3");

        Assert.DoesNotContain("Investigation status:", text);
        Assert.DoesNotContain("Notes: Hemolyzed", text);
        Assert.DoesNotContain("INVESTIGATION TIMELINE", text);
        Assert.DoesNotContain("Technologist: ____", text);
        Assert.DoesNotContain("Analyzer suspected", text);
        // Required: patient identifiers, the final ID and who confirmed it, the disclaimer, the versions.
        Assert.Contains("Accession: TPL-3", text);
        Assert.Contains("MRN: MRN-77", text);
        Assert.Contains("FINAL IDENTIFICATION (confirmed)", text);
        Assert.Contains("Confirmed by DP", text);
        Assert.Contains("INTENDED USE:", text);
        Assert.Contains("Software ", text);
        Assert.Contains("Report layout " + ReportTemplate.Version(settings.Current), text);
    }

    [Fact]
    public void AnUnconfirmedReport_SaysSo_InTheRequiredFinalIdentificationSection()
    {
        using var iso = new IsolatedDatabase();
        Seed(iso, "TPL-4", confirm: false);
        var text = Report(iso, Provider(s => s.ReportSections = "-Analysis"), "TPL-4");
        Assert.Contains("FINAL IDENTIFICATION: not confirmed", text);
        Assert.Contains("decision support", text);
    }

    [Fact]
    public void HeaderAndFooter_ArePrinted()
    {
        using var iso = new IsolatedDatabase();
        Seed(iso, "TPL-5");
        var settings = Provider(s =>
        {
            s.LabName = "Mercy Reference Lab";
            s.ReportAddress = "1 Main St\nSpringfield";
            s.ReportAccreditation = "CLIA 99D1234567";
            s.ReportPhone = "555-0100";
            s.ReportFooter = "Questions: call the blood bank.";
        });
        var text = Report(iso, settings, "TPL-5");
        var lab = text.IndexOf("MERCY REFERENCE LAB", StringComparison.Ordinal);
        Assert.True(lab >= 0);
        Assert.True(text.IndexOf("Springfield", StringComparison.Ordinal) > lab);
        Assert.Contains("CLIA 99D1234567   Phone 555-0100", text);
        Assert.EndsWith("Questions: call the blood bank.", text.TrimEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public void Version_ChangesWithTheTemplate_AndIsStable()
    {
        var a = LabSettings.CreateDefault();
        var b = LabSettings.CreateDefault();
        Assert.Equal(ReportTemplate.Version(a), ReportTemplate.Version(b));
        b.ReportFooter = "x";
        Assert.NotEqual(ReportTemplate.Version(a), ReportTemplate.Version(b));
        b.ReportFooter = "";
        b.ReportSections = "-Signatures";
        Assert.NotEqual(ReportTemplate.Version(a), ReportTemplate.Version(b));
        Assert.StartsWith("T-", ReportTemplate.Version(a));
    }

    [Fact]
    public void Clamp_LimitsLengths_AndDropsALogoPath()
    {
        var s = LabSettings.CreateDefault();
        s.ReportFooter = new string('f', 1000);
        s.ReportLogoFile = @"C:\temp\logo.png";
        s.ReportSections = "Nonsense";
        s.Clamp();
        Assert.Equal(ReportTemplate.MaxFooterLength, s.ReportFooter.Length);
        Assert.Equal("", s.ReportLogoFile);
        Assert.Equal(ReportTemplate.DefaultSectionsText, s.ReportSections);
    }

    [Fact]
    public void Preview_ListsPrintedSectionsInOrder_AndNamesHiddenOnes()
    {
        var s = LabSettings.CreateDefault();
        s.ReportSections = "Signatures,Patient,-History";
        var text = ReportTemplatePreview.Build(s, hasLogo: true);
        Assert.True(text.IndexOf(ReportTemplate.Label(ReportSection.Signatures), StringComparison.Ordinal)
                    < text.IndexOf(ReportTemplate.Label(ReportSection.Patient), StringComparison.Ordinal));
        Assert.Contains("Not printed: " + ReportTemplate.Label(ReportSection.History), text);
        Assert.Contains("[logo", text);
    }

    // ── Logo ──

    [Fact]
    public void Logo_IsCopiedIntoTheDataFolder_UnderAContentName()
    {
        var folder = Path.Combine(TestDataRoot.Path, "logo_" + Guid.NewGuid().ToString("N"));
        var source = WritePng();
        var name = ReportLogo.Import(source, folder);
        Assert.StartsWith(ReportLogo.FilePrefix, name);
        Assert.EndsWith(".png", name);
        Assert.True(File.Exists(Path.Combine(folder, name)));
        Assert.Equal(name, ReportLogo.Import(source, folder)); // same image, same name
        File.Delete(source);
        var settings = LabSettings.CreateDefault();
        settings.ReportLogoFile = name;
        Assert.Equal(Path.Combine(folder, name), ReportLogo.Resolve(settings, folder)); // the original is not needed
    }

    [Fact]
    public void Logo_RefusesNonImagesAndLargeFiles()
    {
        var folder = Path.Combine(TestDataRoot.Path, "logo_" + Guid.NewGuid().ToString("N"));
        var text = TempFile("png");
        File.WriteAllText(text, "not an image");
        Assert.Contains("PNG or JPEG", Assert.Throws<ArgumentException>(() => ReportLogo.Import(text, folder)).Message);

        var big = TempFile("jpg");
        var bytes = new byte[ReportLogo.MaxBytes + 1];
        bytes[0] = 0xFF; bytes[1] = 0xD8; bytes[2] = 0xFF;
        File.WriteAllBytes(big, bytes);
        Assert.Contains("limit", Assert.Throws<ArgumentException>(() => ReportLogo.Import(big, folder)).Message);
        Assert.False(Directory.Exists(folder) && Directory.EnumerateFiles(folder).Any());
    }

    [Fact]
    public void Logo_MissingFile_ResolvesToNull()
    {
        var settings = LabSettings.CreateDefault();
        settings.ReportLogoFile = "report-logo-missing.png";
        Assert.Null(ReportLogo.Resolve(settings, TestDataRoot.Path));
    }

    // ── PDF and audit ──

    [Fact]
    public void Pdf_WithTemplate_HasHeaderFooterLogoAndRecordsTheLayoutVersion()
    {
        using var iso = new IsolatedDatabase();
        Seed(iso, "TPL-6");
        var folder = AppDataPaths.Root;
        var logo = ReportLogo.Import(WritePng(120, 40), folder);
        var settings = Provider(s =>
        {
            s.ReportAccreditation = "CLIA 11D0000001";
            s.ReportFooter = "Footer for every page";
            s.ReportLogoFile = logo;
            s.ReportSections = "Patient,FinalIdentification,-Analysis";
        });
        var path = TempFile("pdf");
        new ReportService(iso.Db, settings).ExportToPdf(ReportType.ClinicalIdentification, path, "TPL-6");

        using (var pdf = UglyToad.PdfPig.PdfDocument.Open(path))
        {
            var first = pdf.GetPage(1);
            var pageText = string.Concat(first.Letters.Select(l => l.Value));
            Assert.Contains("CLIA11D0000001", pageText.Replace(" ", ""));
            Assert.Contains("Footerforeverypage", pageText.Replace(" ", ""));
            Assert.Contains("Page1of" + pdf.NumberOfPages, pageText.Replace(" ", ""));
            Assert.NotEmpty(first.GetImages());
        }

        var ev = Assert.Single(iso.Db.GetAuditEventsForEntity("specimen", "TPL-6"), e => e.Action == "report_output");
        Assert.Equal(ReportTemplate.Version(settings.Current),
            JsonDocument.Parse(ev.AfterJson!).RootElement.GetProperty("templateVersion").GetString());
    }

    [Fact]
    public void Pdf_OfOtherReports_IsUnchangedByTheTemplate()
    {
        using var iso = new IsolatedDatabase();
        iso.Db.AddSpecimen("TPL-7", "serum", null);
        var settings = Provider(s => s.ReportFooter = "Template footer");
        var path = TempFile("pdf");
        new ReportService(iso.Db, settings).ExportToPdf(ReportType.SpecimenSummary, path, "TPL-7");
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(path);
        Assert.DoesNotContain("Templatefooter", string.Concat(pdf.GetPage(1).Letters.Select(l => l.Value)).Replace(" ", ""));
    }

    [Fact]
    public void PreferenceImport_TransfersTheTemplate_AndAuditsTheChange()
    {
        using var iso = new IsolatedDatabase();
        var settings = LabSettings.CreateDefault();
        var source = LabSettings.CreateDefault();
        source.ReportFooter = "Site footer";
        source.ReportSections = "Patient,FinalIdentification,-Signatures";
        source.Clamp();
        var preview = PreferenceTransfer.Preview(PreferenceTransfer.Export(source, DateTime.Now), settings);
        Assert.Contains(preview.Changes, c => c.Name == "reportFooter");
        PreferenceTransfer.Apply(iso.Db, settings, preview, "site.json");

        Assert.Equal("Site footer", settings.ReportFooter);
        Assert.DoesNotContain(ReportSection.Signatures, ReportTemplate.PrintedSections(settings));
        var audit = Assert.Single(iso.Db.GetAuditEvents(), e => e.Action == ReportTemplate.AuditAction);
        Assert.Contains("Site footer", audit.AfterJson);
        Assert.Contains(ReportTemplate.Version(settings), audit.Reason);
    }

    [Fact]
    public void PreferenceImport_RefusesTurningOffARequiredSection()
    {
        var json = """{ "format": "hemoiq-preferences", "version": 1, "settings": { "reportSections": "-Patient" } }""";
        var preview = PreferenceTransfer.Preview(json, LabSettings.CreateDefault());
        Assert.Empty(preview.Changes);
        Assert.Contains(preview.Refused, r => r.Contains("cannot be turned off", StringComparison.Ordinal));
    }
}
