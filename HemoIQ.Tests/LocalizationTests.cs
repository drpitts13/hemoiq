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

    // ── Guard: the migrated views have no hard-coded user-visible English ─────────────

    /// <summary>Views whose strings are all in the resources.</summary>
    private static readonly string[] MigratedViews = { "MainWindow.xaml", "WorklistView.xaml", "HomeView.xaml" };

    /// <summary>Reviewed literals in the migrated views: file, attribute and value, with the reason.</summary>
    private static readonly Dictionary<string, string> ReviewedLiterals = new(StringComparer.Ordinal)
    {
        ["MainWindow.xaml:Title=HemoIQ"] = "product name, not translated",
    };

    private static readonly Regex VisibleAttribute = new(
        @"(?<![\w.])(?<attr>Content|Header|Text|ToolTip|Title|AutomationProperties\.Name|AutomationProperties\.HelpText)=""(?<value>[^""{][^""]*)""|" +
        @"<Setter Property=""(?<attr>ToolTip|Text|Content|Header)"" Value=""(?<value>[^""{][^""]*)""");

    internal static List<string> HardCodedStrings(string file, string text) =>
        VisibleAttribute.Matches(text)
            .Where(m => Regex.IsMatch(System.Net.WebUtility.HtmlDecode(m.Groups["value"].Value), "[A-Za-z]"))
            .Select(m => $"{Path.GetFileName(file)}:{m.Groups["attr"].Value}={m.Groups["value"].Value}")
            .Where(entry => !ReviewedLiterals.ContainsKey(entry))
            .ToList();

    [Fact]
    public void MigratedViews_HaveNoHardCodedUserVisibleStrings()
    {
        var found = XamlFiles().Where(f => MigratedViews.Contains(Path.GetFileName(f)))
            .SelectMany(f => HardCodedStrings(f, File.ReadAllText(f))).ToList();
        Assert.Equal(MigratedViews.Length, XamlFiles().Count(f => MigratedViews.Contains(Path.GetFileName(f))));
        Assert.True(found.Count == 0, "Move these strings to Resources/Strings.resx and use {loc:Str Key}:\n" + string.Join("\n", found));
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
    }
}
