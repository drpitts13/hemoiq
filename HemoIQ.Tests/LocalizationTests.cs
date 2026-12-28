using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Controls;
using System.Windows.Data;
using HemoIQ.Localization;
using HemoIQ.Resources;

namespace HemoIQ.Tests;

/// <summary>
/// Localization infrastructure (#40): Resources/Strings.resx, the generated Strings accessor, the
/// {loc:Str Key} markup extension and pseudo-localization (qps-ploc). Tests use their own
/// <see cref="LocalizedStrings"/> instance so they never change the language other tests see.
/// </summary>
public class LocalizationTests
{
    private static void OnSta(Action body)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw new Xunit.Sdk.XunitException(error.ToString());
    }

    private static string AppRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HemoIQ", "HemoIQ.csproj")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "HemoIQ");
    }

    private static IEnumerable<string> XamlFiles() =>
        Directory.EnumerateFiles(AppRoot(), "*.xaml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                        !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    [Fact]
    public void GeneratedAccessor_MatchesTheResx()
    {
        var keys = LocalizedStrings.NeutralKeys();
        Assert.True(keys.Count > 100);
        var properties = typeof(Strings).GetProperties(BindingFlags.Public | BindingFlags.Static).Select(p => p.Name).ToList();
        Assert.True(keys.ToHashSet().SetEquals(properties),
            "Strings.Designer.cs is out of date: run python build/generate_strings.py. " +
            $"Missing: {string.Join(", ", keys.Except(properties))}; extra: {string.Join(", ", properties.Except(keys))}");
        Assert.Equal("_File", Strings.Main_File);
    }

    [Fact]
    public void EveryKeyUsedInXaml_ExistsInTheResources()
    {
        var keys = LocalizedStrings.NeutralKeys().ToHashSet(StringComparer.Ordinal);
        var used = new Regex(@"\{loc:Str (?<k>\w+)\}");
        var missing = new List<string>();
        foreach (var file in XamlFiles())
            foreach (Match m in used.Matches(File.ReadAllText(file)))
                if (!keys.Contains(m.Groups["k"].Value))
                    missing.Add($"{Path.GetFileName(file)}: {m.Groups["k"].Value}");
        Assert.True(missing.Count == 0, "Keys missing from Resources/Strings.resx:\n" + string.Join("\n", missing));
    }

    [Fact]
    public void MissingKey_IsShownBracketed_NotEmpty()
    {
        var loc = new LocalizedStrings();
        Assert.Equal("[No_Such_Key]", loc.Get("No_Such_Key"));
    }

    [Fact]
    public void PseudoLocalization_ChangesEveryString_KeepsAccessKeysAndPlaceholders()
    {
        var english = new LocalizedStrings();
        var pseudo = new LocalizedStrings();
        pseudo.SetLanguage(UiLanguages.Pseudo);
        Assert.Equal(UiLanguages.Pseudo, pseudo.Language);
        foreach (var key in LocalizedStrings.NeutralKeys())
        {
            var en = english.Get(key);
            var ps = pseudo.Get(key);
            Assert.False(en.StartsWith('[') && en.EndsWith(']'), $"{key} is missing in English");
            Assert.NotEqual(en, ps);
            Assert.StartsWith("[", ps);
            Assert.EndsWith("]", ps);
            Assert.True(ps.Length > en.Length, $"{key}: pseudo-localized text should be longer");
            Assert.Equal(en.Count(c => c == '_'), ps.Count(c => c == '_'));
            foreach (Match placeholder in Regex.Matches(en, @"\{\d+\}"))
                Assert.Contains(placeholder.Value, ps);
        }
        Assert.Equal("[_Fíļé ~~]", PseudoLocalizer.Transform("_File"));
    }

    [Fact]
    public void PseudoLocalizer_KeepsTheAccessKeyLetter_AndPlaceholders()
    {
        var text = PseudoLocalizer.Transform("Show the {0} tab");
        Assert.Contains("{0}", text);
        Assert.StartsWith("[Šĥöŵ ţĥé {0} ţåƀ", text);
        Assert.StartsWith("[_F", PseudoLocalizer.Transform("_File"));
    }

    [Fact]
    public void SwitchingLanguage_UpdatesBoundText_AndLeavesTheDataCultureAlone() => OnSta(() =>
    {
        var culture = CultureInfo.CurrentCulture;
        var loc = new LocalizedStrings();
        var text = new TextBlock();
        text.SetBinding(TextBlock.TextProperty, new Binding("[Main_Worklist]") { Source = loc, Mode = BindingMode.OneWay });
        Assert.Equal("Worklist", text.Text);
        loc.SetLanguage(UiLanguages.Pseudo);
        Assert.NotEqual("Worklist", text.Text);
        Assert.Contains("Ŵöŕķļíšţ", text.Text);
        loc.SetLanguage("en");
        Assert.Equal("Worklist", text.Text);
        Assert.Same(culture, CultureInfo.CurrentCulture);
        Assert.Equal("2026-12-25", new DateTime(2026, 12, 25).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    });

    [Fact]
    public void StrExtension_BindsToTheApplicationStrings() => OnSta(() =>
    {
        var text = new TextBlock();
        text.SetBinding(TextBlock.TextProperty, (BindingBase)new StrExtension("Common_Cancel").ProvideValue(null!));
        Assert.Equal("Cancel", text.Text);
        var binding = BindingOperations.GetBinding(text, TextBlock.TextProperty);
        Assert.Same(LocalizedStrings.Instance, binding!.Source);
    });

    [Fact]
    public void Language_IsNormalized()
    {
        Assert.Equal("en", UiLanguages.Normalize(null));
        Assert.Equal("en", UiLanguages.Normalize("klingon"));
        Assert.Equal(UiLanguages.Pseudo, UiLanguages.Normalize("QPS-PLOC"));
    }

    // ── Guard: no view or dialog has hard-coded user-visible English (round 2 #35) ──────

    /// <summary>
    /// Literals a view may keep: antigen names (case-sensitive identifiers, never translated), the
    /// reaction phase tokens used as grid column names, and the product name. Text without letters
    /// (symbols such as "…", "×", "+", numbers) is always allowed.
    /// </summary>
    internal static readonly HashSet<string> AllowedLiterals = new(
        HemoIQ.Models.AntigenConstants.Antigens.Concat(new[] { "HemoIQ", "IS", "37°C", "AHG", "CC", "RT" }),
        StringComparer.Ordinal);

    private static readonly Regex VisibleAttribute = new(
        @"(?<![\w.:])(?<attr>Content|Header|Text|ToolTip|Title|AutomationProperties\.Name|AutomationProperties\.HelpText|ToolTipService\.ToolTip)=""(?<value>[^""{][^""]*)""|" +
        @"<Setter Property=""(?<attr>[\w.]*(?:ToolTip|Text|Content|Header|Title|Name|HelpText))"" Value=""(?<value>[^""{][^""]*)""|" +
        @"(?<attr>StringFormat|TargetNullValue|FallbackValue|ContentStringFormat|HeaderStringFormat)=(?:'(?<value>[^'{][^']*)'|""(?<value>[^""{][^""]*)""|(?<value>[^,}'""{][^,}]*))");

    internal static List<string> HardCodedStrings(string file, string text) =>
        VisibleAttribute.Matches(text)
            .Select(m => (Attr: m.Groups["attr"].Value, Value: System.Net.WebUtility.HtmlDecode(m.Groups["value"].Value)))
            .Where(m => Regex.IsMatch(m.Value, "[A-Za-z]") && !AllowedLiterals.Contains(m.Value.Trim()))
            .Where(m => !(m.Attr.EndsWith("StringFormat", StringComparison.Ordinal) && IsFormatPattern(m.Value)))
            .Select(m => $"{Path.GetFileName(file)}:{m.Attr}={m.Value}")
            .ToList();

    /// <summary>A date or number pattern such as yyyy-MM-dd HH:mm, N2 or 0.0 (not words).</summary>
    private static bool IsFormatPattern(string value) =>
        Regex.IsMatch(value.Trim('\'', ' '), @"^(?:yyyy|yy|MMM|MM|dd|d|HH|H|hh|mm|ss|tt|[NPFCE]\d?|[0#.,:%/\- ])+$");

    [Fact]
    public void EveryViewAndDialog_HasNoHardCodedUserVisibleStrings()
    {
        var files = XamlFiles()
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}Themes{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                        !Path.GetFileName(f).Equals("App.xaml", StringComparison.Ordinal))
            .ToList();
        Assert.True(files.Count > 45, "the guard must see every view and dialog");
        var found = files.SelectMany(f => HardCodedStrings(f, File.ReadAllText(f))).ToList();
        Assert.True(found.Count == 0,
            "Move these strings to Resources/Strings.resx (and Strings.es.resx) and use {loc:Str Key}, or " +
            "{x:Static res:Strings.Key} inside a binding:\n" + string.Join("\n", found));
    }

    /// <summary>UI code builds message boxes from the resources, not from English literals.</summary>
    [Fact]
    public void MessageBoxes_InUiCode_UseTheResources()
    {
        var root = AppRoot();
        var files = Directory.EnumerateFiles(Path.Combine(root, "Views"), "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "ViewModels"), "*.cs", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(root, "MainWindow*.cs"))
            .Append(Path.Combine(root, "App.xaml.cs"));
        var call = new Regex(@"MessageBox\.Show\((?<args>.*?)\);", RegexOptions.Singleline);
        var literal = new Regex(@"\$?@?""(?<v>(?:[^""\\]|\\.)*)""");
        var found = new List<string>();
        foreach (var file in files)
            foreach (Match m in call.Matches(File.ReadAllText(file)))
                foreach (Match l in literal.Matches(m.Groups["args"].Value))
                {
                    var text = Regex.Replace(l.Groups["v"].Value, @"\{[^}]*\}", "");
                    if (Regex.IsMatch(text, "[A-Za-z]{2}") && text.Trim() != "HemoIQ")
                        found.Add($"{Path.GetFileName(file)}: \"{l.Groups["v"].Value}\"");
                }
        Assert.True(found.Count == 0, "Use Strings.Key or Strings.Format(nameof(Strings.Key), ...):\n" + string.Join("\n", found));
    }

    // ── Spanish (draft) ─────────────────────────────────────────────────────────────────

    private static Dictionary<string, string> ReadResx(string name) =>
        System.Xml.Linq.XDocument.Load(Path.Combine(AppRoot(), "Resources", name)).Root!
            .Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "", StringComparer.Ordinal);

    private static List<string> Placeholders(string text) =>
        Regex.Matches(text, @"(?<!\{)\{\d+(?:[,:][^}]*)?\}").Select(m => m.Value).OrderBy(p => p, StringComparer.Ordinal).ToList();

    [Fact]
    public void Spanish_CoversEveryKey_WithTheSamePlaceholdersAndAccessKeys()
    {
        var english = ReadResx("Strings.resx");
        var spanish = ReadResx("Strings.es.resx");
        var problems = new List<string>();
        foreach (var (key, en) in english)
        {
            if (!spanish.TryGetValue(key, out var es)) { problems.Add($"{key}: missing"); continue; }
            if (string.IsNullOrWhiteSpace(es)) problems.Add($"{key}: empty");
            if (!Placeholders(en).SequenceEqual(Placeholders(es)))
                problems.Add($"{key}: placeholders {string.Join(" ", Placeholders(en))} vs {string.Join(" ", Placeholders(es))}");
            if (en.Count(c => c == '_') != es.Count(c => c == '_'))
                problems.Add($"{key}: access-key underscores differ ({en} / {es})");
            // A format string must still format.
            if (Placeholders(en).Count > 0)
            {
                try { _ = string.Format(CultureInfo.InvariantCulture, es, Enumerable.Repeat((object)1, 10).ToArray()); }
                catch (FormatException) { problems.Add($"{key}: not a valid format string"); }
            }
        }
        problems.AddRange(spanish.Keys.Except(english.Keys).Select(k => $"{k}: not in Strings.resx"));
        Assert.True(problems.Count == 0, "Strings.es.resx:\n" + string.Join("\n", problems));
    }

    [Fact]
    public void Spanish_IsOfferedAsAnUnreviewedDraft_AndIsLoadedFromTheSatelliteAssembly()
    {
        var spanish = UiLanguages.All.Single(l => l.Name == UiLanguages.Spanish);
        Assert.Contains("borrador", spanish.Display, StringComparison.Ordinal);
        Assert.Contains("sin revisar", spanish.Display, StringComparison.Ordinal);
        Assert.Equal(UiLanguages.Spanish, UiLanguages.Normalize("ES"));
        var loc = new LocalizedStrings();
        loc.SetLanguage(UiLanguages.Spanish);
        Assert.Equal("_Archivo", loc.Get("Main_File"));
        Assert.Equal("Cancelar", loc.Get("Common_Cancel"));
        // Every key resolves to Spanish text (none falls back to "[key]").
        Assert.DoesNotContain(LocalizedStrings.NeutralKeys(), k => loc.Get(k).StartsWith("[" + k, StringComparison.Ordinal));
    }

    [Fact]
    public void Spanish_KeepsAntigenNamesAndGradeTokens()
    {
        var english = ReadResx("Strings.resx");
        var spanish = ReadResx("Strings.es.resx");
        var tokens = new Regex(@"\b(?:anti-[A-Za-z0-9]+|Fy\(a[+-]b[+-]\)|Jk\(a[+-]b[+-]\)|Kpa|Kpb|Jsa|Jsb|Jka|Jkb|Fya|Fyb|Lea|Leb|Lua|Lub|Xga|NT|MF|AHG|IgG|HL7|FHIR)\b");
        var problems = new List<string>();
        foreach (var (key, en) in english)
            foreach (var token in tokens.Matches(en).Select(m => m.Value).Distinct())
                if (!spanish[key].Contains(token, StringComparison.Ordinal))
                    problems.Add($"{key}: '{token}' is missing from \"{spanish[key]}\"");
        Assert.True(problems.Count == 0, "Antigen, antibody, grade and standard names are not translated:\n" + string.Join("\n", problems));
    }

    [Fact]
    public void DialogButtons_UseTheCommonStrings()
    {
        var common = new Regex(@"<Button\b[^>]*\bContent=""(?<v>Help|Cancel|Close|Save|OK)""");
        var found = XamlFiles().SelectMany(f => common.Matches(File.ReadAllText(f))
            .Select(m => $"{Path.GetFileName(f)}: {m.Groups["v"].Value}")).ToList();
        Assert.True(found.Count == 0, "Use {loc:Str Common_...} for the common buttons:\n" + string.Join("\n", found));
    }

    [Fact]
    public void Guard_DetectsHardCodedStrings()
    {
        Assert.Single(HardCodedStrings("x.xaml", "<Button Content=\"Save\"/>"));
        Assert.Single(HardCodedStrings("x.xaml", "<Setter Property=\"ToolTip\" Value=\"Expired\"/>"));
        Assert.Empty(HardCodedStrings("x.xaml", "<Button Content=\"{loc:Str Common_Save}\"/>"));
        Assert.Empty(HardCodedStrings("x.xaml", "<TextBlock Text=\"{Binding Name}\"/>"));
        Assert.Empty(HardCodedStrings("x.xaml", "<TextBlock Text=\"&#x2713;\"/>"));
        Assert.Empty(HardCodedStrings("x.xaml", "<DataGridTextColumn Header=\"Fya\"/>"));
        Assert.Single(HardCodedStrings("x.xaml", "<TextBlock Text=\"{Binding N, StringFormat='Results: {0}'}\"/>"));
        Assert.Single(HardCodedStrings("x.xaml", "<Run Text=\"{Binding M, TargetNullValue='Not recorded'}\"/>"));
        Assert.Empty(HardCodedStrings("x.xaml", "<Run Text=\"{Binding M, StringFormat={x:Static res:Strings.Search_ResultsCountFormat}}\"/>"));
    }
}
