using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.Views.Dialogs;

namespace HemoIQ.Tests;

/// <summary>First-run lab setup wizard (round 2 #38).</summary>
[Collection("PersistentDatabase")]
public class LabSetupTests
{
    /// <summary>Settings in memory: nothing is written to disk.</summary>
    private sealed class MemorySettings : ISettingsProvider
    {
        public LabSettings Current { get; set; } = LabSettings.CreateDefault();
        public event EventHandler? Changed;
        public int Saves { get; private set; }
        public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
        public void Load(string? path = null) { }
        public void Save(string? path = null)
        {
            Current.Clamp();
            Saves++;
            RaiseChanged();
        }
    }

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
    public void IsOffered_OnlyOnANewDatabaseWithoutALabProfile_AndNeverInATestHost()
    {
        using var iso = new IsolatedDatabase();
        var s = LabSettings.CreateDefault();
        Assert.True(LabSetup.HasNoLabProfile(s));
        Assert.True(LabSetup.IsNeeded(iso.Db, s));
        // The test host sets the app-data override and is not the App: never shown here.
        Assert.False(LabSetup.ShouldOfferAtStartup(isRealApplication: true, isTraining: false, iso.Db, s));
        Assert.False(LabSetup.ShouldOfferAtStartup(isRealApplication: false, isTraining: false, iso.Db, s));

        Assert.False(LabSetup.HasNoLabProfile(new LabSettings { LabName = "St Elsewhere Blood Bank" }));
        Assert.False(LabSetup.HasNoLabProfile(new LabSettings { ReportPhone = "555-0100" }));

        // Once completed or skipped, it is not needed again (Tools still opens it).
        LabSetup.RecordSkipped(iso.Db, new MemorySettings());
        Assert.False(LabSetup.IsNeeded(iso.Db, s));
    }

    [Fact]
    public void Apply_ChangesOnlyTheStepsNotSkipped_WithOneAuditEvent()
    {
        using var iso = new IsolatedDatabase();
        var settings = new MemorySettings();
        settings.Current.BackupFolder = @"D:\Old";
        var changed = LabSetup.Apply(iso.Db, settings, new LabSetupChoices
        {
            LabName = "  Central Blood Bank ",
            Department = "Transfusion Medicine",
            ReportPhone = "555-0100",
            AcsAdditionalAntigens = "Lea, M",
            Theme = "Dark",
        }, LabSetup.Completed);

        Assert.Equal("Central Blood Bank", settings.Current.LabName);
        Assert.Equal("Dark", settings.Current.Theme);
        Assert.Equal(@"D:\Old", settings.Current.BackupFolder); // backup step skipped
        Assert.Equal(1, settings.Saves);
        Assert.Contains("LabName", changed);
        Assert.Contains("Theme", changed);
        Assert.DoesNotContain("BackupFolder", changed);

        var audit = Assert.Single(iso.Db.GetAuditEventsByAction(LabSetup.AuditAction));
        Assert.Equal(LabSetup.Completed, audit.Reason);
        Assert.Equal("Immunohematology Laboratory", JsonDocument.Parse(audit.BeforeJson!).RootElement.GetProperty("LabName").GetString());
        Assert.Equal("Central Blood Bank", JsonDocument.Parse(audit.AfterJson!).RootElement.GetProperty("LabName").GetString());
    }

    [Fact]
    public void Apply_RefusesBadChoices_AndNeedsConfigurePreferences()
    {
        using var iso = new IsolatedDatabase();
        var settings = new MemorySettings();
        Assert.NotEmpty(LabSetup.Validate(new LabSetupChoices { BackupIntervalHours = 999 }));
        Assert.NotEmpty(LabSetup.Validate(new LabSetupChoices { BackupKeepCount = 0 }));
        Assert.NotEmpty(LabSetup.Validate(new LabSetupChoices { Theme = "Purple" }));
        Assert.NotEmpty(LabSetup.Validate(new LabSetupChoices { LabName = "  " }));
        Assert.Throws<ArgumentException>(() => LabSetup.Apply(iso.Db, settings, new LabSetupChoices { BackupKeepCount = 0 }, LabSetup.Completed));
        Assert.Equal(0, settings.Saves);

        // A registered Technologist may not change the preferences.
        iso.Session.CurrentLogin = "admin1";
        iso.Db.SaveUser(new AppUser { Login = "admin1", Initials = "AD", Role = UserRole.Administrator });
        iso.Db.SaveUser(new AppUser { Login = "tech1", Initials = "TE", Role = UserRole.Technologist });
        iso.Session.CurrentLogin = "tech1";
        Assert.Throws<UnauthorizedAccessException>(() => LabSetup.Apply(iso.Db, settings, new LabSetupChoices { LabName = "X" }, LabSetup.Completed));
        Assert.Empty(iso.Db.GetAuditEventsByAction(LabSetup.AuditAction));
    }

    [Fact]
    public void Wizard_WalksFiveSkippableSteps_RegistersTheFirstAdministrator_AndSaves() => OnSta(() =>
    {
        using var iso = new IsolatedDatabase();
        iso.Session.CurrentLogin = "labadmin";
        var settings = new MemorySettings();
        var wizard = new LabSetupWizard(iso.Db, settings);
        try
        {
            Assert.Equal(0, wizard.Step);
            ((TextBox)wizard.FindName("LabNameBox")).Text = "Central Blood Bank";
            Assert.Empty(wizard.Next());
            Assert.Equal(1, wizard.Step);
            Assert.Equal("labadmin", ((TextBox)wizard.FindName("AdminLoginBox")).Text);
            ((TextBox)wizard.FindName("AdminInitialsBox")).Text = "la";
            Assert.Empty(wizard.Next());
            Assert.Empty(wizard.SkipStep()); // ACS
            Assert.True(wizard.IsSkipped(2));
            ((TextBox)wizard.FindName("BackupIntervalBox")).Text = "abc";
            Assert.Empty(wizard.Next());
            wizard.Back();
            Assert.Equal(3, wizard.Step);
            Assert.Empty(wizard.Next());
            Assert.Equal(4, wizard.Step);
            // Finish refuses the bad backup interval and changes nothing.
            var problems = wizard.Next();
            Assert.Contains(problems, p => p.Contains("hours", StringComparison.Ordinal));
            Assert.False(wizard.Done);
            Assert.Equal(0, settings.Saves);

            wizard.Back();
            ((TextBox)wizard.FindName("BackupIntervalBox")).Text = "12";
            wizard.Next();
            Assert.Empty(wizard.Next());
            Assert.True(wizard.Done);
            Assert.Equal("Central Blood Bank", settings.Current.LabName);
            Assert.Equal(12, settings.Current.BackupIntervalHours);
            Assert.Equal("labadmin", wizard.RegisteredAdministrator);
            var admin = Assert.Single(iso.Db.GetUsers());
            Assert.Equal(UserRole.Administrator, admin.Role);
            Assert.Equal("LA", admin.Initials, ignoreCase: true);
            Assert.Single(iso.Db.GetAuditEventsByAction(LabSetup.AuditAction));
            Assert.Single(iso.Db.GetAuditEventsByAction("add_user"));
            Assert.False(LabSetup.IsNeeded(iso.Db, settings.Current));
        }
        finally
        {
            wizard.Close();
        }
    });

    [Fact]
    public void ToolsMenu_OpensTheWizard_AndTheHelpTopicExists() => OnSta(() =>
    {
        Assert.NotNull(HemoIQ.Help.HelpCatalog.Find("lab-setup"));
        // Never shown: the Loaded handler's start-up prompts are modal.
        var window = new MainWindow();
        var vm = (HemoIQ.ViewModels.MainViewModel)window.DataContext;
        try
        {
            Assert.NotNull(vm.ShowSetupWizardCommand);
            Assert.True(vm.ShowSetupWizardCommand!.CanExecute(null));
            Assert.Contains(window.Palette.Search("setup wizard", 5), m => m.Title.Contains("Setup", StringComparison.Ordinal));
        }
        finally
        {
            vm.Dispose();
        }
    });
}
