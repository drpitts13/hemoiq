using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Resources;

namespace HemoIQ.Localization
{
    /// <summary>
    /// The user-interface strings (#40), read from Resources/Strings.resx (neutral English) and its
    /// translations. XAML uses them through <see cref="StrExtension"/> ({loc:Str Key}), which binds to
    /// <see cref="Instance"/>, so changing the language updates open windows; code uses the generated
    /// <see cref="Resources.Strings"/> class. Clinical and analysis text (rule-out explanations, report
    /// text, antibody names) is not in the resources: its wording is validated and a translation needs
    /// clinical review (docs/developer-conventions.md, "Localization").
    /// </summary>
    public sealed class LocalizedStrings : INotifyPropertyChanged
    {
        /// <summary>The application's strings, following the UI language preference.</summary>
        public static LocalizedStrings Instance { get; } = new();

        public const string BaseName = "HemoIQ.Resources.Strings";

        private static readonly ResourceManager Manager = new(BaseName, typeof(LocalizedStrings).Assembly);

        private volatile string _language = UiLanguages.Default;

        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>The UI language name (<see cref="UiLanguages"/>).</summary>
        public string Language => _language;

        public string this[string key] => Get(key);

        /// <summary>The string for <paramref name="key"/> in the UI language; "[key]" when the key does not exist.</summary>
        public string Get(string key)
        {
            var language = _language;
            var text = Manager.GetString(key, UiLanguages.ResourceCulture(language));
            if (text == null) return "[" + key + "]";
            return UiLanguages.IsPseudo(language) ? PseudoLocalizer.Transform(text) : text;
        }

        /// <summary><see cref="Get"/> with string.Format placeholders, formatted with the current (data) culture.</summary>
        public string Format(string key, params object?[] args) =>
            string.Format(CultureInfo.CurrentCulture, Get(key), args);

        /// <summary>Switches the UI language; bindings to this instance update at once.</summary>
        public void SetLanguage(string? name)
        {
            var normalized = UiLanguages.Normalize(name);
            if (normalized == _language) return;
            _language = normalized;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        }

        /// <summary>Every key in the neutral resources.</summary>
        public static IReadOnlyList<string> NeutralKeys()
        {
            var set = Manager.GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: true);
            if (set == null) return Array.Empty<string>();
            return set.Cast<DictionaryEntry>().Select(e => (string)e.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
        }
    }
}
