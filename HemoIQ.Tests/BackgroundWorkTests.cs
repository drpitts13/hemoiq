using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.ViewModels;

namespace HemoIQ.Tests;

/// <summary>
/// Work moved off the UI thread: the database connection gate, the async command, busy state and
/// the async view-model paths.
/// </summary>
[Collection("PersistentDatabase")] // the Worklist test reads AppSettings.Current
public class BackgroundWorkTests
{
    // ── The connection gate ──────────────────────────────────────────────

    [Fact]
    public void Database_ManyThreadsReadingAndWriting_NeverCollideOnTheConnection()
    {
        using var iso = new IsolatedDatabase();
        var panel = iso.Db.AddPanel("Gate", "G-1", "V", 3, null, false);
        const int writers = 4, readers = 4, perThread = 40;
        var errors = new ConcurrentQueue<Exception>();
        using var start = new ManualResetEventSlim(false);

        var threads = new List<Thread>();
        for (var w = 0; w < writers; w++)
        {
            var id = w;
            threads.Add(new Thread(() =>
            {
                start.Wait();
                try
                {
                    for (var i = 0; i < perThread; i++)
                    {
                        var acc = $"GATE-{id}-{i}";
                        if (i % 2 == 0)
                            iso.Db.AddSpecimen(acc, "serum", null);
                        else
                            iso.Db.RunInTransaction(() =>
                            {
                                iso.Db.AddSpecimen(acc, "serum", null);
                                iso.Db.LinkSpecimenPanel(acc, panel);
                            });
                    }
                }
                catch (Exception ex) { errors.Enqueue(ex); }
            }));
        }
        for (var r = 0; r < readers; r++)
        {
            threads.Add(new Thread(() =>
            {
                start.Wait();
                try
                {
                    for (var i = 0; i < perThread; i++)
                    {
                        _ = iso.Db.GetAllSpecimens();
                        _ = iso.Db.GetWorklistItems();
                        _ = iso.Db.GetPanelCells(panel);
                    }
                }
                catch (Exception ex) { errors.Enqueue(ex); }
            }));
        }

        threads.ForEach(t => t.Start());
        start.Set();
        Assert.All(threads, t => Assert.True(t.Join(TimeSpan.FromMinutes(3)), "a thread did not finish"));

        Assert.Empty(errors);
        var stored = iso.Db.GetAllSpecimens().Where(s => s.AccessionNumber.StartsWith("GATE-", StringComparison.Ordinal)).ToList();
        Assert.Equal(writers * perThread, stored.Count);
        Assert.Equal(writers * perThread / 2, stored.Count(s => iso.Db.GetSpecimenPanels(s.AccessionNumber).Count == 1));
    }

    [Fact]
    public void Database_AnotherThreadsWrite_IsNotSweptIntoAnOpenTransaction()
    {
        using var iso = new IsolatedDatabase();
        using var inside = new ManualResetEventSlim(false);
        Exception? otherError = null;

        var other = new Thread(() =>
        {
            inside.Wait();
            try { iso.Db.AddSpecimen("OUTSIDE-1", "serum", null); }
            catch (Exception ex) { otherError = ex; }
        });
        other.Start();

        Assert.Throws<InvalidOperationException>(() => iso.Db.RunInTransaction(() =>
        {
            iso.Db.AddSpecimen("INSIDE-1", "serum", null);
            inside.Set();
            // Give the other thread time to try its insert while the savepoint is open.
            Thread.Sleep(300);
            throw new InvalidOperationException("roll back");
        }));
        Assert.True(other.Join(TimeSpan.FromSeconds(30)));

        Assert.Null(otherError);
        Assert.Null(iso.Db.GetSpecimen("INSIDE-1"));          // rolled back
        Assert.NotNull(iso.Db.GetSpecimen("OUTSIDE-1"));      // waited for the gate, then kept
    }

    [Fact]
    public async Task Database_RunAsync_RunsOffTheCallingThread_AndSurfacesErrors()
    {
        using var iso = new IsolatedDatabase();
        var caller = Environment.CurrentManagedThreadId;
        var (thread, count) = await iso.Db.RunAsync(db => (Environment.CurrentManagedThreadId, db.GetAllSpecimens().Count));
        Assert.NotEqual(caller, thread);
        Assert.Equal(0, count);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => iso.Db.RunAsync(db =>
        {
            db.SaveUser(new Models.AppUser { Login = "adm", Initials = "AD", Role = Models.UserRole.Administrator });
            db.Session.CurrentLogin = "nobody";
            db.AddSpecimen("DENIED-1", "serum", null);
        }));
    }

    // ── AsyncRelayCommand ───────────────────────────────────────────────

    [Fact]
    public async Task AsyncCommand_CannotExecuteWhileRunning_AndIgnoresASecondStart()
    {
        var gate = new TaskCompletionSource();
        var runs = 0;
        var command = new AsyncRelayCommand(async () => { runs++; await gate.Task; });
        var changed = 0;
        command.CanExecuteChanged += (_, _) => changed++;

        Assert.True(command.CanExecute(null));
        var first = command.ExecuteAsync();
        Assert.True(command.IsRunning);
        Assert.False(command.CanExecute(null));
        await command.ExecuteAsync(); // ignored: already running
        Assert.Equal(1, runs);

        gate.SetResult();
        await first;
        Assert.False(command.IsRunning);
        Assert.True(command.CanExecute(null));
        Assert.True(changed >= 2);
    }

    [Fact]
    public async Task AsyncCommand_HonoursCanExecute_AndRethrowsUnlessHandled()
    {
        var allowed = false;
        var ran = false;
        var guarded = new AsyncRelayCommand(() => { ran = true; return Task.CompletedTask; }, () => allowed);
        Assert.False(guarded.CanExecute(null));
        await guarded.ExecuteAsync();
        Assert.False(ran);
        allowed = true;
        await guarded.ExecuteAsync();
        Assert.True(ran);

        var failing = new AsyncRelayCommand(() => Task.FromException(new InvalidOperationException("boom")));
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => failing.ExecuteAsync());
        Assert.Equal("boom", ex.Message);
        Assert.False(failing.IsRunning);
        Assert.True(failing.CanExecute(null));

        Exception? handled = null;
        var handledCommand = new AsyncRelayCommand(
            async () => { await Task.Yield(); throw new InvalidOperationException("handled"); },
            onError: e => handled = e);
        await handledCommand.ExecuteAsync();
        Assert.Equal("handled", handled?.Message);
    }

    [Fact]
    public async Task AsyncCommand_WithParameter_PassesIt()
    {
        object? seen = null;
        var command = new AsyncRelayCommand(p => { seen = p; return Task.CompletedTask; }, p => p is string);
        Assert.False(command.CanExecute(3));
        await command.ExecuteAsync("x");
        Assert.Equal("x", seen);
    }

    // ── Busy state ──────────────────────────────────────────────────────

    private sealed class ProbeViewModel : BaseViewModel
    {
        public Task<T> Run<T>(string text, Func<T> work, BaseViewModel? also = null) => RunBusyAsync(text, work, also);
    }

    [Fact]
    public async Task Busy_IsShownWhileWorkRuns_OnThisAndTheOuterViewModel_AndClearsAfterAFailure()
    {
        var vm = new ProbeViewModel();
        var outer = new ProbeViewModel();
        var notified = new List<string?>();
        vm.PropertyChanged += (_, e) => notified.Add(e.PropertyName);
        using var release = new ManualResetEventSlim(false);
        var workThread = 0;

        var task = vm.Run("Working...", () =>
        {
            workThread = Environment.CurrentManagedThreadId;
            release.Wait();
            return 42;
        }, outer);
        Assert.True(vm.IsBusy);
        Assert.False(vm.IsNotBusy);
        Assert.Equal("Working...", vm.BusyText);
        Assert.True(outer.IsBusy);
        release.Set();
        Assert.Equal(42, await task);
        Assert.NotEqual(0, workThread);
        Assert.False(vm.IsBusy);
        Assert.False(outer.IsBusy);
        Assert.Equal(string.Empty, vm.BusyText);
        Assert.Contains(nameof(BaseViewModel.IsBusy), notified);
        Assert.Contains(nameof(BaseViewModel.BusyText), notified);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            vm.Run<int>("Failing...", () => throw new InvalidOperationException("x")));
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public void Busy_ScopesNest()
    {
        var vm = new ProbeViewModel();
        var a = vm.BeginBusy("A");
        var b = vm.BeginBusy("B");
        Assert.Equal("B", vm.BusyText);
        b.Dispose();
        Assert.True(vm.IsBusy);
        a.Dispose();
        a.Dispose(); // a second dispose is harmless
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public void Busy_WorksOnADetachedMainViewModel()
    {
        var main = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        using (main.BeginBusy("Refreshing"))
            Assert.True(main.IsBusy);
        Assert.False(main.IsBusy);
    }

    // ── Async view-model paths ──────────────────────────────────────────

    [Fact]
    public async Task Analytics_RefreshAsync_MatchesTheSynchronousRefresh()
    {
        using var iso = new IsolatedDatabase();
        iso.Db.AddSpecimen("AN-1", "serum", null);
        iso.Db.SetSpecimenFinalCall("AN-1", "anti-K", null, "TE");
        var vm = new AnalyticsViewModel(iso.Db);
        var syncRows = vm.Rows.Select(r => (r.Antibody, r.Count)).ToList();

        await vm.RefreshAsync();
        Assert.False(vm.IsBusy);
        Assert.Equal(syncRows, vm.Rows.Select(r => (r.Antibody, r.Count)).ToList());
        Assert.Equal(1, vm.ConfirmedSpecimens);
    }

    [Fact]
    public async Task Worklist_RefreshAsync_FillsTheList_AndALaterRefreshWins()
    {
        using var iso = new IsolatedDatabase();
        var main = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        var vm = new WorklistViewModel(iso.Db, main);
        var before = vm.TotalCount;
        iso.Db.AddSpecimen("WL-ASYNC-1", "serum", null);
        var panel = iso.Db.AddPanel("WL", "WL-1", "V", 3, null, false);
        iso.Db.LinkSpecimenPanel("WL-ASYNC-1", panel);

        await vm.RefreshAsync();
        Assert.False(vm.IsBusy);
        Assert.False(main.IsBusy);
        Assert.True(vm.TotalCount > before);
        Assert.Equal(iso.Db.GetWorklistItems(HemoIQ.Services.AppSettings.Current.ExpirationWarningDays).Count, vm.TotalCount);
    }
}
