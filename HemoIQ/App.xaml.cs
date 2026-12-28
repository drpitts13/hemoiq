using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using HemoIQ.Help;
using HemoIQ.Services.Vendors;
using HemoIQ.Data;
using HemoIQ.Services;
using Microsoft.Extensions.DependencyInjection;

namespace HemoIQ
{
    public partial class App : Application
    {
        /// <summary>The composition root's container (<see cref="AppServices"/>); disposed on exit.</summary>
        private ServiceProvider? _services;

        protected override void OnStartup(StartupEventArgs e)
        {
            // Before anything formats or parses a date: Gregorian calendar and ":" times, whatever the regional settings.
            AppCulture.Apply();
            AppDataPaths.MigrateUserData();
            if (Services.Exports.ExportCommandLine.IsExportCommand(e.Args))
            {
                // #33: HemoIQ.exe --export ... writes a file from the configured database (read-only) and exits; no window opens.
                Shutdown(RunExportCommand(e.Args));
                return;
            }
            DispatcherUnhandledException += (_, args) =>
            {
                AppLog.Error("Unhandled exception", args.Exception);
                MessageBox.Show(args.Exception.Message, "HemoIQ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                args.Handled = true;
            };
            AppLog.Info("Application starting");
            foreach (var problem in EmbeddedDataValidation.Problems())
                AppLog.Error(problem);
            EventManager.RegisterClassHandler(
                typeof(Window),
                Keyboard.PreviewKeyDownEvent,
                new KeyEventHandler(OnPreviewKeyDown));

            var manualFlag = Array.FindIndex(e.Args, a =>
                string.Equals(a, "--write-manual", StringComparison.OrdinalIgnoreCase));
            if (manualFlag >= 0)
            {
                var path = manualFlag + 1 < e.Args.Length
                    ? e.Args[manualFlag + 1]
                    : Path.Combine(AppContext.BaseDirectory, "USER_MANUAL.md");
                var directory = Path.GetDirectoryName(Path.GetFullPath(path));
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);
                File.WriteAllText(path, UserManual.Build());
                Shutdown();
                return;
            }

            if (e.Args.Any(a => string.Equals(a, "--seed-clinical", StringComparison.OrdinalIgnoreCase)))
            {
                using var db = new DatabaseService();
                var analyzer = new AntibodyAnalyzer(db);
                ClinicalDataSeeder.SeedIfNeeded(db, analyzer);
                DemoDataSeeder.SeedIfNeeded(db);
                DemoDataSeeder.AnalyzeIfNeverAnalyzed(db, analyzer);
                E2EWorkflowSeeder.SeedIfNeeded(db, analyzer);
                Shutdown();
                return;
            }

            if (e.Args.Any(a => string.Equals(a, "--import-vendor-samples", StringComparison.OrdinalIgnoreCase)))
            {
                using var db = new DatabaseService();
                var results = HemoIQ.Services.Vendors.VendorLiveImport
                    .ImportRandomLotPerVendorAsync(db).GetAwaiter().GetResult();
                foreach (var row in results)
                    Console.WriteLine($"{row.Vendor}: {(row.Persisted ? "OK" : "SKIP")} {row.LotNumber} {row.Message}");
                Shutdown(results.Any(r => r.DownloadSupported && !r.Persisted) ? 2 : 0);
                return;
            }

            base.OnStartup(e);

            _services = AppServices.Build();
            ApplyDisplayPreferences(_services.GetRequiredService<ISettingsProvider>());
            if (!DatabaseReachable(_services))
            {
                Shutdown(3);
                return;
            }
            if (!SignInIfInAppAccounts(_services.GetRequiredService<DatabaseService>()))
            {
                Shutdown(0);
                return;
            }
            var window = _services.GetRequiredService<MainWindow>();
            MainWindow = window;
            window.Show();
        }

        /// <summary>
        /// HemoIQ accounts (#24): nobody acts under the Windows logon; the person signs in first. Returns
        /// false when they cancel (the application closes). Windows-login mode: nothing to do.
        /// </summary>
        private bool SignInIfInAppAccounts(DatabaseService db)
        {
            if (!db.InAppAccountsEnabled) return true;
            db.Session.CurrentLogin = string.Empty;
            var mode = ShutdownMode;
            ShutdownMode = ShutdownMode.OnExplicitShutdown; // the sign-in dialog is not the main window
            try
            {
                return new Views.Dialogs.SignInDialog(db).ShowDialog() == true;
            }
            finally
            {
                ShutdownMode = mode;
            }
        }

        /// <summary>
        /// Theme (#31), UI language (#40) and the Windows text size (#41), per workstation: applied now, again whenever Preferences are
        /// saved, and when Windows high contrast or the Windows app mode changes. No restart is needed.
        /// </summary>
        private void ApplyDisplayPreferences(ISettingsProvider settings)
        {
            Themes.ThemeManager.RegisterWindowDefaults();
            Accessibility.TextScale.RegisterWindowDefaults();
            void Apply()
            {
                Themes.ThemeManager.ApplySetting(Resources, settings.Current.Theme);
                Localization.LocalizedStrings.Instance.SetLanguage(settings.Current.UiLanguage);
                Accessibility.TextScale.Apply(Resources, Accessibility.TextScale.WindowsFactor());
                Accessibility.TouchMode.Apply(Resources, settings.Current.TouchMode); // last: layers on the theme
            }
            Apply();
            settings.Changed += (_, _) => Dispatcher.BeginInvoke(Apply);
            SystemParameters.StaticPropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(SystemParameters.HighContrast)) Dispatcher.BeginInvoke(Apply);
            };
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, args) =>
            {
                if (args.Category is Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.Color
                    or Microsoft.Win32.UserPreferenceCategory.Accessibility or Microsoft.Win32.UserPreferenceCategory.Window)
                    Dispatcher.BeginInvoke(Apply);
            };
        }

        /// <summary>
        /// Opens the database before the main window (#44). When a configured SQL Server cannot be
        /// reached, says so and offers to fall back to the local SQLite database for this session
        /// only (the connection file is kept); otherwise HemoIQ closes.
        /// </summary>
        private bool DatabaseReachable(ServiceProvider services)
        {
            try
            {
                services.GetRequiredService<Data.DatabaseService>();
                return true;
            }
            catch (Exception ex) when (ex is System.Data.Common.DbException or InvalidOperationException or ArgumentException)
            {
                var settings = Data.Providers.DatabaseConnectionStore.Load();
                AppLog.Error($"Database could not be opened ({settings.DisplayName})", ex);
                if (!settings.IsSqlServer)
                {
                    MessageBox.Show($"The HemoIQ database could not be opened: {ex.Message}", "HemoIQ",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }
                var answer = MessageBox.Show(
                    $"The shared database ({settings.DisplayName}) could not be opened:\n\n{ex.Message}\n\n" +
                    "Yes: work in this workstation's local SQLite database for this session (results saved there are NOT in the shared database).\n" +
                    "No: close HemoIQ (ask IT to check the server, or change it in Tools > Database Connection).",
                    "HemoIQ — database connection", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes) return false;
                services.Dispose();
                _services = AppServices.Build(Data.DatabaseService.DefaultSqlitePath());
                AppLog.Info("Working in the local SQLite database for this session (shared database unreachable).");
                return true;
            }
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static extern bool AttachConsole(int processId);

        /// <summary>Parses and runs a command-line export; messages go to the console that started HemoIQ, if any.</summary>
        private static int RunExportCommand(string[] args)
        {
            AttachConsole(-1); // the parent console (cmd, PowerShell, Task Scheduler log); harmless when there is none
            var output = Console.Out;
            if (!Services.Exports.ExportCommandLine.TryParse(args, DateTime.Today, out var command, out var error))
            {
                output.WriteLine(error);
                output.WriteLine(Services.Exports.ExportCommandLine.Usage);
                return 1;
            }
            return Services.Exports.ExportCommandLine.Execute(command!,
                () => Data.DatabaseService.OpenReadOnly(Data.Providers.DatabaseConnectionStore.Load(), Data.DatabaseService.DefaultSqlitePath()),
                output, DateTime.Now);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _services?.Dispose();
            base.OnExit(e);
        }

        private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.F1 || e.Handled) return;
            if (sender is Views.Dialogs.HelpWindow) return;

            e.Handled = true;
            var origin = Keyboard.FocusedElement as DependencyObject ?? sender as DependencyObject;
            HelpService.Show(HelpLocator.From(origin));
        }
    }
}
