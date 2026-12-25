using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>
    /// The optional report logo (#37). Preferences copies the chosen PNG or JPEG into the data folder
    /// (<see cref="AppDataPaths.Root"/>) under a name that carries a hash of its content, so a
    /// different image gives a different report template version, and the report never depends on
    /// the original file staying where it was.
    /// </summary>
    public static class ReportLogo
    {
        /// <summary>Largest logo file accepted.</summary>
        public const long MaxBytes = 512 * 1024;

        public const string FilePrefix = "report-logo-";

        /// <summary>Height the logo is drawn at on PDF and printed reports, in points.</summary>
        public const double DrawHeightPoints = 48;

        /// <summary>
        /// Checks a chosen image and copies it into <paramref name="dataFolder"/>. Returns the file
        /// name to store in <see cref="LabSettings.ReportLogoFile"/>. Throws
        /// <see cref="ArgumentException"/> with a reason when the file is not a PNG or JPEG, is empty,
        /// or is larger than <see cref="MaxBytes"/>.
        /// </summary>
        public static string Import(string sourcePath, string dataFolder)
        {
            var info = new FileInfo(sourcePath);
            if (!info.Exists) throw new ArgumentException("The logo file was not found.");
            if (info.Length == 0) throw new ArgumentException("The logo file is empty.");
            if (info.Length > MaxBytes)
                throw new ArgumentException($"The logo is {info.Length / 1024} KB; the limit is {MaxBytes / 1024} KB. Save a smaller image and choose it again.");
            var bytes = File.ReadAllBytes(sourcePath);
            var extension = DetectExtension(bytes)
                ?? throw new ArgumentException("The logo must be a PNG or JPEG image.");
            var name = FilePrefix + Convert.ToHexString(SHA256.HashData(bytes))[..12].ToLowerInvariant() + extension;
            Directory.CreateDirectory(dataFolder);
            var target = Path.Combine(dataFolder, name);
            if (!File.Exists(target)) File.WriteAllBytes(target, bytes);
            return name;
        }

        /// <summary>".png" or ".jpg" from the file signature, or null for anything else.</summary>
        public static string? DetectExtension(byte[] bytes)
        {
            byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
            if (bytes.Length >= png.Length && bytes.Take(png.Length).SequenceEqual(png)) return ".png";
            if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return ".jpg";
            return null;
        }

        /// <summary>The full path of the configured logo, or null when none is set or the file is missing or not an image.</summary>
        public static string? Resolve(LabSettings settings, string? dataFolder = null)
        {
            var name = (settings.ReportLogoFile ?? "").Trim();
            if (name.Length == 0 || name.IndexOfAny(['/', '\\', ':']) >= 0) return null;
            var path = Path.Combine(dataFolder ?? AppDataPaths.Root, name);
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length == 0 || info.Length > MaxBytes) return null;
                return DetectExtension(File.ReadAllBytes(path)) == null ? null : path;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
