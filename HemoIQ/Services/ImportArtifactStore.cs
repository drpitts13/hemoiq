using System;
using System.IO;
using System.Text.RegularExpressions;

namespace HemoIQ.Services
{
    public sealed class ImportArtifactStore
    {
        public string DirectoryPath { get; }

        private readonly Data.DatabaseService? _sharedDatabase;

        public ImportArtifactStore(string directoryPath)
        {
            DirectoryPath = directoryPath;
        }

        /// <summary>
        /// The store for this database: a folder beside a SQLite file, or the shared SQL Server
        /// database itself, so that every workstation can open and verify the file.
        /// </summary>
        public static ImportArtifactStore For(Data.DatabaseService db) =>
            db.IsSqlServer ? new ImportArtifactStore(db) : new ImportArtifactStore(db.ArtifactDirectory);

        private ImportArtifactStore(Data.DatabaseService sharedDatabase)
        {
            DirectoryPath = sharedDatabase.ArtifactDirectory;
            _sharedDatabase = sharedDatabase;
        }

        public string Save(byte[] bytes, string? vendor, string? lotNumber, string? format, string sha256)
        {
            var ext = string.IsNullOrWhiteSpace(format) ? "bin" : format.Trim().TrimStart('.');
            if (ext.Equals("antigram", StringComparison.OrdinalIgnoreCase)) ext = "pdf";
            var name = $"{Sanitize(vendor)}_{Sanitize(lotNumber)}_{sha256[..Math.Min(12, sha256.Length)]}.{ext}";
            if (_sharedDatabase != null)
                return _sharedDatabase.SaveImportArtifact(bytes, name, sha256);
            Directory.CreateDirectory(DirectoryPath);
            var path = Path.Combine(DirectoryPath, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        private static string Sanitize(string? value)
        {
            var trimmed = string.IsNullOrWhiteSpace(value) ? "unknown" : value.Trim();
            var safe = Regex.Replace(trimmed, @"[^A-Za-z0-9._-]+", "_");
            return safe.Length > 40 ? safe[..40] : safe;
        }
    }
}
