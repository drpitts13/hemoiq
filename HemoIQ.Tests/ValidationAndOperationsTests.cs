using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using HemoIQ.Data.Providers;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Services.Logging;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.Validation;
using Microsoft.Extensions.Logging;

namespace HemoIQ.Tests;

/// <summary>Command line (#44, #45, #46), the self-test and validation report (#45), logging and diagnostics (#47).</summary>
public class ValidationAndOperationsTests
{
    private static string TempFolder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hemoiq-vo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    // ── Command line ───────────────────────────────────────────────────

    private const string UserRoot = @"C:\Users\someone\AppData\Roaming\HemoIQ";

    [Fact]
    public void UiTest_NeedsAnExplicitDatabase_OutsideTheUserDataFolder()
    {
        Assert.False(LaunchOptions.TryParse(new[] { "--ui-test" }, UserRoot, out _, out var e1));
        Assert.Contains("explicit throwaway database", e1);
        Assert.False(LaunchOptions.TryParse(new[] { "--ui-test", "--database" }, UserRoot, out _, out _));
        Assert.False(LaunchOptions.TryParse(new[] { "--ui-test", "--database", UserRoot + @"\hemoiq.db" }, UserRoot, out _, out var e2));
        Assert.Contains("refuses a database in the HemoIQ data folder", e2);
        Assert.False(LaunchOptions.TryParse(new[] { "--ui-test", "--database", UserRoot.ToUpperInvariant() + @"\sub\x.db" }, UserRoot, out _, out _));
        Assert.False(LaunchOptions.TryParse(new[] { "--database", @"C:\temp\t\x.db" }, UserRoot, out _, out var e3));
        Assert.Contains("only accepted together with --ui-test", e3);
        Assert.False(LaunchOptions.TryParse(new[] { "--ui-test", "--database", @"C:\x.db" }, UserRoot, out _, out _));

        Assert.True(LaunchOptions.TryParse(new[] { "--database", @"C:\temp\ui1\hemoiq.db", "--ui-test" }, UserRoot, out var ok, out _));
        Assert.Equal(LaunchMode.UiTest, ok.Mode);
        Assert.Equal(@"C:\temp\ui1", ok.SandboxRoot);
        Assert.True(ok.IsUiTest);
    }

    [Fact]
    public void SelfTest_AndValidationReport_AreParsed()
    {
        Assert.True(LaunchOptions.TryParse(Array.Empty<string>(), UserRoot, out var normal, out _));
        Assert.Equal(LaunchMode.Normal, normal.Mode);
        Assert.True(LaunchOptions.TryParse(new[] { "--self-test" }, UserRoot, out var st, out _));
        Assert.Equal(LaunchMode.SelfTest, st.Mode);
        Assert.Null(st.OutputPath);
        Assert.True(LaunchOptions.TryParse(new[] { "--self-test", @"C:\t\r.txt", "--skip-study" }, UserRoot, out var st2, out _));
        Assert.Equal(@"C:\t\r.txt", st2.OutputPath);
        Assert.True(st2.SkipStudy);
        Assert.False(LaunchOptions.TryParse(new[] { "--validation-report" }, UserRoot, out _, out _));
        Assert.True(LaunchOptions.TryParse(new[] { "--validation-report", @"C:\v", "--manifest", @"C:\d\release-manifest.json" }, UserRoot, out var vr, out _));
        Assert.Equal(LaunchMode.ValidationReport, vr.Mode);
        Assert.Equal(@"C:\d\release-manifest.json", vr.ManifestPath);
        Assert.False(LaunchOptions.TryParse(new[] { "--self-test", "--validation-report", @"C:\v" }, UserRoot, out _, out _));
        // Earlier flags (--write-manual, --seed-clinical) are left to the application.
        Assert.True(LaunchOptions.TryParse(new[] { "--write-manual", "x.md" }, UserRoot, out var manual, out _));
        Assert.Equal(LaunchMode.Normal, manual.Mode);
        // --export (#33) is its own mode; its arguments are parsed by ExportCommandLine.
        Assert.True(LaunchOptions.TryParse(new[] { "--export", "identifications", "--from", "-7", "--out", @"C:\e\x.csv" }, UserRoot, out var export, out _));
        Assert.Equal(LaunchMode.Export, export.Mode);
        Assert.False(LaunchOptions.TryParse(new[] { "--export", "turnaround", "--self-test" }, UserRoot, out _, out _));
    }

    // ── Self-test ────────────────────────────────────────────────────────

    [Fact]
    public void SelfTest_KnownAnswerChecksPass_InMemory()
    {
        var result = SelfTest.Run(includeStudy: false);
        Assert.True(result.Passed, result.ToText());
        Assert.True(result.StudySkipped);
        Assert.Contains(result.Checks, c => c.Id == "KA-B1-08");
        Assert.Contains("PASSED", result.ToText());
        // In memory, never a file (counting temp files raced with the tests running in parallel).
        using (var scratch = SelfTest.OpenScratchDatabase())
            Assert.Equal(":memory:", scratch.DatabaseDisplayName);
    }

    /// <summary>The whole self-test, study included, as <c>--self-test</c> runs it: passes against the release baseline.</summary>
    [Fact]
    [Trait("Category", "Study")]
    public void SelfTest_FullRun_PassesAgainstTheReleaseBaseline()
    {
        var result = SelfTest.Run(includeStudy: true);
        Assert.True(result.Passed, result.ToText());
        Assert.NotNull(result.Study);
        Assert.Equal(HemoIQ.Validation.Study.StudyScenarios.All.Count, result.Study!.Total);
    }

    [Fact]
    public void SelfTestBaseline_MatchesTheStudyReport()
    {
        var report = File.ReadAllText(Path.Combine(RepoRoot(), "docs", "antibody-study", "report.md"));
        var m = Regex.Match(report, @"\*\*Score: (\d+) / (\d+) correct\*\* \(\d+%\), (\d+) partial, (\d+) missed");
        Assert.True(m.Success, "docs/antibody-study/report.md has no score line");
        var b = SelfTest.StudyBaseline;
        Assert.Equal(int.Parse(m.Groups[1].Value), b.Correct);
        Assert.Equal(int.Parse(m.Groups[3].Value), b.Partial);
        Assert.Equal(int.Parse(m.Groups[4].Value), b.Missed);
        Assert.Equal(int.Parse(m.Groups[2].Value), HemoIQ.Validation.Study.StudyScenarios.All.Count);
    }

    /// <summary>The self-test baseline is the study gate's own file, embedded in the program; the known answers agree with it.</summary>
    [Fact]
    public void SelfTestBaseline_IsTheEmbeddedStudyBaselineFile_AndKnownAnswersAgree()
    {
        var file = HemoIQ.Validation.Study.StudyBaseline.Parse(File.ReadAllLines(HemoIQ.Validation.Study.StudyBaseline.DefaultPath()));
        var embedded = SelfTest.StudyBaselineVerdicts;
        Assert.Equal(file.OrderBy(kv => kv.Key, StringComparer.Ordinal), embedded.OrderBy(kv => kv.Key, StringComparer.Ordinal));
        Assert.Equal(HemoIQ.Validation.Study.StudyScenarios.All.Count, SelfTest.StudyBaseline.Total);
        foreach (var (id, expected, _) in SelfTest.KnownAnswers)
            Assert.Equal(expected, embedded[id]);
    }

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HemoIQ.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }

    // ── Validation report ────────────────────────────────────────────────

    private static string FakeProgramFolder(out List<InstalledFile> listed)
    {
        var dir = TempFolder();
        File.WriteAllText(Path.Combine(dir, "HemoIQ.dll"), "dll");
        Directory.CreateDirectory(Path.Combine(dir, "runtimes"));
        File.WriteAllText(Path.Combine(dir, "runtimes", "native.dll"), "native");
        listed = ValidationReport.HashFolder(dir).ToList();
        File.WriteAllText(Path.Combine(dir, "unins000.exe"), "uninstaller added by Inno Setup");
        File.WriteAllText(Path.Combine(dir, InstalledFilesList.FileName), JsonSerializer.Serialize(new InstalledFilesList
        {
            Schema = InstalledFilesList.SchemaName, Version = SoftwareIdentity.Version, Files = listed,
        }));
        return dir;
    }

    [Fact]
    public void InstalledFiles_MatchTheList_AndAChangedFileFails()
    {
        var dir = FakeProgramFolder(out _);
        try
        {
            var ok = ValidationReport.InstalledFiles(dir, ValidationReport.HashFolder(dir));
            Assert.Equal(EvidenceStatus.Pass, ok.Status);
            File.WriteAllText(Path.Combine(dir, "runtimes", "native.dll"), "tampered");
            File.WriteAllText(Path.Combine(dir, "extra.dll"), "x");
            File.Delete(Path.Combine(dir, "HemoIQ.dll"));
            var bad = ValidationReport.InstalledFiles(dir, ValidationReport.HashFolder(dir));
            Assert.Equal(EvidenceStatus.Fail, bad.Status);
            Assert.Contains(bad.Lines, l => l.StartsWith("Changed: runtimes/native.dll", StringComparison.Ordinal));
            Assert.Contains(bad.Lines, l => l == "Missing: HemoIQ.dll");
            Assert.Contains(bad.Lines, l => l == "Not in the release: extra.dll");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Manifest_ChecksVersionAndFiles()
    {
        var dir = TempFolder();
        try
        {
            File.WriteAllText(Path.Combine(dir, "HemoIQ-Setup.exe"), "setup");
            var manifest = new
            {
                schema = "hemoiq-release-manifest", schemaVersion = 1, product = "HemoIQ", version = SoftwareIdentity.Version,
                installer = "HemoIQ-Setup.exe",
                files = new[] { new { name = "HemoIQ-Setup.exe", size = 5L, sha256 = ValidationReport.Sha256(Path.Combine(dir, "HemoIQ-Setup.exe")) } },
            };
            var path = Path.Combine(dir, ValidationReport.ManifestFileName);
            File.WriteAllText(path, JsonSerializer.Serialize(manifest));
            Assert.Equal(EvidenceStatus.Pass, ValidationReport.Manifest(path, true).Status);
            File.WriteAllText(Path.Combine(dir, "HemoIQ-Setup.exe"), "other");
            Assert.Equal(EvidenceStatus.Fail, ValidationReport.Manifest(path, true).Status);
            Assert.Equal(EvidenceStatus.NotAvailable, ValidationReport.Manifest(Path.Combine(dir, "none.json"), false).Status);
            Assert.Equal(EvidenceStatus.Fail, ValidationReport.Manifest(Path.Combine(dir, "none.json"), true).Status);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ReadSqliteSchema_ReadsTheVersion_WithoutChangingTheFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hemoiq_schema_{Guid.NewGuid():N}.db");
        new HemoIQ.Data.DatabaseService(path, new SessionContext()).Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var hash = ValidationReport.Sha256(path);
        var info = ValidationReport.ReadSqliteSchema(path);
        Assert.Equal(HemoIQ.Data.DatabaseService.LatestSchemaVersion, info.SchemaVersion);
        Assert.Equal(hash, ValidationReport.Sha256(path));
        Assert.Null(ValidationReport.ReadSqliteSchema(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db")).SchemaVersion);
        File.Delete(path);
    }

    [Fact]
    public void Write_ProducesTheBundle()
    {
        var program = FakeProgramFolder(out _);
        var output = TempFolder();
        try
        {
            var schema = new DatabaseSchemaInfo("SQLite", "lab.db", HemoIQ.Data.DatabaseService.LatestSchemaVersion, "");
            var result = ValidationReport.Write(output, program, null, schema, includeStudy: false);
            Assert.True(result.Passed, string.Join("\n", result.Sections.Select(s => $"{s.Title}: {s.Status} {s.Summary}")));
            foreach (var f in new[] { "summary.html", "evidence.json", "installed-files.csv", "self-test.txt" })
                Assert.True(File.Exists(Path.Combine(result.Folder, f)), f);
            var html = File.ReadAllText(result.SummaryPath);
            Assert.Contains("operational qualification", html);
            Assert.Contains("not a diagnosis", html);
            Assert.Contains("runtimes/native.dll", File.ReadAllText(Path.Combine(result.Folder, "installed-files.csv")));
            using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(result.Folder, "evidence.json")));
            Assert.Equal("Pass", json.RootElement.GetProperty("result").GetString());

            var newer = new DatabaseSchemaInfo("SQLite", "lab.db", HemoIQ.Data.DatabaseService.LatestSchemaVersion + 1, "");
            Assert.False(ValidationReport.Write(output, program, null, newer, includeStudy: false).Passed);
        }
        finally
        {
            Directory.Delete(program, true);
            Directory.Delete(output, true);
        }
    }

    // ── Logging ──────────────────────────────────────────────────────────

    [Fact]
    public void RollingFileSink_WritesStructuredLines_RollsOverBySize_AndPrunes()
    {
        var dir = TempFolder();
        try
        {
            var level = new LogLevelSwitch();
            var now = new DateTime(2026, 12, 28, 9, 0, 0);
            using var provider = new RollingFileLoggerProvider(() => dir, level, () => now, maxFileBytes: 2048, maxFiles: 3);
            var log = provider.CreateLogger("Test");
            log.LogInformation("Backup {Count} written in {Seconds} s", 3, 1.5);
            var line = File.ReadAllText(Path.Combine(dir, "hemoiq-20261228.log"));
            Assert.Matches(@"^2026-12-28T09:00:00\.000[+-]\d\d:\d\d \[INF\] v\S+ Test: Backup 3 written in 1.5 s \{""Count"":""3"",""Seconds"":""1.5""\}\r?\n$", line);

            log.LogDebug("hidden");
            Assert.DoesNotContain("hidden", File.ReadAllText(Path.Combine(dir, "hemoiq-20261228.log")));
            level.MinimumLevel = LogLevel.Debug;
            log.LogDebug("shown");
            Assert.Contains("shown", File.ReadAllText(Path.Combine(dir, "hemoiq-20261228.log")));

            for (var i = 0; i < 100; i++) log.LogWarning("filler line number {N} to pass the size limit", i);
            var files = RollingFileLoggerProvider.LogFiles(dir);
            Assert.True(files.Count <= 3, string.Join(", ", files.Select(f => f.Name)));
            Assert.All(files, f => Assert.True(f.Length <= 2048 + 200, f.Name + " " + f.Length));
            Assert.Contains(files, f => f.Name.StartsWith("hemoiq-20261228.", StringComparison.Ordinal) && f.Name != "hemoiq-20261228.log");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void LogLevelSetting_IsNormalized()
    {
        Assert.Equal("Information", LogLevelSwitch.Normalize(null));
        Assert.Equal("Information", LogLevelSwitch.Normalize("Trace"));
        Assert.Equal("Debug", LogLevelSwitch.Normalize("debug"));
        var s = new LabSettings { LogLevel = "nonsense" };
        s.Clamp();
        Assert.Equal("Information", s.LogLevel);
    }

    [Fact]
    public void DiagnosticsBundle_HoldsLogsAndRedactedSettings_NeverTheDatabase()
    {
        var dir = TempFolder();
        try
        {
            var logs = Path.Combine(dir, "logs");
            Directory.CreateDirectory(logs);
            File.WriteAllText(Path.Combine(logs, "hemoiq-20261228.log"), "a line");
            File.WriteAllText(Path.Combine(dir, "hemoiq.db"), "not to be included");
            var connection = new DatabaseConnectionSettings
            {
                Provider = DatabaseProviderKind.SqlServer, Server = "srv", UserName = "sa",
                ProtectedPassword = "secret-blob", Authentication = SqlServerAuthentication.SqlLogin,
            };
            var zipPath = Path.Combine(dir, "out", "diag.zip");
            var result = DiagnosticsBundle.Create(zipPath, LabSettings.CreateDefault(), connection, new DatabaseInfo("SQLite", 10), logs);
            Assert.Equal(1, result.LogFiles);
            using var zip = ZipFile.OpenRead(zipPath);
            var names = zip.Entries.Select(e => e.FullName).ToList();
            Assert.Contains("logs/hemoiq-20261228.log", names);
            Assert.Contains("settings.json", names);
            Assert.Contains("versions.txt", names);
            Assert.DoesNotContain(names, n => n.EndsWith(".db", StringComparison.OrdinalIgnoreCase));
            using var reader = new StreamReader(zip.GetEntry("database-connection.json")!.Open());
            var conn = reader.ReadToEnd();
            Assert.DoesNotContain("secret-blob", conn);
            Assert.DoesNotContain("\"sa\"", conn);
            Assert.Contains(DiagnosticsBundle.Redacted, conn);
            Assert.Contains("\"password\": \"(removed)\"",
                DiagnosticsBundle.RedactedJson(System.Text.Json.Nodes.JsonNode.Parse("{\"nested\":{\"password\":\"x\"}}")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
