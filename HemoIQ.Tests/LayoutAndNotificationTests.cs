using System.Windows;
using System.Windows.Controls;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.ViewModels;
using HemoIQ.Views;

namespace HemoIQ.Tests;

/// <summary>
/// Per-user layout memory (round 2 #43) and the notifications centre (round 2 #42): user state is kept
/// per login outside the lab settings, layouts round-trip and reset, and the notifications come from the
/// Worklist items and the update check, with dismissals per user.
/// </summary>
[Collection("PersistentDatabase")]
public class LayoutAndNotificationTests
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

    private static string TempFile() => Path.Combine(Path.GetTempPath(), $"hemoiq_userstate_{Guid.NewGuid():N}.json");

    // ── User state ───────────────────────────────────────────────────────────

    [Fact]
    public void UserState_IsPerLogin_RoundTripsThroughTheFile_AndResets()
    {
        var path = TempFile();
        try
        {
            var store = new UserStateStore(path);
            store.SetLayout("Alice", "Specimens/grid:List", "[1]");
            store.SetLayout("bob", "Specimens/grid:List", "[2]");
            store.Save();

            var reread = new UserStateStore(path);
            Assert.Equal("[1]", reread.GetLayout("alice", "Specimens/grid:List")); // logins ignore case
            Assert.Equal("[2]", reread.GetLayout("BOB", "Specimens/grid:List"));
            reread.ResetLayout("alice");
            Assert.Null(new UserStateStore(path).GetLayout("alice", "Specimens/grid:List"));
            Assert.Equal("[2]", new UserStateStore(path).GetLayout("bob", "Specimens/grid:List"));
            // Not part of the lab settings or the Preferences export.
            Assert.DoesNotContain("Specimens/grid", PreferenceTransfer.Export(LabSettings.CreateDefault(), DateTime.Today), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void UserState_UnreadableFile_MeansDefaults_AndDismissalsAreCapped()
    {
        var path = TempFile();
        try
        {
            File.WriteAllText(path, "{ not json");
            var store = new UserStateStore(path);
            Assert.Null(store.GetLayout("a", "k"));
            Assert.Empty(store.Dismissed("a"));
            for (var i = 0; i < UserStateStore.MaxDismissedPerUser + 10; i++) store.Dismiss("a", "n" + i);
            var dismissed = new UserStateStore(path).Dismissed("a");
            Assert.Equal(UserStateStore.MaxDismissedPerUser, dismissed.Count);
            Assert.DoesNotContain("n0", dismissed);
            Assert.Contains("n" + (UserStateStore.MaxDismissedPerUser + 9), dismissed);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ── Notifications ────────────────────────────────────────────────────────

    private static List<WorklistItem> SampleItems() => new()
    {
        new() { Kind = WorklistKind.ExpiringPanel, Title = "Panel A", Detail = "Lot 1 — expires in 3 days", PanelId = 1, TargetTab = "Panels", SortOrder = 5 },
        new() { Kind = WorklistKind.ExpiredPanel, Title = "Panel B", Detail = "Lot 2 — expired", PanelId = 2, TargetTab = "Panels", SortOrder = 4 },
        new() { Kind = WorklistKind.AwaitingSupervisorReview, Title = "ACC-1", AccessionNumber = "ACC-1", TargetTab = "Analysis", SortOrder = 6 },
        new() { Kind = WorklistKind.BackupProblem, Title = "Database backup failed or overdue", Detail = "Last backup failed at 01:00.", TargetTab = "Worklist", SortOrder = 1 },
        new() { Kind = WorklistKind.DataInconsistency, Title = "Reaction on a missing cell", Detail = "Cell 12", TargetTab = "Reactions", AccessionNumber = "ACC-2", SortOrder = 2 },
        new() { Kind = WorklistKind.IncompleteReactions, Title = "ACC-3", AccessionNumber = "ACC-3", SortOrder = 9 },
        new() { Kind = WorklistKind.OverdueAdditionalTesting, Title = "ACC-4", AccessionNumber = "ACC-4", SortOrder = 7 },
    };

    [Fact]
    public void Notifications_ComeFromTheWorklistAndTheUpdateCheck_UrgentFirst()
    {
        var notes = NotificationCentre.Build(SampleItems(), "2.1.0", "HemoIQ 2.1.0 is available.", Array.Empty<string>());
        Assert.Equal(7, notes.Count); // incomplete reactions are Worklist work, not a notification
        Assert.DoesNotContain(notes, n => n.Title == "ACC-3");
        Assert.All(notes.TakeWhile(n => n.Urgent), n => Assert.True(NotificationCentre.IsUrgent(n.Kind)));
        Assert.True(notes[0].Urgent);
        Assert.False(notes[^1].Urgent);
        Assert.Contains(notes, n => n.Kind == NotificationKind.UpdateAvailable && n.UpdateVersion == "2.1.0" && n.Source == null);
        Assert.Contains(notes, n => n.Kind == NotificationKind.OverdueReview);
        Assert.Contains(notes, n => n.Kind == NotificationKind.OverdueTesting);
        Assert.Contains(notes, n => n.Kind == NotificationKind.BackupFailure);
        Assert.Contains(notes, n => n.Kind == NotificationKind.ConsistencyProblem);
        // The same kinds the status-bar alert counts.
        var alert = ExpiryAlerts.Summarize(SampleItems(), 14);
        Assert.Equal(alert.ExpiredPanels, notes.Count(n => n.Kind == NotificationKind.ExpiredLot));
        Assert.Equal(alert.ExpiringPanels, notes.Count(n => n.Kind == NotificationKind.ExpiringLot));
        Assert.Equal(alert.BackupProblems, notes.Count(n => n.Kind == NotificationKind.BackupFailure));
        Assert.Equal(alert.DataIssues, notes.Count(n => n.Kind == NotificationKind.ConsistencyProblem));
    }

    [Fact]
    public void Dismissal_IsStableForTheSameProblem_AndANewBackupFailureShowsAgain()
    {
        var items = SampleItems();
        var backup = items.Single(i => i.Kind == WorklistKind.BackupProblem);
        var dismissed = new[] { NotificationCentre.IdFor(backup), NotificationCentre.IdFor(items[0]), NotificationCentre.UpdateId("2.1.0") };
        var notes = NotificationCentre.Build(items, "2.1.0", null, dismissed);
        Assert.DoesNotContain(notes, n => n.Kind is NotificationKind.BackupFailure or NotificationKind.ExpiringLot or NotificationKind.UpdateAvailable);

        // The lot's expiry text changes daily: still dismissed. A new backup failure or a newer release: shown again.
        items[0].Detail = "Lot 1 — expires in 2 days";
        backup.Detail = "Last backup failed at 02:00.";
        notes = NotificationCentre.Build(items, "2.2.0", null, dismissed);
        Assert.DoesNotContain(notes, n => n.Kind == NotificationKind.ExpiringLot);
        Assert.Contains(notes, n => n.Kind == NotificationKind.BackupFailure);
        Assert.Contains(notes, n => n.Kind == NotificationKind.UpdateAvailable);
    }

    [Fact]
    public void Bell_DismissesPerUser_CountsAndOpensTheScreen()
    {
        var path = TempFile();
        try
        {
            var store = new UserStateStore(path);
            var login = "alice";
            var opened = new List<AppNotification>();
            var vm = new NotificationsViewModel(store, () => login, opened.Add);
            vm.UpdateFromWorklist(SampleItems());
            Assert.Equal(6, vm.Count);
            Assert.Equal("6", vm.CountText);
            Assert.True(vm.AnyUrgent);
            Assert.Contains("6", vm.AccessibleName);

            var first = vm.Items[0];
            vm.DismissCommand.Execute(first);
            Assert.Equal(5, vm.Count);
            Assert.Equal(1, vm.DismissedCount);
            Assert.Contains("1 dismissed", vm.EmptyText);

            vm.IsOpen = true;
            vm.OpenCommand.Execute(vm.Items[0]);
            Assert.Single(opened);
            Assert.False(vm.IsOpen);

            login = "bob"; // another user at the same workstation still sees it
            vm.Rebuild();
            Assert.Equal(6, vm.Count);

            login = "alice";
            vm.Rebuild();
            Assert.Equal(5, vm.Count);
            vm.ShowDismissedCommand.Execute(null);
            Assert.Equal(6, vm.Count);

            vm.UpdateAvailable("9.9.9", "HemoIQ 9.9.9 is available.");
            Assert.Equal(7, vm.Count);
            vm.UpdateAvailable(null, null);
            vm.UpdateFromWorklist(Array.Empty<WorklistItem>());
            Assert.False(vm.HasAny);
            Assert.Equal("", vm.CountText);
            Assert.Equal("Nothing needs attention.", vm.EmptyText);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ── Layout memory ────────────────────────────────────────────────────────

    private static DataGrid MakeGrid()
    {
        var grid = new DataGrid { AutoGenerateColumns = false, ItemsSource = new[] { "x" } };
        grid.Columns.Add(new DataGridTextColumn { Header = "Accession", Width = 120 });
        grid.Columns.Add(new DataGridTextColumn { Header = "Status", Width = 80 });
        grid.Columns.Add(new DataGridTextColumn { Header = "Notes", Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        return grid;
    }

    private static void Layout(FrameworkElement e)
    {
        e.Measure(new Size(800, 600));
        e.Arrange(new Rect(0, 0, 800, 600));
        e.UpdateLayout();
    }

    [Fact]
    public void LayoutMemory_RestoresColumnsSplittersTabsAndZoom_PerUser_AndResets() => OnSta(() =>
    {
        var path = TempFile();
        try
        {
            var store = new UserStateStore(path);
            var login = "alice";
            var layout = new UserLayout(store, () => login);

            var memory = new LayoutMemory(layout);
            var grid = MakeGrid();
            var split = new Grid();
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
            split.Children.Add(new GridSplitter());
            var tabs = new TabControl { Items = { new TabItem { Header = "One" }, new TabItem { Header = "Two" } } };
            Layout(grid);
            memory.Track(grid, "Test/grid:List");
            memory.Track(split, "Test/split:0");
            memory.Track(tabs, "Test/tabs:0");

            // The user resizes, reorders, drags the splitter, picks a tab and zooms.
            grid.Columns[0].Width = 200;
            grid.Columns[2].DisplayIndex = 0;
            split.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            tabs.SelectedIndex = 1;
            memory.Zoom(grid, 2);
            Assert.Equal(1.2, LayoutMemory.ZoomOf(grid), 3);
            memory.CaptureAll();

            // Next session: new elements, same keys.
            var memory2 = new LayoutMemory(new UserLayout(new UserStateStore(path), () => login));
            var grid2 = MakeGrid();
            var split2 = new Grid();
            split2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            split2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            split2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
            var tabs2 = new TabControl { Items = { new TabItem { Header = "One" }, new TabItem { Header = "Two" } } };
            Layout(grid2);
            memory2.Track(grid2, "Test/grid:List");
            memory2.Track(split2, "Test/split:0");
            memory2.Track(tabs2, "Test/tabs:0");
            Assert.Equal(200, grid2.Columns[0].Width.Value, 1);
            Assert.Equal(0, grid2.Columns[2].DisplayIndex);
            Assert.Equal(1, split2.ColumnDefinitions[0].Width.Value, 3);
            Assert.Equal(1, tabs2.SelectedIndex);
            Assert.Equal(1.2, LayoutMemory.ZoomOf(grid2), 3);

            // Another user gets the defaults.
            login = "bob";
            var memory3 = new LayoutMemory(new UserLayout(new UserStateStore(path), () => login));
            var grid3 = MakeGrid();
            Layout(grid3);
            memory3.Track(grid3, "Test/grid:List");
            Assert.Equal(120, grid3.Columns[0].Width.Value, 1);
            Assert.Equal(1.0, LayoutMemory.ZoomOf(grid3), 3);

            // Reset Layout: back to the defaults and forgotten.
            login = "alice";
            memory2.ResetAll();
            Assert.Equal(120, grid2.Columns[0].Width.Value, 1);
            Assert.Equal(2, grid2.Columns[2].DisplayIndex);
            Assert.Equal(2, split2.ColumnDefinitions[0].Width.Value, 3);
            Assert.Equal(0, tabs2.SelectedIndex);
            Assert.Equal(1.0, LayoutMemory.ZoomOf(grid2), 3);
            Assert.Empty(new UserStateStore(path).LayoutKeys("alice"));
        }
        finally
        {
            File.Delete(path);
        }
    });

    [Fact]
    public void LayoutMemory_IgnoresStoredTextThatNoLongerFits() => OnSta(() =>
    {
        var grid = MakeGrid();
        Layout(grid);
        LayoutMemory.Apply(grid, "not json");
        LayoutMemory.Apply(grid, "[{\"Id\":\"Gone\",\"Unit\":\"Pixel\",\"Value\":300,\"DisplayIndex\":0}]");
        Assert.Equal(120, grid.Columns[0].Width.Value, 1);
        Assert.Equal(0, grid.Columns[0].DisplayIndex);
        var tabs = new TabControl { Items = { new TabItem() } };
        LayoutMemory.Apply(tabs, "7");
        Assert.True(tabs.SelectedIndex <= 0);
        Assert.Null(LayoutMemory.ParseLength("-3"));
        Assert.Equal(new GridLength(2.5, GridUnitType.Star), LayoutMemory.ParseLength("2.5*"));
        Assert.Equal(LayoutMemory.MaxZoom, LayoutMemory.ParseZoom("9"));
        Assert.Equal(1.0, LayoutMemory.ParseZoom("abc"));
    });

    [Fact]
    public void WindowBounds_RoundTrip_AndOffScreenOrTinyBoundsAreRefused()
    {
        var screen = new Rect(0, 0, 1920, 1080);
        var text = LayoutMemory.FormatBounds(new Rect(100, 50, 1280, 800), maximized: true);
        Assert.True(LayoutMemory.TryParseBounds(text, screen, out var r, out var max));
        Assert.Equal(new Rect(100, 50, 1280, 800), r);
        Assert.True(max);
        Assert.False(LayoutMemory.TryParseBounds("5000,5000,1280,800", screen, out _, out _));
        Assert.False(LayoutMemory.TryParseBounds("0,0,200,100", screen, out _, out _));
        Assert.False(LayoutMemory.TryParseBounds("a,b,c,d", screen, out _, out _));
    }

    [Fact]
    public void MainWindow_HasTheBell_AndTheLayoutAndSetupCommands() => OnSta(() =>
    {
        // Never shown: the Loaded handler's first-run prompts are modal (see MainWindowSmokeTests).
        var window = new MainWindow();
        var vm = (MainViewModel)window.DataContext;
        try
        {
            var bell = (Button)window.FindName("NotificationsButton");
            // Bound like the menu items (read when the window is shown).
            Assert.Equal("ShowNotificationsCommand", System.Windows.Data.BindingOperations.GetBinding(bell, Button.CommandProperty)?.Path.Path);
            Assert.NotNull(vm.ShowNotificationsCommand);
            Assert.NotNull(vm.ResetLayoutCommand);
            Assert.NotNull(window.Layout);
            vm.ShowNotificationsCommand!.Execute(null);
            Assert.True(vm.Notifications.IsOpen);
            vm.ShowNotificationsCommand.Execute(null);
            Assert.False(vm.Notifications.IsOpen);
            // The menus offer them too (and so the command palette).
            Assert.Contains(window.Palette.Search("reset layout", 5), m => m.Title.Contains("Reset Layout", StringComparison.Ordinal));
            Assert.Contains(window.Palette.Search("notifications", 5), m => m.Title.Contains("Notifications", StringComparison.Ordinal));
        }
        finally
        {
            vm.Dispose();
        }
    });
}
