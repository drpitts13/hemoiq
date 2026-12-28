using System;
using HemoIQ.Data;
using HemoIQ.Data.Providers;
using HemoIQ.Data.Repositories;
using HemoIQ.Services;
using HemoIQ.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace HemoIQ
{
    /// <summary>
    /// The composition root: the one place that decides which implementation each service gets.
    /// <see cref="App.OnStartup"/> builds the provider and resolves <see cref="MainWindow"/>; nothing
    /// else creates the database, analyzer, settings or session for the running application.
    /// See docs/developer-conventions.md ("Composition root").
    /// </summary>
    public static class AppServices
    {
        /// <summary>
        /// Registers the application's services. Everything is a singleton: one workstation, one
        /// database connection, one signed-in user.
        /// </summary>
        /// <param name="dbPath">
        /// The database file; when null, the workstation's database connection (database.json, #44:
        /// a shared SQL Server database) or else the default SQLite file. The HEMOIQ_DB environment
        /// variable (a SQLite file) wins over a database connection file.
        /// </param>
        /// <param name="loadSettings">Read settings.json when the settings are first resolved.</param>
        /// <param name="training">A competency session: builds the training window's services on its training database.</param>
        /// <param name="launch">The command line (#44: a UI-automation run); <see cref="LaunchOptions.Normal"/> when null.</param>
        public static ServiceCollection Register(string? dbPath = null, bool loadSettings = true, TrainingSession? training = null,
            LaunchOptions? launch = null)
        {
            var services = new ServiceCollection();
            if (training != null) services.AddSingleton(training);
            services.AddSingleton(launch ?? LaunchOptions.Normal);
            // Structured logging (#47): the process's one rolling file sink; ILogger<T> for new code.
            services.AddSingleton(AppLog.Factory);
            services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(Microsoft.Extensions.Logging.Logger<>));

            // Settings are per workstation: the facade's instance is the registered one.
            services.AddSingleton<ISettingsProvider>(_ =>
            {
                var settings = AppSettings.Instance;
                if (loadSettings) settings.Load();
                return settings;
            });
            services.AddSingleton<ISessionContext>(_ => new SessionContext());

            services.AddSingleton(sp =>
            {
                var connection = dbPath == null && training == null &&
                                 string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HEMOIQ_DB"))
                    ? DatabaseConnectionStore.Load()
                    : null;
                var db = DatabaseService.OpenConfigured(connection, dbPath,
                    sp.GetRequiredService<ISessionContext>(),
                    sp.GetRequiredService<ISettingsProvider>());
                // Training data is never opened as the laboratory database, and the reverse.
                if (training == null && (db.IsTrainingDatabase || TrainingWorkspace.IsTrainingPath(db.DbPath)) ||
                    training != null && !db.IsTrainingDatabase)
                {
                    db.Dispose();
                    throw new InvalidOperationException(training == null
                        ? $"{db.DbPath} is a training workspace, not the laboratory database."
                        : $"{db.DbPath} is not a training workspace.");
                }
                return db;
            });
            // The repository interfaces are views of the same database object.
            services.AddSingleton<ISpecimenRepository>(sp => sp.GetRequiredService<DatabaseService>());
            services.AddSingleton<IPatientRepository>(sp => sp.GetRequiredService<DatabaseService>());
            services.AddSingleton<IPanelRepository>(sp => sp.GetRequiredService<DatabaseService>());
            services.AddSingleton<IReactionRepository>(sp => sp.GetRequiredService<DatabaseService>());
            services.AddSingleton<IAnalysisRepository>(sp => sp.GetRequiredService<DatabaseService>());
            services.AddSingleton<IRuleRepository>(sp => sp.GetRequiredService<DatabaseService>());
            services.AddSingleton<IAuditLog>(sp => sp.GetRequiredService<DatabaseService>());
            services.AddSingleton<IUserRepository>(sp => sp.GetRequiredService<DatabaseService>());
            services.AddSingleton<IDatabaseMaintenance>(sp => sp.GetRequiredService<DatabaseService>());
            services.AddSingleton<IAccountRepository>(sp => sp.GetRequiredService<DatabaseService>());
            services.AddSingleton<IAuditKeyRepository>(sp => sp.GetRequiredService<DatabaseService>());
            services.AddSingleton<IChangeFeed>(sp => sp.GetRequiredService<DatabaseService>());
            services.AddSingleton<ISignatureRepository>(sp => sp.GetRequiredService<DatabaseService>());

            // Re-authentication at Confirm ID and supervisor review (#14): the Windows credential
            // prompt in the application; tests construct the gate with a fake.
            services.AddSingleton<IReauthenticator, WindowsReauthenticator>();
            services.AddSingleton<IInAppPasswordPrompt, Views.Dialogs.SignInDialogPasswordPrompt>();
            services.AddSingleton(sp => new ReauthenticationGate(
                sp.GetRequiredService<IReauthenticator>(), sp.GetRequiredService<ISettingsProvider>(),
                sp.GetRequiredService<IInAppPasswordPrompt>()));

            services.AddSingleton<ITiterRepository>(sp => sp.GetRequiredService<DatabaseService>());
            services.AddSingleton<IPrenatalRepository>(sp => sp.GetRequiredService<DatabaseService>());
            services.AddSingleton<ICompetencyRepository>(sp => sp.GetRequiredService<DatabaseService>());
            services.AddSingleton<IClinicalWorkupRepository>(sp => sp.GetRequiredService<DatabaseService>());

            services.AddSingleton(sp => new AntibodyAnalyzer(sp.GetRequiredService<DatabaseService>()));
            services.AddSingleton(sp => new ReportService(
                sp.GetRequiredService<DatabaseService>(), sp.GetRequiredService<ISettingsProvider>()));

            services.AddSingleton(sp => new Services.Lis.LisExportService(
                sp.GetRequiredService<DatabaseService>(), sp.GetRequiredService<ISettingsProvider>()));
            services.AddSingleton(sp => new Services.Updates.UpdateCheckService(sp.GetRequiredService<ISettingsProvider>()));
            services.AddSingleton(sp => new Services.Lis.Hl7InboundService(
                sp.GetRequiredService<DatabaseService>(), sp.GetRequiredService<ISettingsProvider>()));
            services.AddSingleton(sp => new Services.Exports.NightlyExportService(
                sp.GetRequiredService<DatabaseService>(), sp.GetRequiredService<ISettingsProvider>()));

            // Per-user layout memory and dismissed notifications (round 2 #43, #42): user-state.json, not lab settings.
            services.AddSingleton(_ => new UserStateStore());

            services.AddSingleton<MainViewModel>();
            services.AddTransient<MainWindow>();
            return services;
        }

        /// <summary>Builds the provider. Disposing it disposes the database.</summary>
        public static ServiceProvider Build(string? dbPath = null, bool loadSettings = true, TrainingSession? training = null,
            LaunchOptions? launch = null) =>
            Register(dbPath, loadSettings, training, launch).BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateOnBuild = true,
                ValidateScopes = true,
            });
    }
}
