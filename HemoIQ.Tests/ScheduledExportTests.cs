using System.IO.Compression;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Services.Exports;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>Command-line and nightly exports (#33). The exe is never run: the service and the argument parsing are tested directly.</summary>
public sealed class ScheduledExportTests : IDisposable
{
    private readonly IsolatedDatabase _iso = new(sqlServer: false);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "hemoiq_exp_" + Guid.NewGuid().ToString("N"));
    private static readonly DateTime Today = new(2026, 12, 28);

    public ScheduledExportTests()
    {
        Directory.CreateDirectory(_folder);
        var db = _iso.Db;
        db.AddSpecimen("EX-1", createdDate: "2026-12-26");
        db.UpdateSpecimenMrn("EX-1", "M1");
        db.UpdateSpecimenCollection("EX-1", "2026-12-26 07:00", "2026-12-26 08:00");
        db.SetSpecimenFinalCall("EX-1", "anti-E", "=HYPERLINK(\"x\")", "JD", new DateTime(2026, 12, 27, 8, 0, 0));
        db.AddSpecimen("EX-2", createdDate: "2026-12-27");
        db.UpdateSpecimenMrn("EX-2", "M2");
        db.SetSpecimenFinalCall("EX-2", "anti-K", null, "AB", new DateTime(2026, 12, 27, 15, 30, 0));
        db.AddSpecimen("EX-3", createdDate: "2026-12-20");
    }

    public void Dispose()
    {
        _iso.Dispose();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void Identifications_ListTheDaysConfirmations_WithoutPatientIdentifiers()
    {
        var t = Assert.Single(DataExportService.Build(_iso.Db, DataExportKind.Identifications, Today.AddDays(-1), Today.AddDays(-1), Today));
        Assert.Equal(new[] { "EX-1", "EX-2" }, t.Rows.Select(r => (string?)r[0]).ToArray());
        var csv = DataExportService.Csv(t);
        Assert.DoesNotContain("M1", csv.Split(',').Where(c => c == "M1"));
        Assert.DoesNotContain("mrn", csv.Split("\r\n")[0]);
        Assert.Contains("anti-E", csv);
    }

    [Fact]
    public void Csv_IsInvariant_AndNeverStartsAFormula()
    {
        var table = new DataExportTable("t", new[] { "a", "b", "c" }, new[] { (IReadOnlyList<object?>)new object?[] { "=1+1", 1.5, "-x" } });
        using (new CultureScope("de-DE"))
            Assert.Equal("a,b,c\r\n'=1+1,1.5,'-x\r\n", DataExportService.Csv(table));
    }

    [Theory]
    [InlineData(DataExportKind.Identifications, "x.csv")]
    [InlineData(DataExportKind.Turnaround, "x.xlsx")]
    [InlineData(DataExportKind.Prevalence, "x.xlsx")]
    [InlineData(DataExportKind.Turnaround, "x.csv")]
    public void Write_ProducesCsvOrXlsx(DataExportKind kind, string name)
    {
        var path = Path.Combine(_folder, name);
        DataExportService.Write(_iso.Db, kind, Today.AddDays(-10), Today, path, Today);
        Assert.True(File.Exists(path));
        if (name.EndsWith(".xlsx", StringComparison.Ordinal))
        {
            using var zip = ZipFile.OpenRead(path);
            Assert.Contains(zip.Entries, e => e.FullName == "xl/workbook.xml");
        }
        else
        {
            Assert.StartsWith("accession,", File.ReadAllText(path));
        }
    }

    [Fact]
    public void Arguments_Parse()
    {
        Assert.True(ExportCommandLine.TryParse(new[] { "--export", "turnaround", "--from", "2026-12-01", "--to", "today", "--out", "C:\\x\\t.xlsx" },
            Today, out var cmd, out var error), error);
        Assert.Equal(DataExportKind.Turnaround, cmd!.Kind);
        Assert.Equal(new DateTime(2026, 12, 1), cmd.From);
        Assert.Equal(Today, cmd.To);

        Assert.True(ExportCommandLine.TryParse(new[] { "--export", "identifications", "--out", "a.csv" }, Today, out cmd, out _));
        Assert.Equal(Today.AddDays(-1), cmd!.From);
        Assert.Equal(Today.AddDays(-1), cmd.To);

        Assert.True(ExportCommandLine.TryParse(new[] { "--EXPORT", "prevalence", "--from", "-30", "--out", "a.csv" }, Today, out cmd, out _));
        Assert.Equal(Today.AddDays(-30), cmd!.From);
    }

    [Theory]
    [InlineData("--export")]
    [InlineData("--export bogus --out a.csv")]
    [InlineData("--export identifications")]
    [InlineData("--export identifications --out a.txt")]
    [InlineData("--export identifications --from 2026-13-01 --out a.csv")]
    [InlineData("--export identifications --from 2026-12-10 --to 2026-12-01 --out a.csv")]
    [InlineData("--export identifications --out a.csv --verbose")]
    public void Arguments_Refused(string line) =>
        Assert.False(ExportCommandLine.TryParse(line.Split(' '), Today, out _, out var error) || error.Length == 0);

    [Fact]
    public void Execute_OpensReadOnly_AndWrites()
    {
        var path = Path.Combine(_folder, "ids.csv");
        var output = new StringWriter();
        var code = ExportCommandLine.Execute(new ExportCommand(DataExportKind.Identifications, Today.AddDays(-1), Today.AddDays(-1), path),
            () => DatabaseService.OpenReadOnly(null, _iso.DbPath), output, Today);
        Assert.Equal(0, code);
        Assert.Contains("2 row(s)", output.ToString());
        Assert.Contains("EX-2", File.ReadAllText(path));
    }

    [Fact]
    public void Execute_ReportsAMissingDatabase()
    {
        var output = new StringWriter();
        var code = ExportCommandLine.Execute(new ExportCommand(DataExportKind.Identifications, Today, Today, Path.Combine(_folder, "x.csv")),
            () => DatabaseService.OpenReadOnly(null, Path.Combine(_folder, "missing.db")), output, Today);
        Assert.Equal(3, code);
        Assert.False(File.Exists(Path.Combine(_folder, "missing.db")));
    }

    [Fact]
    public void Execute_RefusesAnUnregisteredLogin()
    {
        _iso.As("adm", () => _iso.Db.SaveUser(new AppUser { Login = "adm", Initials = "AD", Name = "Admin", Role = UserRole.Administrator }));
        var session = new SessionContext("stranger");
        var code = ExportCommandLine.Execute(new ExportCommand(DataExportKind.Identifications, Today, Today, Path.Combine(_folder, "x.csv")),
            () => DatabaseService.OpenReadOnly(null, _iso.DbPath, session), new StringWriter(), Today);
        Assert.Equal(2, code);
    }

    [Fact]
    public void ReadOnlyDatabase_RefusesEveryWrite()
    {
        using var ro = DatabaseService.OpenReadOnly(null, _iso.DbPath);
        Assert.True(ro.IsReadOnly);
        Assert.Equal(3, ro.GetAllSpecimens().Count);
        Assert.Throws<InvalidOperationException>(() => ro.AddSpecimen("RO-1"));
        Assert.Throws<InvalidOperationException>(() => ro.AppendAudit("x", null, null, null));
        Assert.Null(_iso.Db.GetSpecimen("RO-1"));
    }

    [Fact]
    public void TrainingWorkspace_IsNeverExported()
    {
        Directory.CreateDirectory(TrainingWorkspace.Folder);
        var path = Path.Combine(TrainingWorkspace.Folder, $"export_{Guid.NewGuid():N}.db");
        using (var t = new DatabaseService(path)) { t.MarkAsTrainingDatabase(); }
        using var training = new DatabaseService(path);
        Assert.Throws<InvalidOperationException>(() => DataExportService.Build(training, DataExportKind.Identifications, Today, Today, Today));
        var settings = new SettingsProvider();
        settings.Current.NightlyExportFolder = _folder;
        Assert.False(new NightlyExportService(training, settings).IsEnabled);
    }

    [Fact]
    public void Nightly_RunsOnceAfterTheHour_AndAudits()
    {
        var settings = new SettingsProvider();
        settings.Current.NightlyExportFolder = _folder;
        settings.Current.NightlyExportHour = 2;
        var early = new NightlyExportService(_iso.Db, settings, () => Today.AddHours(1)).RunIfDue();
        Assert.Equal("Not yet time.", early.Skipped);

        var run = new NightlyExportService(_iso.Db, settings, () => Today.AddHours(3)).RunIfDue();
        Assert.True(run.Written, run.Error);
        Assert.Equal(3, run.Files.Count);
        Assert.True(File.Exists(Path.Combine(_folder, NightlyExportService.FileName(DataExportKind.Identifications, Today.AddDays(-1)))));
        Assert.Single(_iso.Db.GetAuditEventsByAction(NightlyExportService.AuditAction));

        var again = new NightlyExportService(_iso.Db, settings, () => Today.AddHours(5)).RunIfDue();
        Assert.Equal("Already exported.", again.Skipped);
        Assert.Single(_iso.Db.GetAuditEventsByAction(NightlyExportService.AuditAction));
    }

    [Fact]
    public void Nightly_OffWithoutAFolder()
    {
        var settings = new SettingsProvider();
        Assert.False(new NightlyExportService(_iso.Db, settings).IsEnabled);
        Assert.False(new NightlyExportService(_iso.Db, settings).RunIfDue().Written);
    }

    private sealed class CultureScope : IDisposable
    {
        private readonly System.Globalization.CultureInfo _old = System.Globalization.CultureInfo.CurrentCulture;
        public CultureScope(string name) => System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo(name);
        public void Dispose() => System.Globalization.CultureInfo.CurrentCulture = _old;
    }
}
