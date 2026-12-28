using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace HemoIQ.Localization
{
    /// <summary>
    /// The user-interface languages (#40). The UI language only changes the words on screen; data
    /// rules stay as <see cref="Services.AppCulture"/> sets them (dates stored as yyyy-MM-dd, files
    /// written with the invariant culture), whatever language is chosen.
    /// </summary>
    public static class UiLanguages
    {
        public const string Default = "en";

        /// <summary>Pseudo-localization for testing: every string bracketed, accented and lengthened.</summary>
        public const string Pseudo = "qps-ploc";

        /// <summary>Spanish: a draft machine translation that a fluent clinical reviewer must review before clinical use.</summary>
        public const string Spanish = "es";

        /// <summary>Culture name and display name. Add a language by adding Strings.&lt;culture&gt;.resx and a row here.</summary>
        public static IReadOnlyList<(string Name, string Display)> All { get; } = new[]
        {
            (Default, "English"),
            (Spanish, "Español (borrador, sin revisar)"),
            (Pseudo, "Pseudo-localization (test: shows untranslated text)"),
        };

        public static bool IsPseudo(string? name) => string.Equals(name, Pseudo, StringComparison.OrdinalIgnoreCase);

        /// <summary>A supported language name, or <see cref="Default"/>.</summary>
        public static string Normalize(string? name)
        {
            var match = All.FirstOrDefault(l => string.Equals(l.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));
            return match.Name ?? Default;
        }

        /// <summary>The culture used to look up resources (pseudo-localization reads the neutral English).</summary>
        public static CultureInfo ResourceCulture(string name) =>
            IsPseudo(name) ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(Normalize(name));
    }
}
