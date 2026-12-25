using System;
using System.IO;
using System.Reflection;

namespace HemoIQ.Services
{
    /// <summary>
    /// Reads the versioned data tables embedded in the HemoIQ assembly (HemoIQ/Resources/Data/*.json,
    /// logical name "HemoIQ.Data.{file}"): antibody priors, the ISBT allele catalog and antigen-negative
    /// donor frequencies. Each table carries its own source and version fields.
    /// </summary>
    public static class EmbeddedData
    {
        public static string ReadText(string fileName)
        {
            var name = "HemoIQ.Data." + fileName;
            using var stream = typeof(EmbeddedData).Assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"The embedded data table {name} is missing from the build.");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }
}
