using System;
using HemoIQ.Data;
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
        /// <param name="dbPath">The database file; the default location when null.</param>
        /// <param name="loadSettings">Read settings.json when the settings are first resolved.</param>
        public static ServiceCollection Register(string? dbPath = null, bool loadSettings = true)
        {
            var services = new ServiceCollection();

            // Settings are per workstation: the facade's instance is the registered one.
            services.AddSingleton<ISettingsProvider>(_ =>
            {
                var settings = AppSettings.Instance;
                if (loadSettings) settings.Load();
                return settings;
            });
            services.AddSingleton<ISessionContext>(_ => new SessionContext());

            services.AddSingleton(sp => new DatabaseService(dbPath,
                sp.GetRequiredService<ISessionContext>(),
                sp.GetRequiredService<ISettingsProvider>()));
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

            // Re-authentication at Confirm ID and supervisor review (#14): the Windows credential
            // prompt in the application; tests construct the gate with a fake.
            services.AddSingleton<IReauthenticator, WindowsReauthenticator>();
            services.AddSingleton(sp => new ReauthenticationGate(
                sp.GetRequiredService<IReauthenticator>(), sp.GetRequiredService<ISettingsProvider>()));

            services.AddSingleton(sp => new AntibodyAnalyzer(sp.GetRequiredService<DatabaseService>()));
            services.AddSingleton(sp => new ReportService(
                sp.GetRequiredService<DatabaseService>(), sp.GetRequiredService<ISettingsProvider>()));

            services.AddSingleton(sp => new Services.Lis.LisExportService(
                sp.GetRequiredService<DatabaseService>(), sp.GetRequiredService<ISettingsProvider>()));
            services.AddSingleton(sp => new Services.Updates.UpdateCheckService(sp.GetRequiredService<ISettingsProvider>()));

            services.AddSingleton<MainViewModel>();
            services.AddTransient<MainWindow>();
            return services;
        }

        /// <summary>Builds the provider. Disposing it disposes the database.</summary>
        public static ServiceProvider Build(string? dbPath = null, bool loadSettings = true) =>
            Register(dbPath, loadSettings).BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateOnBuild = true,
                ValidateScopes = true,
            });
    }
}
