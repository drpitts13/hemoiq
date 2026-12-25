using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using HemoIQ.Services;
using HemoIQ.ViewModels;

namespace HemoIQ.Tests;

/// <summary>The Ctrl+K command palette (#33): fuzzy matching and ranking, and the registry the main window builds.</summary>
public class CommandPaletteTests
{
    private static PaletteCommand Cmd(string title, bool enabled = true, string category = "Menu", params string[] keywords) =>
        new(title, category, () => { }, () => enabled, keywords, disabledReason: () => "needs permission: test");

    [Fact]
    public void WordScore_RanksPrefixAboveWordStartAboveSubstringAboveSubsequence()
    {
        var prefix = FuzzyMatcher.WordScore("pref", "Preferences")!.Value;
        var wordStart = FuzzyMatcher.WordScore("log", "Audit log")!.Value;
        var substring = FuzzyMatcher.WordScore("fer", "Preferences")!.Value;
        var subsequence = FuzzyMatcher.WordScore("prfs", "Preferences")!.Value;
        Assert.True(prefix > wordStart && wordStart > substring && substring > subsequence && subsequence > 0);
        Assert.Null(FuzzyMatcher.WordScore("xyz", "Preferences"));
        Assert.Null(FuzzyMatcher.WordScore("sferp", "Preferences")); // letters out of order
    }

    [Fact]
    public void Score_NeedsEveryWord_AndUsesKeywords()
    {
        Assert.NotNull(FuzzyMatcher.Score("tools pref", "Tools > Preferences…"));
        Assert.Null(FuzzyMatcher.Score("tools zebra", "Tools > Preferences…"));
        Assert.NotNull(FuzzyMatcher.Score("trail", "Tools > Audit Log…", new[] { "audit trail" }));
        Assert.Equal(0, FuzzyMatcher.Score("", "Anything"));
        Assert.True(FuzzyMatcher.Score("audit", "Tools > Audit Log…") > FuzzyMatcher.Score("audit", "Other", new[] { "audit" }));
    }

    [Fact]
    public void Search_RanksBestFirst_ListsDisabledLast_WithTheReason()
    {
        var registry = new CommandRegistry();
        registry.Add(Cmd("Tools > Purge Database…", enabled: false));
        registry.Add(Cmd("Tools > Preferences…"));
        registry.Add(Cmd("Help: Preferences", category: "Help topic"));
        registry.Add(Cmd("Show the Panels tab", category: "Tab"));

        var matches = registry.Search("p");
        Assert.Equal(4, matches.Count);
        Assert.False(matches[^1].Enabled);
        Assert.Equal("Tools > Purge Database…", matches[^1].Title);
        Assert.Contains("needs permission", matches[^1].Detail);
        Assert.All(matches.Take(3), m => Assert.True(m.Enabled));

        var prefs = registry.Search("preferences");
        Assert.Equal(2, prefs.Count);
        Assert.Empty(registry.Search("zzz"));
        Assert.DoesNotContain(registry.Search("purge", includeDisabled: false), m => !m.Enabled);
    }

    [Fact]
    public void Run_DoesNotRunADisabledCommand()
    {
        var ran = 0;
        var registry = new CommandRegistry();
        registry.Add(new PaletteCommand("Enabled", "Menu", () => ran++));
        registry.Add(new PaletteCommand("Disabled", "Menu", () => ran += 100, () => false));
        Assert.True(CommandRegistry.Run(registry.Search("enabled").Single()));
        Assert.False(CommandRegistry.Run(registry.Search("disabled").Single()));
        Assert.Equal(1, ran);
    }

    [Fact]
    public void Providers_AddEntriesFromTheQuery_AndCategoriesCanBeReplaced()
    {
        var registry = new CommandRegistry();
        registry.AddProvider(q => q.Length < 2 ? [] : [(new PaletteCommand($"Go to {q}", "Go to", () => { }), 1000)]);
        registry.Add(Cmd("Open specimen A-1", category: "Recent specimen", keywords: "A-1"));
        Assert.Equal("Go to A-1", registry.Search("A-1")[0].Title);
        Assert.Single(registry.Search("A"));

        registry.RemoveCategory("Recent specimen");
        Assert.Empty(registry.All);
    }

    [Fact]
    public void ACommand_NeedsATitle() =>
        Assert.Throws<ArgumentException>(() => new PaletteCommand(" ", "Menu", () => { }));
}

/// <summary>The palette and Home tab inside the real main window (built, never shown).</summary>
[Collection("PersistentDatabase")]
public class CommandPaletteWindowTests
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

    [Fact]
    public void Palette_ListsMenuCommandsTabsAndHelp_AndNeverOpensWhileLocked() => OnSta(() =>
    {
        AppSettings.Current.SessionLockLocksWindows = false; // the test must never lock this workstation
        var window = new MainWindow();
        var vm = (MainViewModel)window.DataContext;
        try
        {
            var titles = window.Palette.All.Select(c => c.Title).ToList();
            Assert.Contains("Tools > Preferences…", titles);
            Assert.Contains("Tools > Audit Log…", titles);
            Assert.Contains("Edit > Save", titles);
            Assert.DoesNotContain(titles, t => t.Contains("Command Palette", StringComparison.Ordinal));
            Assert.Contains("Show the Home tab", titles);
            Assert.Contains("Show the Worklist tab", titles);
            Assert.Contains(titles, t => t == "Help: Home");
            Assert.Contains("New specimen", titles);

            // The tab command selects the tab by its index; Home is last.
            var tabs = (TabControl)window.FindName("MainTabControl");
            Assert.Equal("Home", ((TabItem)tabs.Items[MainTabs.Home]).Header);
            Assert.Equal(MainTabs.Count, tabs.Items.Count);
            CommandRegistry.Run(window.Palette.Search("show the analytics tab").First());
            Assert.Equal(MainTabs.Analytics, vm.SelectedTabIndex);

            window.OpenPalette();
            Assert.True(window.IsPaletteOpen);
            var matches = window.SetPaletteQuery("tools prf");
            Assert.Equal("Tools > Preferences…", matches.First().Title);
            window.ClosePalette();
            Assert.False(window.IsPaletteOpen);

            // Locked: Ctrl+K (the command) is disabled and opening does nothing.
            typeof(MainWindow).GetMethod("LockSession", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, null);
            Assert.False(vm.ShowCommandPaletteCommand!.CanExecute(null));
            window.OpenPalette();
            Assert.False(window.IsPaletteOpen);
            Assert.Equal(Visibility.Visible, ((FrameworkElement)window.FindName("LockOverlay")).Visibility);
        }
        finally
        {
            vm.Dispose(); // no Close(): its Closing handler asks to confirm quitting
        }
    });

    [Fact]
    public void OpeningThePaletteWhileOpen_ClosesIt_AndLockingClosesIt() => OnSta(() =>
    {
        AppSettings.Current.SessionLockLocksWindows = false; // the test must never lock this workstation
        var window = new MainWindow();
        var vm = (MainViewModel)window.DataContext;
        try
        {
            window.OpenPalette();
            window.OpenPalette();
            Assert.False(window.IsPaletteOpen);
            window.OpenPalette();
            typeof(MainWindow).GetMethod("LockSession", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, null);
            Assert.False(window.IsPaletteOpen);
        }
        finally
        {
            vm.Dispose();
        }
    });
}
