using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>De-identified case export (#19).</summary>
public sealed class DeidentifiedExportTests : IDisposable
{
    private readonly string _zip = Path.Combine(Path.GetTempPath(), $"hemoiq-deid-{Guid.NewGuid():N}.zip");

    public void Dispose()
    {
        try { File.Delete(_zip); } catch (IOException) { }
    }

    private const string Mrn = "MRN-QX48213";
    private const string Name = "Quintavalle, Zebedee";
    private const string Dob = "1961-07-19";
    private const string Encounter = "ENC-77310492";
    private const string Accession1 = "DEID-2026-0417";
    private const string Accession2 = "DEID-2026-0418";
    private const string Initials = "QZX";
    private const string Login = "zquinta";

    /// <summary>Two confirmed investigations of one patient on one panel, with identifiers in the free text.</summary>
    private static IsolatedDatabase Seed()
    {
        var iso = new IsolatedDatabase();
        var db = iso.Db;
        var panel = db.AddPanel("Teaching panel", "LOT-1234", "Vendor", 3, "2027-03-31", false);
        db.SavePatient(new Patient
        {
            Mrn = Mrn, Name = Name, DateOfBirth = Dob, Sex = PatientSex.Female,
            BloodBankComments = $"Zebedee had anti-K at another hospital; MRN {Mrn}, DOB {Dob}, call 5551234567.",
        });
        foreach (var acc in new[] { Accession1, Accession2 })
        {
            db.AddSpecimen(acc, "serum", null, notes: $"Drawn for {Name} under encounter {Encounter}; see {Accession1}.");
            db.UpdateSpecimenMrn(acc, Mrn);
            db.UpdateSpecimenEncounter(acc, Encounter);
            db.UpdateSpecimenOrigin(acc, "Collector Person", "Ward 7", "Clinic 3", "Dr Ordering");
            db.UpdateSpecimenCollection(acc, "2026-03-01 08:15", "2026-03-01 10:45");
            db.LinkSpecimenPanel(acc, panel);
            db.SaveReaction(acc, panel, "1", "0", "0", "2+", "NT");
            db.SaveReaction(acc, panel, "2", "0", "0", "0", "2+");
            db.SetSpecimenFinalCall(acc, "anti-E", $"Confirmed for Quintavalle ({Mrn}) by {Initials}.", Initials,
                identifiedAt: new DateTime(2026, 3, 2, 14, 0, 0));
        }
        return iso;
    }

    private static Dictionary<string, string> ReadZip(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var reader = new StreamReader(e.Open());
            return reader.ReadToEnd();
        });
    }

    [Fact]
    public void NoIdentifier_AppearsAnywhereInThePackage()
    {
        using var iso = Seed();
        var result = DeidentifiedExport.Export(iso.Db,
            new DeidExportOptions(null, new DateTime(2026, 3, 1), new DateTime(2026, 3, 31), DeidDateMode.Shift), _zip);
        Assert.Equal(2, result.Cases);
        var files = ReadZip(_zip);
        Assert.Equal(new[] { "README.txt", "cases.csv", "cases.json", "panel_cells.csv", "reactions.csv" }, files.Keys.OrderBy(k => k, StringComparer.Ordinal));
        var forbidden = new[]
        {
            Mrn, "QX48213", Name, "Quintavalle", "Zebedee", Dob, Encounter, "77310492", Accession1, Accession2,
            Initials, Login, "Collector Person", "Ward 7", "Clinic 3", "Dr Ordering", "5551234567",
        };
        foreach (var (name, content) in files)
            foreach (var bad in forbidden)
                Assert.False(content.Contains(bad, StringComparison.OrdinalIgnoreCase), $"{name} contains '{bad}'");
        // The clinical content is there.
        Assert.Contains("anti-E", files["cases.json"]);
        Assert.Contains("LOT-1234", files["cases.json"]);
        Assert.Contains("2+", files["reactions.csv"]);
        Assert.Contains("Review every comment before sharing", files["README.txt"]);
        Assert.True(result.FreeTextFields >= 3);
    }

    [Fact]
    public void Codes_AreConsistentWithinOneExport_AndDifferBetweenExports()
    {
        using var iso = Seed();
        var options = new DeidExportOptions(null, new DateTime(2026, 3, 1), new DateTime(2026, 3, 31), DeidDateMode.Shift);
        var package = DeidentifiedExport.Build(iso.Db, options);
        using var doc = JsonDocument.Parse(package.Files["cases.json"]);
        var cases = doc.RootElement.GetProperty("cases").EnumerateArray().ToList();
        Assert.Equal(2, cases.Count);
        var caseCodes = cases.Select(c => c.GetProperty("case").GetString()!).ToList();
        Assert.Equal(2, caseCodes.Distinct().Count());
        Assert.All(caseCodes, c => Assert.Matches("^CASE-[A-Z2-9]{6}$", c));
        // One patient, one panel, one operator: the same code everywhere.
        Assert.Single(cases.Select(c => c.GetProperty("patient").GetString()).Distinct());
        var panelCodes = cases.SelectMany(c => c.GetProperty("panels").EnumerateArray().Select(p => p.GetString())).Distinct().ToList();
        var panelCode = Assert.Single(panelCodes);
        Assert.Equal(panelCode, doc.RootElement.GetProperty("panels")[0].GetProperty("panel").GetString());
        var operators = cases.Select(c => c.GetProperty("finalIdentification").GetProperty("identifiedBy").GetString()).Distinct().ToList();
        var op = Assert.Single(operators);
        Assert.Matches("^OP-", op);
        // The other case's accession in a note becomes that case's code, and the operator's initials their code.
        var notes = cases.Select(c => c.GetProperty("notes").GetString()!).ToList();
        var noteCode = Assert.Single(notes.Select(n => Regex.Match(n, "CASE-[A-Z2-9]{6}").Value).Distinct());
        Assert.Contains(noteCode, caseCodes);
        Assert.Contains(op!, cases[0].GetProperty("finalIdentification").GetProperty("comment").GetString());
        // CSVs use the same codes.
        Assert.Contains(caseCodes[1], package.Files["cases.csv"]);
        Assert.Contains(panelCode!, package.Files["reactions.csv"]);

        var again = DeidentifiedExport.Build(iso.Db, options);
        using var doc2 = JsonDocument.Parse(again.Files["cases.json"]);
        Assert.DoesNotContain(doc2.RootElement.GetProperty("cases")[0].GetProperty("case").GetString(), caseCodes);
    }

    [Fact]
    public void DateShift_KeepsIntervals_AndYearOnly_KeepsTheYear()
    {
        using var iso = Seed();
        var shifted = DeidentifiedExport.Build(iso.Db, new DeidExportOptions(Accession1, null, null, DeidDateMode.Shift));
        Assert.InRange(shifted.DateShiftDays, 30, 3650);
        using (var doc = JsonDocument.Parse(shifted.Files["cases.json"]))
        {
            var c = doc.RootElement.GetProperty("cases")[0];
            var collected = DateTime.ParseExact(c.GetProperty("collected").GetString()!, "yyyy-MM-dd HH:mm", null);
            var received = DateTime.ParseExact(c.GetProperty("received").GetString()!, "yyyy-MM-dd HH:mm", null);
            Assert.Equal(TimeSpan.FromMinutes(150), received - collected);
            Assert.Equal(new DateTime(2026, 3, 1, 8, 15, 0).AddDays(-shifted.DateShiftDays), collected);
            var panelExpires = DateTime.ParseExact(doc.RootElement.GetProperty("panels")[0].GetProperty("expires").GetString()!, "yyyy-MM-dd", null);
            Assert.Equal(new DateTime(2027, 3, 31) - new DateTime(2026, 3, 1), panelExpires - collected.Date);
        }
        Assert.DoesNotContain("2026-03-01", shifted.Files["cases.json"]);

        var year = DeidentifiedExport.Build(iso.Db, new DeidExportOptions(Accession1, null, null, DeidDateMode.YearOnly));
        using var yd = JsonDocument.Parse(year.Files["cases.json"]);
        Assert.Equal("2026", yd.RootElement.GetProperty("cases")[0].GetProperty("collected").GetString());
        Assert.DoesNotMatch(new Regex(@"\b2026-\d\d-\d\d\b"), year.Files["cases.json"]);
    }

    [Fact]
    public void Export_NeedsThePermission_AndIsAuditedWithoutContent()
    {
        using var iso = Seed();
        iso.As("adm", () =>
        {
            iso.Db.SaveUser(new AppUser { Login = "adm", Initials = "AD", Role = UserRole.Administrator });
            iso.Db.SaveUser(new AppUser { Login = "tech", Initials = "TE", Role = UserRole.Technologist });
            iso.Db.SaveUser(new AppUser { Login = "sup", Initials = "SU", Role = UserRole.Supervisor });
        });
        var options = new DeidExportOptions(Accession1, null, null, DeidDateMode.Shift);
        iso.As("tech", () => Assert.Throws<UnauthorizedAccessException>(() => DeidentifiedExport.Export(iso.Db, options, _zip)));
        Assert.False(File.Exists(_zip));

        var result = iso.As("sup", () => DeidentifiedExport.Export(iso.Db, options, _zip));
        Assert.Equal(1, result.Cases);
        var ev = Assert.Single(iso.Db.GetAuditEventsByAction(DeidentifiedExport.AuditAction));
        Assert.Equal("sup", ev.Operator);
        using var json = JsonDocument.Parse(ev.AfterJson!);
        Assert.Equal("specimen", json.RootElement.GetProperty("scope").GetString());
        Assert.Equal(1, json.RootElement.GetProperty("cases").GetInt32());
        Assert.DoesNotContain("anti-E", ev.AfterJson);
        Assert.DoesNotContain(Mrn, ev.AfterJson);
    }

    [Fact]
    public void RangeExport_TakesOnlyConfirmedInvestigationsInTheRange()
    {
        using var iso = Seed();
        iso.Db.AddSpecimen("DEID-OPEN", "serum", null);
        Assert.Equal(2, DeidentifiedExport.SelectCases(iso.Db, new DeidExportOptions(null, new DateTime(2026, 3, 2), new DateTime(2026, 3, 2), DeidDateMode.Shift)).Count);
        Assert.Empty(DeidentifiedExport.SelectCases(iso.Db, new DeidExportOptions(null, new DateTime(2026, 4, 1), new DateTime(2026, 4, 30), DeidDateMode.Shift)));
        Assert.Throws<InvalidOperationException>(() => DeidentifiedExport.Export(iso.Db,
            new DeidExportOptions(null, new DateTime(2026, 4, 1), new DateTime(2026, 4, 30), DeidDateMode.Shift), _zip));
    }
}
