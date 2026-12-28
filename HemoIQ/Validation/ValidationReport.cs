using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HemoIQ.Data;
using HemoIQ.Data.Providers;
using HemoIQ.Services;
using HemoIQ.Services.Updates;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;

namespace HemoIQ.Validation
{
    /// <summary>Pass, fail, or not available (the evidence for a section was not present).</summary>
    public enum EvidenceStatus { Pass, Fail, NotAvailable, Note }

    /// <summary>One section of the validation report.</summary>
    public sealed record EvidenceSection(string Title, EvidenceStatus Status, string Summary, IReadOnlyList<string> Lines);

    /// <summary>One installed file: path relative to the program folder, size and SHA-256.</summary>
    public sealed record InstalledFile(
        [property: JsonPropertyName("path")] string Path,
        [property: JsonPropertyName("size")] long Size,
        [property: JsonPropertyName("sha256")] string Sha256);

    /// <summary>
    /// The list of installed files the release build writes into the program folder (installed-files.json,
    /// build/Write-InstalledFilesList.ps1), against which an installation is checked.
    /// </summary>
    public sealed class InstalledFilesList
    {
        public const string FileName = "installed-files.json";
        public const string SchemaName = "hemoiq-installed-files";

        [JsonPropertyName("schema")] public string Schema { get; set; } = "";
        [JsonPropertyName("version")] public string Version { get; set; } = "";
        [JsonPropertyName("files")] public List<InstalledFile> Files { get; set; } = new();
    }

    /// <summary>The database the report describes: its provider, where it is and its schema version, read without changing it.</summary>
    public sealed record DatabaseSchemaInfo(string Provider, string Location, int? SchemaVersion, string Message);

    /// <summary>What <see cref="ValidationReport.Write"/> produced.</summary>
    public sealed record ValidationReportResult(string Folder, string SummaryPath, bool Passed, IReadOnlyList<EvidenceSection> Sections, SelfTestResult SelfTest);

    /// <summary>
    /// The IQ/OQ evidence bundle for a laboratory's validation file (#45): <c>HemoIQ.exe --validation-report &lt;folder&gt;</c>
    /// or Tools &gt; Validation Report. It writes a new folder with
    /// <list type="bullet">
    /// <item><c>summary.html</c>: the readable summary (print it to PDF for the validation file);</item>
    /// <item><c>evidence.json</c>: every section, machine-readable;</item>
    /// <item><c>installed-files.csv</c>: size and SHA-256 of every file in the program folder;</item>
    /// <item><c>self-test.txt</c>: the built-in self-test (<see cref="SelfTest"/>).</item>
    /// </list>
    /// Installation qualification: the program files against the installed-files list of the release, and the release
    /// manifest (and its signature) when one is given or lies beside the program. Operational qualification: the self-test.
    /// The laboratory database is opened read-only, only to read its schema version.
    /// </summary>
    public static class ValidationReport
    {
        public const string ManifestFileName = "release-manifest.json";

        private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

        /// <summary>Writes the bundle into a new sub-folder of <paramref name="parentFolder"/>.</summary>
        /// <param name="programFolder">The installed program (the running program's folder).</param>
        /// <param name="manifestPath">A release-manifest.json; when null, one in <paramref name="programFolder"/> is used if present.</param>
        /// <param name="database">The laboratory database's schema information (<see cref="ReadSchema"/>).</param>
        public static ValidationReportResult Write(string parentFolder, string programFolder, string? manifestPath,
            DatabaseSchemaInfo database, bool includeStudy = true, IProgress<string>? progress = null, DateTime? now = null)
        {
            ArgumentNullException.ThrowIfNull(database);
            var at = now ?? DateTime.Now;
            var folder = Path.Combine(Path.GetFullPath(parentFolder),
                $"HemoIQ-validation-{SafeName(SoftwareIdentity.Version)}-{at.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}");
            Directory.CreateDirectory(folder);

            progress?.Report("Hashing the installed files");
            var files = HashFolder(programFolder);
            var sections = new List<EvidenceSection>
            {
                Identity(at),
                Environment_(programFolder),
                InstalledFiles(programFolder, files),
                Manifest(manifestPath ?? Path.Combine(programFolder, ManifestFileName), manifestPath != null),
                Database(database),
            };
            progress?.Report("Running the self-test");
            var selfTest = SelfTest.Run(includeStudy, progress);
            sections.Add(new EvidenceSection("Operational qualification: built-in self-test",
                selfTest.Passed ? EvidenceStatus.Pass : EvidenceStatus.Fail,
                $"{selfTest.Checks.Count(c => c.Passed)} of {selfTest.Checks.Count} checks passed in {selfTest.Duration.TotalSeconds:0} s" +
                (selfTest.StudySkipped ? " (antibody study not run)" : ""),
                selfTest.Checks.Select(c => $"{(c.Passed ? "PASS" : "FAIL")} {c.Id} {c.Name}: {c.Detail}").ToList()));

            var passed = sections.All(s => s.Status != EvidenceStatus.Fail);
            File.WriteAllText(Path.Combine(folder, "self-test.txt"), selfTest.ToText(), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(folder, "installed-files.csv"), ToCsv(files), new UTF8Encoding(true));
            File.WriteAllText(Path.Combine(folder, "evidence.json"), JsonSerializer.Serialize(new
            {
                product = SoftwareIdentity.ProductName,
                version = SoftwareIdentity.Version,
                generatedAt = at.ToString("yyyy-MM-ddTHH:mm:ssK", CultureInfo.InvariantCulture),
                result = passed ? "Pass" : "Fail",
                sections,
                selfTest = new { selfTest.Passed, selfTest.Duration, selfTest.Study, selfTest.StudySkipped, selfTest.Checks },
            }, Json), new UTF8Encoding(false));
            var summary = Path.Combine(folder, "summary.html");
            File.WriteAllText(summary, ToHtml(at, passed, sections), new UTF8Encoding(false));
            AppLog.Info($"Validation report written ({(passed ? "pass" : "fail")}) to {folder}");
            return new ValidationReportResult(folder, summary, passed, sections, selfTest);
        }

        // ── Sections ────────────────────────────────────────────────────────

        private static EvidenceSection Identity(DateTime at) => new("Software identity", EvidenceStatus.Note,
            $"{SoftwareIdentity.ProductName} {SoftwareIdentity.Version}", new[]
            {
                $"Product: {SoftwareIdentity.ProductName}",
                $"Version: {SoftwareIdentity.Version}",
                $"Report generated: {at.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)}",
                $"Generated by (Windows login): {Environment.UserDomainName}\\{Environment.UserName}",
                $"Intended use: {SoftwareIdentity.IntendedUse}",
            });

        private static EvidenceSection Environment_(string programFolder) => new("Environment", EvidenceStatus.Note,
            RuntimeInformation.OSDescription, new[]
            {
                $"Computer: {Environment.MachineName}",
                $"Operating system: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})",
                $".NET runtime: {RuntimeInformation.FrameworkDescription} ({RuntimeInformation.ProcessArchitecture})",
                $"Culture: {CultureInfo.CurrentCulture.Name}; UI culture: {CultureInfo.CurrentUICulture.Name}",
                $"Time zone: {TimeZoneInfo.Local.Id}",
                $"Program folder: {programFolder}",
                $"Data folder: {AppDataPaths.Root}",
            });

        /// <summary>Installation qualification: every program file against the release's installed-files list.</summary>
        public static EvidenceSection InstalledFiles(string programFolder, IReadOnlyList<InstalledFile> files)
        {
            var lines = new List<string> { $"{files.Count} file(s) in the program folder; size and SHA-256 of each in installed-files.csv." };
            var listPath = Path.Combine(programFolder, InstalledFilesList.FileName);
            if (!File.Exists(listPath))
            {
                lines.Add($"{InstalledFilesList.FileName} is not in the program folder (a developer build), so the files cannot be compared with a release.");
                return new EvidenceSection("Installation qualification: program files", EvidenceStatus.NotAvailable,
                    "no installed-files list to compare with", lines);
            }
            InstalledFilesList? list;
            try
            {
                list = JsonSerializer.Deserialize<InstalledFilesList>(File.ReadAllBytes(listPath));
            }
            catch (JsonException ex)
            {
                lines.Add($"{InstalledFilesList.FileName} could not be read: {ex.Message}");
                return new EvidenceSection("Installation qualification: program files", EvidenceStatus.Fail, "the installed-files list is unreadable", lines);
            }
            if (list == null || list.Schema != InstalledFilesList.SchemaName)
            {
                lines.Add($"{InstalledFilesList.FileName} is not a HemoIQ installed-files list.");
                return new EvidenceSection("Installation qualification: program files", EvidenceStatus.Fail, "the installed-files list is not valid", lines);
            }
            var problems = CompareWithList(files, list);
            if (!string.Equals(list.Version, SoftwareIdentity.Version, StringComparison.Ordinal))
                problems.Insert(0, $"The list is for version {list.Version}, the program is {SoftwareIdentity.Version}.");
            lines.Add($"Installed-files list of version {list.Version}: {list.Files.Count} file(s).");
            lines.AddRange(problems.Count == 0 ? new[] { "Every listed file is present with the same size and SHA-256." } : problems);
            return new EvidenceSection("Installation qualification: program files",
                problems.Count == 0 ? EvidenceStatus.Pass : EvidenceStatus.Fail,
                problems.Count == 0 ? $"all {list.Files.Count} listed files match" : $"{problems.Count} difference(s)", lines);
        }

        /// <summary>Missing, changed and unexpected files (the uninstaller Inno Setup adds and the list itself are expected).</summary>
        public static List<string> CompareWithList(IReadOnlyList<InstalledFile> files, InstalledFilesList list)
        {
            ArgumentNullException.ThrowIfNull(files);
            ArgumentNullException.ThrowIfNull(list);
            var present = files.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
            var problems = new List<string>();
            foreach (var expected in list.Files)
            {
                if (!present.TryGetValue(expected.Path, out var actual))
                    problems.Add($"Missing: {expected.Path}");
                else if (actual.Size != expected.Size || !string.Equals(actual.Sha256, expected.Sha256, StringComparison.OrdinalIgnoreCase))
                    problems.Add($"Changed: {expected.Path} (SHA-256 {actual.Sha256}, expected {expected.Sha256})");
            }
            var listed = list.Files.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var extra in files.Where(f => !listed.Contains(f.Path) && !IsExpectedExtra(f.Path)))
                problems.Add($"Not in the release: {extra.Path}");
            return problems;
        }

        private static bool IsExpectedExtra(string path) =>
            string.Equals(path, InstalledFilesList.FileName, StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(path).StartsWith("unins", StringComparison.OrdinalIgnoreCase) && !path.Contains('/', StringComparison.Ordinal);

        /// <summary>The release manifest: product and version, its signature, and any listed file that lies beside it.</summary>
        public static EvidenceSection Manifest(string path, bool explicitlyGiven)
        {
            const string title = "Installation qualification: release manifest";
            var lines = new List<string> { $"Manifest: {path}" };
            if (!File.Exists(path))
            {
                lines.Add(explicitlyGiven ? "The manifest was not found." : "No release-manifest.json beside the program. Give the downloaded one with --manifest <path> to include it.");
                return new EvidenceSection(title, explicitlyGiven ? EvidenceStatus.Fail : EvidenceStatus.NotAvailable,
                    explicitlyGiven ? "manifest not found" : "no manifest given", lines);
            }
            var problems = new List<string>();
            var bytes = File.ReadAllBytes(path);
            ReleaseManifest manifest;
            try
            {
                manifest = ReleaseManifest.Parse(bytes);
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or FormatException)
            {
                lines.Add("Not a HemoIQ release manifest: " + ex.Message);
                return new EvidenceSection(title, EvidenceStatus.Fail, "manifest unreadable", lines);
            }
            lines.Add($"Product {manifest.Product}, version {manifest.Version}, tag {manifest.Tag}, commit {manifest.Commit}, date {manifest.Date}");
            if (!string.Equals(manifest.Version, SoftwareIdentity.Version, StringComparison.Ordinal))
                problems.Add($"The manifest is for version {manifest.Version}, the program is {SoftwareIdentity.Version}.");
            var sig = path + UpdateCheckService.SignatureSuffix;
            if (!File.Exists(sig))
                lines.Add("Signature: no .sig file beside the manifest (an unsigned release).");
            else if (string.IsNullOrWhiteSpace(ReleaseSigningKey.PublicKeySpkiBase64))
                lines.Add("Signature: present, but this build has no release-signing public key to verify it with.");
            else if (UpdateCheckService.VerifySignature(bytes, File.ReadAllBytes(sig), ReleaseSigningKey.PublicKeySpkiBase64))
                lines.Add("Signature: verified with the release-signing key built into HemoIQ.");
            else
                problems.Add("Signature: does NOT verify with the release-signing key built into HemoIQ.");
            var dir = Path.GetDirectoryName(path) ?? ".";
            foreach (var f in manifest.Files)
            {
                var file = Path.Combine(dir, Path.GetFileName(f.Name));
                if (!File.Exists(file))
                {
                    lines.Add($"{f.Name}: not beside the manifest (not checked).");
                    continue;
                }
                var hash = Sha256(file);
                if (new FileInfo(file).Length == f.Size && string.Equals(hash, f.Sha256, StringComparison.OrdinalIgnoreCase))
                    lines.Add($"{f.Name}: size and SHA-256 match.");
                else
                    problems.Add($"{f.Name}: SHA-256 {hash} does not match the manifest ({f.Sha256}).");
            }
            lines.AddRange(problems);
            return new EvidenceSection(title, problems.Count == 0 ? EvidenceStatus.Pass : EvidenceStatus.Fail,
                problems.Count == 0 ? $"version {manifest.Version} matches" : $"{problems.Count} problem(s)", lines);
        }

        private static EvidenceSection Database(DatabaseSchemaInfo db)
        {
            var lines = new List<string>
            {
                $"Provider: {db.Provider}",
                $"Database: {db.Location}",
                $"Schema version: {(db.SchemaVersion?.ToString(CultureInfo.InvariantCulture) ?? "unknown")}; this software's schema version: {DatabaseService.LatestSchemaVersion}",
                "Only the schema version was read; the report does not open or change laboratory data.",
            };
            if (db.Message.Length > 0) lines.Add(db.Message);
            var status = db.SchemaVersion switch
            {
                null => EvidenceStatus.NotAvailable,
                var v when v > DatabaseService.LatestSchemaVersion => EvidenceStatus.Fail,
                _ => EvidenceStatus.Pass,
            };
            var summary = db.SchemaVersion switch
            {
                null => "schema version not read",
                var v when v > DatabaseService.LatestSchemaVersion => $"the database (version {v}) is newer than this software",
                var v when v < DatabaseService.LatestSchemaVersion => $"version {v}; HemoIQ upgrades it to {DatabaseService.LatestSchemaVersion} when it opens it",
                var v => $"version {v}, current",
            };
            return new EvidenceSection("Laboratory database", status, summary, lines);
        }

        // ── Reading the schema version without changing the database ─────────────

        /// <summary>
        /// The schema version of the configured laboratory database (the same choice the application makes:
        /// a SQL Server connection, else the SQLite file), read without migrating or writing anything.
        /// </summary>
        public static DatabaseSchemaInfo ReadSchema(DatabaseConnectionSettings? connection, string sqlitePath)
        {
            if (connection?.IsSqlServer == true)
            {
                try
                {
                    var builder = new SqlConnectionStringBuilder(connection.BuildSqlServerConnectionString()) { ApplicationIntent = ApplicationIntent.ReadOnly };
                    using var conn = new SqlConnection(builder.ConnectionString);
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = "IF OBJECT_ID(N'schema_version', N'U') IS NULL SELECT 0 ELSE SELECT version FROM schema_version WHERE id = 1";
                    var value = cmd.ExecuteScalar();
                    return new DatabaseSchemaInfo("SQL Server", connection.DisplayName,
                        value == null || value is DBNull ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture), "");
                }
                catch (Exception ex) when (ex is SqlException or InvalidOperationException or ArgumentException)
                {
                    return new DatabaseSchemaInfo("SQL Server", connection.DisplayName, null, "The server could not be reached: " + ex.Message);
                }
            }
            return ReadSqliteSchema(sqlitePath);
        }

        /// <summary>PRAGMA user_version of a SQLite file opened read-only; null when there is no file yet.</summary>
        public static DatabaseSchemaInfo ReadSqliteSchema(string path)
        {
            if (!File.Exists(path))
                return new DatabaseSchemaInfo("SQLite", path, null, "No database file yet (HemoIQ creates it when it first starts).");
            try
            {
                using var conn = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false,
                }.ToString());
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "PRAGMA user_version";
                return new DatabaseSchemaInfo("SQLite", path, Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture), "");
            }
            catch (SqliteException ex)
            {
                return new DatabaseSchemaInfo("SQLite", path, null, "The file could not be read: " + ex.Message);
            }
        }

        // ── Files and formats ─────────────────────────────────────────────────

        /// <summary>Every file under <paramref name="folder"/>, with its path relative to it ('/' separated), size and SHA-256.</summary>
        public static IReadOnlyList<InstalledFile> HashFolder(string folder)
        {
            var root = Path.GetFullPath(folder);
            return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .Select(f => new InstalledFile(Path.GetRelativePath(root, f).Replace('\\', '/'), new FileInfo(f).Length, Sha256(f)))
                .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static string Sha256(string file)
        {
            using var stream = File.OpenRead(file);
            return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }

        private static string ToCsv(IEnumerable<InstalledFile> files)
        {
            var sb = new StringBuilder("path,size,sha256\r\n");
            foreach (var f in files)
                sb.Append('"').Append(f.Path.Replace("\"", "\"\"", StringComparison.Ordinal)).Append("\",")
                  .Append(f.Size.ToString(CultureInfo.InvariantCulture)).Append(',').Append(f.Sha256).Append("\r\n");
            return sb.ToString();
        }

        private static string SafeName(string text) =>
            new(text.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' ? c : '_').ToArray());

        public static string StatusText(EvidenceStatus s) => s switch
        {
            EvidenceStatus.Pass => "Pass",
            EvidenceStatus.Fail => "FAIL",
            EvidenceStatus.NotAvailable => "Not available",
            _ => "Recorded",
        };

        private static string ToHtml(DateTime at, bool passed, IReadOnlyList<EvidenceSection> sections)
        {
            static string E(string s) => WebUtility.HtmlEncode(s);
            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\"><title>HemoIQ validation report</title>\n")
              .Append("<style>body{font-family:Segoe UI,Arial,sans-serif;margin:2em;max-width:60em}table{border-collapse:collapse;width:100%}")
              .Append("td,th{border:1px solid #888;padding:4px 8px;text-align:left;vertical-align:top}.Pass{color:#060}.FAIL{color:#a00;font-weight:bold}")
              .Append("li{font-family:Consolas,monospace;font-size:90%}</style></head><body>\n")
              .Append(CultureInfo.InvariantCulture, $"<h1>HemoIQ {E(SoftwareIdentity.Version)}: installation and operational qualification evidence</h1>\n")
              .Append(CultureInfo.InvariantCulture, $"<p>Generated {E(at.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture))}. ")
              .Append(CultureInfo.InvariantCulture, $"Overall result: <strong class=\"{(passed ? "Pass" : "FAIL")}\">{(passed ? "Pass" : "FAIL")}</strong> ")
              .Append("(no section failed; &ldquo;Not available&rdquo; sections had no evidence to check).</p>\n")
              .Append("<p>This is evidence for the laboratory&rsquo;s own validation of the installed version. It does not replace the laboratory&rsquo;s ")
              .Append("validation plan, its review and approval, or testing with the laboratory&rsquo;s own panels and procedures. ")
              .Append("HemoIQ results are decision-support evidence, not a diagnosis.</p>\n")
              .Append("<table><tr><th>Section</th><th>Result</th><th>Summary</th></tr>\n");
            foreach (var s in sections)
                sb.Append(CultureInfo.InvariantCulture, $"<tr><td>{E(s.Title)}</td><td class=\"{StatusText(s.Status)}\">{E(StatusText(s.Status))}</td><td>{E(s.Summary)}</td></tr>\n");
            sb.Append("</table>\n");
            foreach (var s in sections)
            {
                sb.Append(CultureInfo.InvariantCulture, $"<h2>{E(s.Title)}: <span class=\"{StatusText(s.Status)}\">{E(StatusText(s.Status))}</span></h2>\n<ul>\n");
                foreach (var line in s.Lines) sb.Append(CultureInfo.InvariantCulture, $"<li>{E(line)}</li>\n");
                sb.Append("</ul>\n");
            }
            sb.Append("<h2>Review</h2><table><tr><th>Reviewed by</th><th>Signature</th><th>Date</th></tr><tr><td>&nbsp;</td><td></td><td></td></tr></table>\n")
              .Append("</body></html>\n");
            return sb.ToString();
        }
    }
}
