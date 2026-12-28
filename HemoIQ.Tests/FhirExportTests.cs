using System.Text.Json;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Services.Lis;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>FHIR R4 DiagnosticReport bundle beside the HL7 v2 result (#27).</summary>
public sealed class FhirExportTests : IDisposable
{
    private readonly IsolatedDatabase _iso = new();
    private readonly SettingsProvider _settings = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "hemoiq_fhir_" + Guid.NewGuid().ToString("N"));
    private static readonly DateTime Now = new(2026, 12, 24, 9, 30, 15);

    public FhirExportTests()
    {
        Directory.CreateDirectory(_folder);
        _settings.Current.LisOutboundFolder = _folder;
        _settings.Current.LisFhirExport = true;
        _settings.Current.LisSendingFacility = "MAIN LAB";
    }

    public void Dispose()
    {
        _iso.Dispose();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private void Seed()
    {
        _iso.Db.AddSpecimen("FH-1");
        _iso.Db.UpdateSpecimenMrn("FH-1", "MRN77");
        _iso.Db.UpdateSpecimenCollection("FH-1", "2026-12-23 07:45", "2026-12-23 08:10");
        _iso.Db.SavePatient(new Patient { Mrn = "MRN77", Name = "Doe, Jane Ann", DateOfBirth = "1961-04-02", Sex = PatientSex.Female, AntigenNegative = "K, Fya" });
        _iso.Db.SetSpecimenFinalCall("FH-1", "Anti-K; anti-k", "Anti-K and anti-k.", "JD", new DateTime(2026, 12, 24, 9, 0, 0));
    }

    private static JsonElement Resource(JsonElement bundle, string type) =>
        bundle.GetProperty("entry").EnumerateArray().Select(e => e.GetProperty("resource"))
            .First(r => r.GetProperty("resourceType").GetString() == type);

    private static IEnumerable<JsonElement> Resources(JsonElement bundle, string type) =>
        bundle.GetProperty("entry").EnumerateArray().Select(e => e.GetProperty("resource"))
            .Where(r => r.GetProperty("resourceType").GetString() == type).ToList();

    [Fact]
    public void Confirmation_WritesABundleBesideTheHl7Message()
    {
        using var lis = new LisExportService(_iso.Db, _settings, () => Now);
        Seed();
        var hl7 = Assert.Single(Directory.GetFiles(_folder, "*.hl7"));
        var json = Assert.Single(Directory.GetFiles(_folder, "*.json"));
        Assert.Equal(Path.GetFileNameWithoutExtension(hl7), Path.GetFileNameWithoutExtension(json));

        using var doc = JsonDocument.Parse(File.ReadAllText(json));
        var bundle = doc.RootElement;
        Assert.Equal("Bundle", bundle.GetProperty("resourceType").GetString());
        Assert.Equal("collection", bundle.GetProperty("type").GetString());

        var report = Resource(bundle, "DiagnosticReport");
        Assert.Equal("final", report.GetProperty("status").GetString());
        Assert.Equal("BLB", report.GetProperty("category")[0].GetProperty("coding")[0].GetProperty("code").GetString());
        Assert.Contains("not a diagnosis", report.GetProperty("conclusion").GetString());
        Assert.Equal(Path.GetFileNameWithoutExtension(hl7), report.GetProperty("identifier")[0].GetProperty("value").GetString());

        var patient = Resource(bundle, "Patient");
        Assert.Equal("MRN77", patient.GetProperty("identifier")[0].GetProperty("value").GetString());
        Assert.Equal("Doe", patient.GetProperty("name")[0].GetProperty("family").GetString());
        Assert.Equal("female", patient.GetProperty("gender").GetString());
        Assert.Equal("1961-04-02", patient.GetProperty("birthDate").GetString());

        var specimen = Resource(bundle, "Specimen");
        Assert.Equal("FH-1", specimen.GetProperty("accessionIdentifier").GetProperty("value").GetString());
        Assert.StartsWith("2026-12-23T07:45:00", specimen.GetProperty("collection").GetProperty("collectedDateTime").GetString());

        var antibodies = Resources(bundle, "Observation")
            .Where(o => o.GetProperty("code").GetProperty("coding")[0].GetProperty("code").GetString() == Hl7OruBuilder.ObsIdentification)
            .Select(o => o.GetProperty("valueCodeableConcept").GetProperty("coding")[0].GetProperty("code").GetString())
            .ToList();
        Assert.Equal(new[] { "ANTI-K", "ANTI-k" }, antibodies); // case kept: Anti-K and anti-k differ

        // Every reference resolves to an entry in the bundle.
        var urls = bundle.GetProperty("entry").EnumerateArray().Select(e => e.GetProperty("fullUrl").GetString()).ToHashSet();
        foreach (var r in report.GetProperty("result").EnumerateArray())
            Assert.Contains(r.GetProperty("reference").GetString(), urls);
        Assert.Contains(report.GetProperty("subject").GetProperty("reference").GetString(), urls);

        var sent = Assert.Single(_iso.Db.GetAuditEventsByAction(LisExportService.SentAction));
        Assert.Contains(Path.GetFileName(json), sent.AfterJson);
    }

    [Fact]
    public void Clear_WritesAnEnteredInErrorReport()
    {
        using var lis = new LisExportService(_iso.Db, _settings, () => Now);
        Seed();
        _iso.Db.ClearSpecimenFinalCall("FH-1", "Wrong panel lot");
        var latest = Directory.GetFiles(_folder, "*.json").OrderBy(f => f, StringComparer.Ordinal).Last();
        using var doc = JsonDocument.Parse(File.ReadAllText(latest));
        var report = Resource(doc.RootElement, "DiagnosticReport");
        Assert.Equal("entered-in-error", report.GetProperty("status").GetString());
        Assert.Contains("withdrawn", report.GetProperty("conclusion").GetString());
    }

    [Fact]
    public void Off_WritesOnlyHl7()
    {
        _settings.Current.LisFhirExport = false;
        using var lis = new LisExportService(_iso.Db, _settings, () => Now);
        Seed();
        Assert.Single(Directory.GetFiles(_folder, "*.hl7"));
        Assert.Empty(Directory.GetFiles(_folder, "*.json"));
    }

    [Fact]
    public void DateTimes_CarryAnOffset()
    {
        Assert.Equal("2026-12-23", FhirReportBuilder.DateTimeText("2026-12-23"));
        Assert.Matches(@"^2026-12-23T07:45:00[+-]\d{2}:\d{2}$", FhirReportBuilder.DateTimeText("2026-12-23 07:45"));
        Assert.Null(FhirReportBuilder.DateTimeText("garbage"));
    }
}
