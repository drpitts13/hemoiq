using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Themes;
using HemoIQ.ViewModels;

namespace HemoIQ.Tests;

/// <summary>
/// Themes (#31): the theme dictionaries all define the same brush keys, the views use them instead of
/// colour literals, the theme can be switched at run time, and text and clinical colours keep WCAG AA
/// contrast (4.5:1) in the Light, Dark and built-in High contrast themes.
/// </summary>
public class ThemeTests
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

    private static IEnumerable<string> SourceFiles(string pattern) =>
        Directory.EnumerateFiles(AppRoot(), pattern, SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                        !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static bool IsThemeFile(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}Themes{Path.DirectorySeparatorChar}", StringComparison.Ordinal);

    private static Dictionary<string, Color> Colours(ResourceDictionary theme)
    {
        var result = new Dictionary<string, Color>(StringComparer.Ordinal);
        void Collect(ResourceDictionary d)
        {
            foreach (var key in d.Keys.OfType<string>())
                if (d[key] is SolidColorBrush b) result[key] = b.Color;
        }
        Collect(theme);
        return result;
    }

    // ── Colour literals ────────────────────────────────────────────────────────────

    /// <summary>Reviewed colour literals outside the theme files: file name and literal, with the reason.</summary>
    private static readonly Dictionary<string, string> ReviewedXamlColours = new(StringComparer.Ordinal)
    {
        // none: every colour in a view or dialog is a theme brush.
    };

    private static readonly HashSet<string> NamedColours =
        typeof(Colors).GetProperties().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static readonly Regex ColourAttribute = new(
        @"\b(?<prop>Background|Foreground|BorderBrush|Fill|Stroke|Color|CaretBrush|SelectionBrush|OpacityMask|" +
        @"HorizontalGridLinesBrush|VerticalGridLinesBrush|RowBackground|AlternatingRowBackground)=""(?<value>[^""{]+)""",
        RegexOptions.Compiled);

    private static readonly Regex ColourSetter = new(
        @"<Setter\s+(?:TargetName=""[^""]*""\s+)?Property=""(?<prop>[\w.]*(?:Background|Foreground|Brush|Fill|Stroke|Color))""\s+Value=""(?<value>[^""{]+)""",
        RegexOptions.Compiled);

    private static bool IsColourLiteral(string value) =>
        value.StartsWith('#') || (NamedColours.Contains(value) && !value.Equals("Transparent", StringComparison.OrdinalIgnoreCase));

    internal static List<string> XamlColourLiterals(string file, string text)
    {
        var found = new List<string>();
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            foreach (Match m in ColourAttribute.Matches(lines[i]).Concat(ColourSetter.Matches(lines[i])))
            {
                var value = m.Groups["value"].Value.Trim();
                if (!IsColourLiteral(value)) continue;
                if (ReviewedXamlColours.ContainsKey($"{Path.GetFileName(file)}:{value}")) continue;
                found.Add($"{Path.GetFileName(file)}:{i + 1}: {m.Groups["prop"].Value}=\"{value}\"");
            }
        }
        return found;
    }

    [Fact]
    public void Xaml_OutsideTheThemes_HasNoColourLiterals()
    {
        var found = SourceFiles("*.xaml").Where(f => !IsThemeFile(f))
            .SelectMany(f => XamlColourLiterals(f, File.ReadAllText(f))).ToList();
        Assert.True(found.Count == 0,
            "Colour literals in XAML do not follow the theme. Use {DynamicResource Key} with a key from Themes/*.xaml " +
            "(add one in build/generate_themes.py), or add a reviewed exception with a reason:\n" + string.Join("\n", found));
    }

    [Fact]
    public void Guard_DetectsColourLiterals()
    {
        Assert.Single(XamlColourLiterals("x.xaml", "<Border Background=\"#FFF3CD\"/>"));
        Assert.Single(XamlColourLiterals("x.xaml", "<TextBlock Foreground=\"DimGray\"/>"));
        Assert.Single(XamlColourLiterals("x.xaml", "<Setter Property=\"Background\" Value=\"#C8E6C9\"/>"));
        Assert.Single(XamlColourLiterals("x.xaml", "<Setter TargetName=\"Bd\" Property=\"BorderBrush\" Value=\"Red\"/>"));
        Assert.Empty(XamlColourLiterals("x.xaml", "<Border Background=\"{DynamicResource WindowBackground}\"/>"));
        Assert.Empty(XamlColourLiterals("x.xaml", "<Border Background=\"Transparent\"/>"));
        Assert.Empty(XamlColourLiterals("x.xaml", "<TextBlock Text=\"Red\"/>"));
    }

    /// <summary>Views and view models build brushes in code only from the theme (reviewed exceptions below).</summary>
    [Fact]
    public void ViewCode_BuildsNoFixedColours()
    {
        var pattern = new Regex(@"Color\.FromRgb|Color\.FromArgb|new SolidColorBrush\(|\bBrushes\.(?!Transparent\b)\w+|\bColors\.(?!White\b|Black\b|Red\b)\w+");
        var reviewed = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // ScottPlot fallbacks (ScottPlot.Colors.White/Black/Red) when no theme is loaded, as in tests.
        };
        var found = new List<string>();
        foreach (var file in SourceFiles("*.cs").Where(f => !IsThemeFile(f) &&
                     (f.Contains($"{Path.DirectorySeparatorChar}Views{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                      f.Contains($"{Path.DirectorySeparatorChar}ViewModels{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                      Path.GetFileName(f).StartsWith("MainWindow", StringComparison.Ordinal))))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
                if (pattern.IsMatch(lines[i]) && !reviewed.ContainsKey($"{Path.GetFileName(file)}:{i + 1}"))
                    found.Add($"{Path.GetFileName(file)}:{i + 1}: {lines[i].Trim()}");
        }
        Assert.True(found.Count == 0, "Fixed colours in view code do not follow the theme; use SetResourceReference " +
            "or ThemeBrush.Ref(key):\n" + string.Join("\n", found));
    }

    // ── Keys ───────────────────────────────────────────────────────────────────────

    [Fact]
    public void EveryTheme_DefinesTheSameBrushKeys() => OnSta(() =>
    {
        var light = Colours(ThemeManager.Load(ThemeManager.Light)).Keys.ToHashSet(StringComparer.Ordinal);
        Assert.True(light.Count > 100);
        foreach (var name in ThemeManager.FileThemes.Append(ThemeManager.SystemHighContrast))
        {
            var dict = ThemeManager.Load(name);
            Assert.Equal(name, dict[ThemeManager.ThemeNameKey]);
            var keys = dict.Keys.OfType<string>().Where(k => dict[k] is Brush).ToHashSet(StringComparer.Ordinal);
            Assert.True(light.SetEquals(keys),
                $"{name}: missing {string.Join(", ", light.Except(keys))}; extra {string.Join(", ", keys.Except(light))}");
        }
        Assert.True(light.SetEquals(ThemeManager.Roles.Keys), "ThemeRoles.cs is out of date: run build/generate_themes.py");
    });

    [Fact]
    public void EveryBrushKeyUsed_ExistsInTheThemes() => OnSta(() =>
    {
        var light = Colours(ThemeManager.Load(ThemeManager.Light)).Keys.ToHashSet(StringComparer.Ordinal);
        var used = new Regex(@"\{DynamicResource (?<k>\w+)\}|ThemeBrush\.Ref\(""(?<k>\w+)""\)|SetResourceReference\([^,]+,\s*""(?<k>\w+)""\)|ChartTheme\.Get\(this, ""(?<k>\w+)""");
        var missing = new List<string>();
        foreach (var file in SourceFiles("*.xaml").Concat(SourceFiles("*.cs")))
            foreach (Match m in used.Matches(File.ReadAllText(file)))
                if (!light.Contains(m.Groups["k"].Value))
                    missing.Add($"{Path.GetFileName(file)}: {m.Groups["k"].Value}");
        foreach (var (_, key) in Views.ReactionsView.GradeBrushKeys)
            foreach (var suffix in new[] { "Background", "Text" })
                if (!light.Contains(key + suffix)) missing.Add("grade " + key + suffix);
        foreach (MatrixRole role in Enum.GetValues<MatrixRole>())
            foreach (var homozygous in new[] { true, false })
                if (!light.Contains(ExclusionMatrixPalette.Key(role, homozygous))) missing.Add("heat map " + role);
        Assert.True(missing.Count == 0, "Brush keys not defined in the themes:\n" + string.Join("\n", missing.Distinct()));
    });

    [Fact]
    public void HeatMapPalette_IsTheLightThemesColours() => OnSta(() =>
    {
        var light = Colours(ThemeManager.Load(ThemeManager.Light));
        foreach (MatrixRole role in Enum.GetValues<MatrixRole>())
            foreach (var homozygous in new[] { true, false })
            {
                var c = light[ExclusionMatrixPalette.Key(role, homozygous)];
                Assert.Equal(ExclusionMatrixPalette.Background(role, homozygous), $"#{c.R:X2}{c.G:X2}{c.B:X2}");
            }
    });

    // ── Contrast (WCAG 2.1 relative luminance) ─────────────────────────────────────

    /// <summary>Text colour on background colour: normal-size text must reach 4.5:1.</summary>
    private static readonly (string Text, string Background)[] ContrastPairs =
    {
        ("Text", "WindowBackground"), ("HeadingText", "WindowBackground"), ("SubtleText", "WindowBackground"),
        ("SecondaryText", "WindowBackground"), ("BodyText", "WindowBackground"), ("DimText", "WindowBackground"),
        ("ControlText", "ControlBackground"), ("Text", "PopupBackground"), ("Text", "InputBackground"),
        ("Danger", "WindowBackground"), ("ErrorText", "WindowBackground"), ("Warning", "WindowBackground"),
        ("Success", "WindowBackground"), ("Accent", "WindowBackground"), ("Info", "InfoBackground"),
        ("DangerStrong", "DangerBannerBackground"), ("OnStatusText", "SaveFailedBackground"), ("OnStatusText", "SaveSucceededBackground"),
        // Clinical meaning colours
        ("RuledOutText", "WindowBackground"), ("RuledOutNoteText", "WindowBackground"),
        ("TrainingBannerText", "TrainingBannerBackground"), ("LockOverlayText", "LockOverlayBackground"),
        ("LockOverlaySubtleText", "LockOverlayBackground"), ("SelectedCellText", "SelectedCellBackground"),
        ("Text", "ExpiredBackground"), ("Text", "ExpiringBackground"), ("Text", "MeetsRuleBackground"), ("Text", "RuleNotMetBackground"),
        ("Text", "InvalidBackground"), ("Text", "IncompleteRowBackground"), ("Text", "RuledOutRowBackground"),
        ("Text", "FinalCallBackground"), ("Text", "DangerBackground"), ("Text", "ChangedBackground"), ("Text", "SelectedRow"),
        ("Text", "AlertWarningBackground"), ("Text", "AlertDangerBackground"),
        ("Text", "StatusIncompleteBackground"), ("Text", "StatusStaleBackground"), ("Text", "StatusExpiringBackground"),
        ("Text", "StatusExpiredBackground"), ("Text", "StatusReviewBackground"), ("Text", "StatusTiterBackground"),
        ("StatCardLabel", "StatusIncompleteBackground"), ("StatCardLabel", "StatusExpiredBackground"),
        ("AntigenCellText", "AntigenPositiveBackground"), ("AntigenCellText", "AntigenNegativeBackground"),
        ("GradeZeroText", "GradeZeroBackground"), ("GradeWeakText", "GradeWeakBackground"), ("GradeOneText", "GradeOneBackground"),
        ("GradeTwoText", "GradeTwoBackground"), ("GradeThreeText", "GradeThreeBackground"), ("GradeFourText", "GradeFourBackground"),
        ("GradeMixedFieldText", "GradeMixedFieldBackground"), ("GradeHemolysisText", "GradeHemolysisBackground"),
        ("GradeNotTestedText", "GradeNotTestedBackground"),
        ("HeatText", "HeatRuledOutStrongBackground"), ("HeatText", "HeatRuledOutBackground"),
        ("HeatText", "HeatConsistentStrongBackground"), ("HeatText", "HeatConsistentBackground"),
        ("HeatText", "HeatConflictingStrongBackground"), ("HeatText", "HeatConflictingBackground"),
        ("HeatText", "HeatNotEvaluableBackground"), ("HeatText", "HeatNeutralStrongBackground"), ("HeatText", "HeatNeutralBackground"),
        ("ChipText", "ChipBackground"), ("ChipPositiveText", "ChipPositiveBackground"), ("ChipNegativeText", "ChipBackground"),
    };

    internal static double Luminance(Color c)
    {
        static double Channel(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    internal static double ContrastRatio(Color a, Color b)
    {
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    [Fact]
    public void ContrastRatio_MatchesWcagExamples()
    {
        Assert.Equal(21.0, ContrastRatio(Colors.Black, Colors.White), 2);
        Assert.Equal(1.0, ContrastRatio(Colors.Gray, Colors.Gray), 3);
        Assert.Equal(4.54, ContrastRatio(Color.FromRgb(0x76, 0x76, 0x76), Colors.White), 2);
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    [InlineData("HighContrast")]
    public void TextAndClinicalColours_MeetWcagAA(string theme) => OnSta(() =>
    {
        var colours = Colours(ThemeManager.Load(theme));
        var failures = ContrastPairs
            .Select(p => (p.Text, p.Background, Ratio: ContrastRatio(colours[p.Text], colours[p.Background])))
            .Where(p => p.Ratio < 4.5)
            .Select(p => $"{p.Text} on {p.Background}: {p.Ratio:0.00}:1")
            .ToList();
        Assert.True(failures.Count == 0, $"{theme}: below WCAG AA 4.5:1:\n" + string.Join("\n", failures));
    });

    // ── Switching ──────────────────────────────────────────────────────────────────

    [Fact]
    public void Resolve_WindowsHighContrastAlwaysWins_SystemFollowsAppMode()
    {
        foreach (var choice in Enum.GetValues<ThemeChoice>())
            Assert.Equal(ThemeManager.SystemHighContrast, ThemeManager.Resolve(choice, windowsHighContrast: true, windowsAppsDark: false));
        Assert.Equal(ThemeManager.Light, ThemeManager.Resolve(ThemeChoice.System, false, false));
        Assert.Equal(ThemeManager.Dark, ThemeManager.Resolve(ThemeChoice.System, false, true));
        Assert.Equal(ThemeManager.Light, ThemeManager.Resolve(ThemeChoice.Light, false, true));
        Assert.Equal(ThemeManager.Dark, ThemeManager.Resolve(ThemeChoice.Dark, false, false));
        Assert.Equal(ThemeManager.HighContrast, ThemeManager.Resolve(ThemeChoice.HighContrast, false, false));
    }

    [Fact]
    public void Setting_IsNormalized_AndNotTransferred()
    {
        Assert.Equal("System", ThemeManager.Normalize("nonsense"));
        Assert.Equal("Dark", ThemeManager.Normalize("dark"));
        var s = new LabSettings { Theme = "purple", UiLanguage = "xx" };
        s.Clamp();
        Assert.Equal("System", s.Theme);
        Assert.Equal("en", s.UiLanguage);
        var json = PreferenceTransfer.Export(new LabSettings { Theme = "Dark", UiLanguage = "qps-ploc" }, new DateTime(2026, 12, 1));
        Assert.DoesNotContain("theme", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("uiLanguage", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SwitchingTheTheme_UpdatesOpenElements_WithoutReloading() => OnSta(() =>
    {
        var resources = new ResourceDictionary();
        ThemeManager.Apply(resources, ThemeManager.Light);
        var border = new Border();
        var root = new Grid { Resources = resources, Children = { border } };
        border.SetResourceReference(Border.BackgroundProperty, "WindowBackground");
        Assert.Equal(Colors.White, ((SolidColorBrush)border.Background).Color);

        ThemeManager.Apply(resources, ThemeManager.Dark);
        Assert.Equal(ThemeManager.Dark, ThemeManager.Current(resources));
        Assert.Single(resources.MergedDictionaries);
        Assert.NotEqual(Colors.White, ((SolidColorBrush)border.Background).Color);

        ThemeManager.Apply(resources, ThemeManager.SystemHighContrast);
        Assert.Same(SystemColors.WindowBrush, border.Background);
        ThemeManager.Apply(resources, ThemeManager.Light);
        Assert.Equal(Colors.White, ((SolidColorBrush)border.Background).Color);
        Assert.NotNull(root);
    });

    [Fact]
    public void DarkTheme_RecolorsTheWindowsControlColours_LightAndSystemHighContrastDoNot() => OnSta(() =>
    {
        Assert.False(ThemeManager.Load(ThemeManager.Light).Contains(SystemColors.WindowBrushKey));
        Assert.False(ThemeManager.Load(ThemeManager.SystemHighContrast).Contains(SystemColors.WindowBrushKey));
        Assert.False(ThemeManager.BuildSystemHighContrast().MergedDictionaries.Any(), "no control styles under Windows high contrast");
        var dark = ThemeManager.Load(ThemeManager.Dark);
        Assert.True(dark.Contains(SystemColors.WindowBrushKey));
        Assert.True(dark.Contains(typeof(ComboBox)), "dark combo boxes need the themed template");
    });

    [Fact]
    public void Windows_TakeTheThemeColours_UnlessTheySetTheirOwn() => OnSta(() =>
    {
        var plain = new Window();
        ThemeManager.UseThemeColours(plain);
        var own = new Window { Background = Brushes.Transparent };
        ThemeManager.UseThemeColours(own);
        var resources = new ResourceDictionary();
        ThemeManager.Apply(resources, ThemeManager.Dark);
        plain.Resources = resources;
        own.Resources = resources;
        Assert.NotEqual(Colors.White, ((SolidColorBrush)plain.Background).Color);
        Assert.Same(Brushes.Transparent, own.Background);
        plain.Close();
        own.Close();
    });

    [Fact]
    public void ChartTheme_ReadsTheThemesChartColours() => OnSta(() =>
    {
        var element = new Border { Resources = new ResourceDictionary() };
        ThemeManager.Apply(element.Resources, ThemeManager.Dark);
        var background = ChartTheme.Get(element, "ChartBackground", ScottPlot.Colors.White);
        Assert.NotEqual(ScottPlot.Colors.White.ToHex(), background.ToHex());
        var outside = ChartTheme.Get(new Border(), "ChartBackground", ScottPlot.Colors.White);
        Assert.Equal(ScottPlot.Colors.White.ToHex(), outside.ToHex());
    });

    // ── Menus, context menus, scroll bars, tooltips and separators (#36) ─────────────

    [Theory]
    [InlineData("Dark")]
    [InlineData("HighContrast")]
    public void DarkThemes_StyleMenusScrollBarsTooltipsAndSeparators(string theme) => OnSta(() =>
    {
        var dict = ThemeManager.Load(theme);
        foreach (var key in new object[]
                 {
                     typeof(Menu), typeof(MenuItem), typeof(ContextMenu), typeof(System.Windows.Controls.Primitives.ScrollBar),
                     typeof(ToolTip), typeof(Separator), MenuItem.SeparatorStyleKey, System.Windows.Controls.Primitives.StatusBar.SeparatorStyleKey,
                 })
            Assert.True(dict.Contains(key), $"{theme}: no style for {key}");
        foreach (var key in new[] { SystemColors.MenuBarBrushKey, SystemColors.MenuBrushKey, SystemColors.MenuTextBrushKey, SystemColors.MenuHighlightBrushKey })
            Assert.True(dict.Contains(key), $"{theme}: {key} not recoloured");
        // The Light theme keeps the Windows look.
        var light = ThemeManager.Load(ThemeManager.Light);
        Assert.False(light.Contains(typeof(MenuItem)));
        Assert.False(light.Contains(typeof(System.Windows.Controls.Primitives.ScrollBar)));
    });

    private static T? Part<T>(FrameworkElement owner, string name) where T : class =>
        (owner as Control)?.Template?.FindName(name, owner) as T;

    private static Color Fill(Brush? brush) => Assert.IsType<SolidColorBrush>(brush).Color;

    [Fact]
    public void DarkMenus_PopUps_AndScrollBars_DrawWithTheThemeBrushes() => OnSta(() =>
    {
        var dark = ThemeManager.Load(ThemeManager.Dark);
        var colours = Colours(dark);
        var file = new MenuItem { Header = "_File" };
        var exit = new MenuItem { Header = "E_xit", InputGestureText = "Alt+F4" };
        file.Items.Add(exit);
        file.Items.Add(new Separator());
        var menu = new Menu { Items = { file } };
        var scroll = new System.Windows.Controls.Primitives.ScrollBar { Orientation = Orientation.Vertical, Height = 200, Maximum = 10, ViewportSize = 2 };
        var host = new StackPanel { Resources = dark, Children = { menu, scroll } };
        host.Measure(new Size(400, 400));
        host.Arrange(new Rect(0, 0, 400, 400));
        host.UpdateLayout();

        Assert.Equal(colours["HeaderBackground"], Fill(menu.Background));
        Assert.Equal(colours["ControlText"], Fill(file.Foreground));
        var popupBorder = Part<Border>(file, "SubmenuBorder");
        Assert.NotNull(popupBorder);
        Assert.Equal(colours["PopupBackground"], Fill(popupBorder!.Background));
        Assert.NotEqual(Colors.White, Fill(popupBorder.Background));

        var track = Part<System.Windows.Controls.Primitives.Track>(scroll, "PART_Track");
        Assert.NotNull(track);
        Assert.Equal(colours["HeaderBackground"], Fill(scroll.Background));
        var tip = new ToolTip { Content = "Why", Resources = dark };
        tip.ApplyTemplate();
        Assert.Equal(colours["PopupBackground"], Fill(tip.Background));

        var context = new ContextMenu { Resources = dark, Items = { new MenuItem { Header = "_Undo" } } };
        context.ApplyTemplate();
        Assert.Equal(colours["PopupBackground"], Fill(Part<Border>(context, "Bd")!.Background));
    });
}
