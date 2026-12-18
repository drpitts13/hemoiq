using System;

namespace HemoIQ.Data
{
    /// <summary>Lab-wide Preferences as stored in the shared database, with the version used to detect concurrent saves.</summary>
    public sealed record SharedSettingsRecord(long Version, string SettingsJson, string UpdatedAtUtc, string UpdatedBy);

    /// <summary>
    /// The artifact path stored for an import whose source file is kept in the shared database
    /// instead of in a folder: <c>hemoiq-db:{sha256}/{file name}</c>.
    /// </summary>
    public static class ImportArtifactReference
    {
        public const string Prefix = "hemoiq-db:";

        public static string Create(string sha256, string fileName) => $"{Prefix}{sha256}/{fileName}";

        public static bool TryParse(string? path, out string sha256, out string fileName)
        {
            sha256 = fileName = string.Empty;
            if (string.IsNullOrWhiteSpace(path) || !path.StartsWith(Prefix, StringComparison.Ordinal)) return false;
            var rest = path[Prefix.Length..];
            var slash = rest.IndexOf('/');
            if (slash <= 0 || slash == rest.Length - 1) return false;
            sha256 = rest[..slash];
            fileName = rest[(slash + 1)..];
            return true;
        }
    }
}
