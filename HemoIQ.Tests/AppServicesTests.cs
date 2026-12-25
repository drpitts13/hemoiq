using HemoIQ.Data;
using HemoIQ.Data.Repositories;
using HemoIQ.Services;
using HemoIQ.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace HemoIQ.Tests;

/// <summary>The composition root (HemoIQ/AppServices.cs) wires one database, session and settings through the app.</summary>
[Collection("PersistentDatabase")]
public class AppServicesTests
{
    private static string TempDb() => Path.Combine(Path.GetTempPath(), $"hemoiq_di_{Guid.NewGuid():N}.db");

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
    public void RepositoryInterfaces_AreTheSingleDatabase_WithTheRegisteredSessionAndSettings()
    {
        var path = TempDb();
        try
        {
            using (var sp = AppServices.Build(path, loadSettings: false))
            {
                var db = sp.GetRequiredService<DatabaseService>();
                Assert.Equal(path, db.DbPath);
                Assert.Same(db, sp.GetRequiredService<ISpecimenRepository>());
                Assert.Same(db, sp.GetRequiredService<IPatientRepository>());
                Assert.Same(db, sp.GetRequiredService<IPanelRepository>());
                Assert.Same(db, sp.GetRequiredService<IReactionRepository>());
                Assert.Same(db, sp.GetRequiredService<IAnalysisRepository>());
                Assert.Same(db, sp.GetRequiredService<IRuleRepository>());
                Assert.Same(db, sp.GetRequiredService<IAuditLog>());
                Assert.Same(db, sp.GetRequiredService<IUserRepository>());
                Assert.Same(sp.GetRequiredService<ISessionContext>(), db.Session);
                Assert.Same(AppSettings.Instance, sp.GetRequiredService<ISettingsProvider>());
                Assert.Same(AppSettings.Instance, db.Settings);
                Assert.Same(sp.GetRequiredService<AntibodyAnalyzer>(), sp.GetRequiredService<AntibodyAnalyzer>());
                Assert.Equal(Environment.UserName, db.Session.CurrentLogin);
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { File.Delete(path); } catch (IOException) { }
        }
    }

    [Fact]
    public void MainViewModel_IsResolved_WithTheInjectedServices()
    {
        var path = TempDb();
        try
        {
            OnSta(() =>
            {
                using var sp = AppServices.Build(path, loadSettings: false);
                var vm = sp.GetRequiredService<MainViewModel>();
                Assert.Same(sp.GetRequiredService<DatabaseService>(), vm.Database);
                Assert.Same(sp.GetRequiredService<AntibodyAnalyzer>(), vm.Analyzer);
                Assert.Same(sp.GetRequiredService<ReportService>(), vm.Reports);
                Assert.Same(sp.GetRequiredService<ISessionContext>(), vm.Session);
                Assert.Same(vm, sp.GetRequiredService<MainViewModel>());
                Assert.False(vm.IsBusy);
            });
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { File.Delete(path); } catch (IOException) { }
        }
    }

    [Fact]
    public void AppSettingsFacade_DelegatesToTheRegisteredProvider()
    {
        var previous = AppSettings.Current;
        try
        {
            var replacement = Models.LabSettings.CreateDefault();
            replacement.LabName = "Facade check";
            var raised = 0;
            void OnChanged(object? s, EventArgs e) => raised++;
            AppSettings.Changed += OnChanged;
            AppSettings.Instance.Current = replacement;
            Assert.Same(replacement, AppSettings.Current);
            AppSettings.RaiseChanged();
            AppSettings.Changed -= OnChanged;
            Assert.Equal(1, raised);
        }
        finally
        {
            AppSettings.Current = previous;
        }
    }
}
