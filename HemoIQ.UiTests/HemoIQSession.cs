using System.Diagnostics;
using System.Text.Json;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Conditions;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;
using HemoIQ.Data;
using HemoIQ.Services;

namespace HemoIQ.UiTests;

/// <summary>
/// A UI-automation test (#44): Category=UiAutomation, skipped unless HEMOIQ_UI_TESTS=1, because it needs an
/// interactive desktop and takes over the mouse and keyboard while it runs.
/// </summary>
public sealed class UiFactAttribute : FactAttribute
{
    public const string EnableVariable = "HEMOIQ_UI_TESTS";

    public UiFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(EnableVariable) != "1")
            Skip = $"UI automation test: set {EnableVariable}=1 on an interactive desktop to run it.";
    }
}

/// <summary>
/// One run of HemoIQ.exe against a throwaway database in a new temp folder (the ui-test option), driven through
/// UI Automation. The real %AppData%\HemoIQ is never used: the app refuses ui-test without a database path and
/// refuses a path inside the user's data folder. Dispose closes the process this session started, by its id,
/// and deletes the folder.
/// </summary>
public sealed class HemoIQSession : IDisposable
{
    private readonly UIA3Automation _automation = new();
    private readonly Application _app;
    private readonly int _processId;

    public string Folder { get; }
    public string DatabasePath { get; }
    public Window Main { get; }
    public ConditionFactory Cf => _automation.ConditionFactory;

    /// <summary>Messages of the boxes <see cref="DismissMessageBoxes"/> answered, for the failure text.</summary>
    public List<string> Answered { get; } = new();

    private HemoIQSession(string folder, string databasePath, Application app)
    {
        Folder = folder;
        DatabasePath = databasePath;
        _app = app;
        _processId = app.ProcessId;
        Console.WriteLine($"HemoIQ ui-test process {_processId}, folder {folder}");
        Main = Retry.WhileNull(() => _app.GetMainWindow(_automation, TimeSpan.FromSeconds(2)),
                   TimeSpan.FromSeconds(60), TimeSpan.FromMilliseconds(500)).Result
               ?? throw new InvalidOperationException("HemoIQ's main window did not appear within 60 s.");
        if (!Main.Title.Contains("UI TEST", StringComparison.Ordinal))
            throw new InvalidOperationException($"The window '{Main.Title}' is not a ui-test run; stopping before touching it.");
    }

    /// <summary>Seeds a throwaway database with <paramref name="seed"/>, writes ui-test settings beside it and starts HemoIQ.</summary>
    public static HemoIQSession Start(Action<DatabaseService>? seed = null)
    {
        var folder = Path.Combine(Path.GetTempPath(), "hemoiq-uitest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var db = Path.Combine(folder, "hemoiq.db");
        using (var service = new DatabaseService(db, new SessionContext()))
            seed?.Invoke(service);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        // Settings beside the database (the app's data root in ui-test): no first-run prompts, no Windows password.
        var settings = HemoIQ.Models.LabSettings.CreateDefault();
        settings.IntendedUseAcknowledged = true;
        settings.RequireReauthentication = false;
        settings.CheckForUpdatesAtStartup = false;
        File.WriteAllText(Path.Combine(folder, "settings.json"), JsonSerializer.Serialize(settings));

        var exe = FindExe();
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
        };
        psi.ArgumentList.Add("--ui-test");
        psi.ArgumentList.Add("--database");
        psi.ArgumentList.Add(db);
        var app = Application.Launch(psi);
        try
        {
            return new HemoIQSession(folder, db, app);
        }
        catch
        {
            Kill(app.ProcessId);
            throw;
        }
    }

    /// <summary>HemoIQ.exe from the build output beside this test project (same configuration).</summary>
    internal static string FindExe()
    {
        var env = Environment.GetEnvironmentVariable("HEMOIQ_UI_EXE");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return env;
        var here = AppContext.BaseDirectory; // …\HemoIQ.UiTests\bin\<cfg>\net8.0-windows\
        // Prefer the app's own build output (its content files and runtime config), same configuration.
        var tfm = new DirectoryInfo(here.TrimEnd(Path.DirectorySeparatorChar));
        var cfg = tfm.Parent;
        var repo = cfg?.Parent?.Parent?.Parent;
        if (repo != null && cfg != null)
        {
            var own = Path.Combine(repo.FullName, "HemoIQ", "bin", cfg.Name, tfm.Name, "HemoIQ.exe");
            if (File.Exists(own)) return own;
        }
        var beside = Path.Combine(here, "HemoIQ.exe");
        if (File.Exists(beside)) return beside;
        throw new FileNotFoundException("HemoIQ.exe was not found beside the UI tests; build the solution first or set HEMOIQ_UI_EXE.");
    }

    // ---- Finding and acting -------------------------------------------------------------------------

    public AutomationElement Find(AutomationElement root, Func<ConditionFactory, ConditionBase> condition, string what, int seconds = 20)
    {
        var found = Retry.WhileNull(() => root.FindFirstDescendant(condition(Cf)),
            TimeSpan.FromSeconds(seconds), TimeSpan.FromMilliseconds(250)).Result;
        return found ?? throw new InvalidOperationException($"Not found: {what}. Answered so far: {string.Join(" | ", Answered)}");
    }

    public Button Button(AutomationElement root, string name) =>
        Find(root, c => c.ByControlType(ControlType.Button).And(c.ByName(name)), $"button '{name}'").AsButton();

    public TextBox TextBox(AutomationElement root, string name) =>
        Find(root, c => c.ByControlType(ControlType.Edit).And(c.ByName(name)), $"text box '{name}'").AsTextBox();

    /// <summary>Clicks a button once it is enabled.</summary>
    public void Click(AutomationElement root, string name)
    {
        var button = Button(root, name);
        Retry.WhileFalse(() => button.IsEnabled, TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(250));
        if (!button.IsEnabled) throw new InvalidOperationException($"The button '{name}' stayed disabled.");
        button.Invoke();
        Wait.UntilInputIsProcessed();
    }

    public void SelectTab(string header)
    {
        var tab = Find(Main, c => c.ByControlType(ControlType.TabItem).And(c.ByName(header)), $"tab '{header}'").AsTabItem();
        tab.Select();
        Wait.UntilInputIsProcessed();
    }

    public void Type(TextBox box, string text)
    {
        box.Focus();
        box.Text = text;
        Wait.UntilInputIsProcessed();
    }

    /// <summary>A modal window of HemoIQ titled <paramref name="title"/>, waiting for it to open.</summary>
    public Window Dialog(string title, int seconds = 20)
    {
        var w = Retry.WhileNull(() => ModalWindows().FirstOrDefault(m => m.Title.Contains(title, StringComparison.Ordinal)),
            TimeSpan.FromSeconds(seconds), TimeSpan.FromMilliseconds(250)).Result;
        return w ?? throw new InvalidOperationException(
            $"The dialog '{title}' did not open. Open: {string.Join(", ", ModalWindows().Select(m => m.Title))}. Answered: {string.Join(" | ", Answered)}");
    }

    /// <summary>The process's windows other than the main one: its dialogs and message boxes.</summary>
    private Window[] ModalWindows()
    {
        var found = new List<Window>();
        try { found.AddRange(Main.ModalWindows); }
        catch (Exception) { /* the main window is busy */ }
        try
        {
            foreach (var w in _app.GetAllTopLevelWindows(_automation))
                if (w.Properties.ProcessId.ValueOrDefault == _processId && !found.Any(f => SameElement(f, w)) && !SameElement(w, Main))
                    found.Add(w);
        }
        catch (Exception) { /* a window closed while being listed */ }
        return found.ToArray();
    }

    private static bool SameElement(AutomationElement a, AutomationElement b)
    {
        try { return a.Equals(b); }
        catch (Exception) { return false; }
    }

    /// <summary>
    /// Answers the confirmation boxes the workflow raises (a MessageBox has a static text and Yes/OK buttons),
    /// taking the affirmative answer, until none has appeared for <paramref name="quietMs"/>. Returns their texts.
    /// </summary>
    public List<string> DismissMessageBoxes(int quietMs = 1500, string affirmative = "Yes")
    {
        var answered = new List<string>();
        var quietSince = Stopwatch.StartNew();
        while (quietSince.ElapsedMilliseconds < quietMs)
        {
            var box = ModalWindows().FirstOrDefault(IsMessageBox);
            if (box == null)
            {
                Thread.Sleep(200);
                continue;
            }
            var text = string.Join(" ", box.FindAllDescendants(c => c.ByControlType(ControlType.Text)).Select(t => t.Name));
            var button = box.FindFirstDescendant(c => c.ByControlType(ControlType.Button).And(c.ByName(affirmative)))
                         ?? box.FindFirstDescendant(c => c.ByControlType(ControlType.Button).And(c.ByName("OK")));
            if (button == null) throw new InvalidOperationException($"A message box has no {affirmative}/OK button: {box.Title}: {text}");
            answered.Add($"{box.Title}: {text}");
            button.AsButton().Invoke();
            Wait.UntilInputIsProcessed();
            quietSince.Restart();
        }
        Answered.AddRange(answered);
        return answered;
    }

    private static bool IsMessageBox(Window w)
    {
        try { return w.ClassName == "#32770"; }
        catch (Exception) { return false; }
    }

    public void PressKey(VirtualKeyShort key)
    {
        Keyboard.Press(key);
        Keyboard.Release(key);
        Wait.UntilInputIsProcessed();
    }

    // ---- Clean-up ----------------------------------------------------------------------------------

    /// <summary>Stops the HemoIQ this session started (by its process id only) and deletes the throwaway folder.</summary>
    public void Dispose()
    {
        try { _app.Close(); } catch (Exception) { /* fall through to the kill */ }
        Kill(_processId);
        _automation.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        for (var i = 0; i < 10 && Directory.Exists(Folder); i++)
        {
            try { Directory.Delete(Folder, recursive: true); }
            catch (IOException) { Thread.Sleep(300); }
            catch (UnauthorizedAccessException) { Thread.Sleep(300); }
        }
    }

    private static void Kill(int processId)
    {
        try
        {
            using var p = Process.GetProcessById(processId);
            if (!p.WaitForExit(5000))
            {
                p.Kill();
                p.WaitForExit(5000);
            }
        }
        catch (ArgumentException) { /* already exited */ }
        catch (InvalidOperationException) { /* already exited */ }
    }
}
