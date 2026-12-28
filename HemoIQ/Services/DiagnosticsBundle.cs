using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HemoIQ.Data;
using HemoIQ.Data.Providers;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>What a diagnostics bundle holds (for the confirmation message).</summary>
    public sealed record DiagnosticsBundleResult(string Path, int LogFiles, IReadOnlyList<string> Entries);

    /// <summary>
    /// Help &gt; Create Diagnostics Bundle (#47): one zip for support with the application logs, this
    /// workstation's Preferences and database connection with secrets removed, the software and component
    /// versions, the environment and the database's schema version. It never contains the database, a
    /// backup, an archive, saved reaction drafts or any other patient data; the logs themselves hold none
    /// (LogPrivacyGuardTests).
    /// </summary>
    public static class DiagnosticsBundle
    {
        public const string Redacted = "(removed)";

        /// <summary>Setting names whose values are never put in the bundle.</summary>
        private static readonly Regex SecretName = new("password|secret|token|apikey|api_key|credential|privatekey|connectionstring",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static string DefaultFileName(DateTime now) =>
            $"hemoiq-diagnostics-{now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.zip";

        /// <summary>Writes the bundle to <paramref name="zipPath"/> (replacing a file of that name).</summary>
        /// <param name="logDirectory">The log folder; <see cref="AppLog.LogDirectory"/> when null.</param>
        public static DiagnosticsBundleResult Create(string zipPath, LabSettings settings, DatabaseConnectionSettings connection,
            DatabaseInfo database, string? logDirectory = null, DateTime? now = null)
        {
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentNullException.ThrowIfNull(connection);
            ArgumentNullException.ThrowIfNull(database);
            var at = now ?? DateTime.Now;
            var logs = RollingFileLoggerProviderFiles(logDirectory ?? AppLog.LogDirectory);
            var entries = new List<string>();
            var dir = Path.GetDirectoryName(Path.GetFullPath(zipPath));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (File.Exists(zipPath)) File.Delete(zipPath);
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                foreach (var log in logs)
                {
                    // Read shared: the application may be writing today's file.
                    using var source = new FileStream(log.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    var entry = zip.CreateEntry("logs/" + log.Name, CompressionLevel.Optimal);
                    using var target = entry.Open();
                    source.CopyTo(target);
                    entries.Add(entry.FullName);
                }
                Add(zip, entries, "settings.json", RedactedJson(JsonSerializer.SerializeToNode(settings)));
                Add(zip, entries, "database-connection.json", RedactedJson(JsonSerializer.SerializeToNode(connection), "UserName", "ProtectedPassword"));
                Add(zip, entries, "versions.txt", Versions(database, at));
                Add(zip, entries, "README.txt",
                    "HemoIQ diagnostics bundle for support.\r\n" +
                    "Contains: application logs, Preferences and database connection with secrets removed, versions, environment and the schema version.\r\n" +
                    "Does not contain: the database, backups, archives, reaction drafts or other patient data.\r\n");
            }
            AppLog.Info($"Diagnostics bundle written with {logs.Count} log file(s)");
            return new DiagnosticsBundleResult(zipPath, logs.Count, entries);
        }

        private static IReadOnlyList<FileInfo> RollingFileLoggerProviderFiles(string directory) =>
            Logging.RollingFileLoggerProvider.LogFiles(directory);

        private static void Add(ZipArchive zip, List<string> entries, string name, string text)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write(text);
            entries.Add(name);
        }

        /// <summary>The JSON with every secret-looking value, and each named property, replaced by <see cref="Redacted"/>.</summary>
        public static string RedactedJson(JsonNode? node, params string[] alsoRemove)
        {
            Redact(node, alsoRemove);
            return node?.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) ?? "{}";
        }

        private static void Redact(JsonNode? node, string[] alsoRemove)
        {
            switch (node)
            {
                case JsonObject obj:
                    foreach (var key in obj.Select(p => p.Key).ToList())
                    {
                        if (SecretName.IsMatch(key) || alsoRemove.Contains(key, StringComparer.OrdinalIgnoreCase))
                        {
                            if (obj[key] is not null) obj[key] = Redacted;
                        }
                        else Redact(obj[key], alsoRemove);
                    }
                    break;
                case JsonArray array:
                    foreach (var item in array) Redact(item, alsoRemove);
                    break;
            }
        }

        private static string Versions(DatabaseInfo database, DateTime at)
        {
            var sb = new StringBuilder();
            sb.AppendLine(CultureInfo.InvariantCulture, $"{SoftwareIdentity.ProductName} {SoftwareIdentity.Version}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"Created: {at.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"Operating system: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
            sb.AppendLine(CultureInfo.InvariantCulture, $".NET: {RuntimeInformation.FrameworkDescription} ({RuntimeInformation.ProcessArchitecture})");
            sb.AppendLine(CultureInfo.InvariantCulture, $"Culture: {CultureInfo.CurrentCulture.Name} / {CultureInfo.CurrentUICulture.Name}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"Program folder: {AppContext.BaseDirectory}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"Database provider: {database.ProviderName}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"Database schema version: {database.SchemaVersion} (this software: {DatabaseService.LatestSchemaVersion})");
            sb.AppendLine(CultureInfo.InvariantCulture, $"Log level: {AppLog.Level.MinimumLevel}");
            sb.AppendLine();
            sb.AppendLine("Loaded components:");
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic)
                         .Select(a => a.GetName()).OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase))
                sb.AppendLine(CultureInfo.InvariantCulture, $"  {asm.Name} {asm.Version}");
            return sb.ToString();
        }
    }

    /// <summary>The two facts about the database a diagnostics bundle records.</summary>
    public sealed record DatabaseInfo(string ProviderName, int SchemaVersion)
    {
        public static DatabaseInfo From(DatabaseService db)
        {
            ArgumentNullException.ThrowIfNull(db);
            return new DatabaseInfo(db.IsSqlServer ? "SQL Server" : "SQLite", db.SchemaVersion);
        }
    }
}
