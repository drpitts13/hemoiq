using System.Windows;
using HemoIQ.Models;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.Views.Dialogs;

namespace HemoIQ.Tests;

/// <summary>
/// Every dialog must fit a 1366×768 workstation: the work area there is about 728 px tall
/// (768 minus the taskbar). A dialog taller than that hides its Save/Cancel buttons below the
/// screen (found in Preferences, Iteration 122). Each dialog is shown off-screen with no height
/// cap and its natural height is measured; a dialog that cannot fit must scroll and cap itself
/// like Preferences does.
/// </summary>
[Collection("PersistentDatabase")]
public class DialogHeightGuardTests
{
    private const double SmallScreenWorkArea = 728;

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

    private static double NaturalHeight(Window dlg, bool capsItself)
    {
        dlg.WindowStartupLocation = WindowStartupLocation.Manual;
        dlg.Left = -10000; dlg.Top = -10000; dlg.ShowInTaskbar = false; dlg.ShowActivated = false;
        if (!capsItself) dlg.MaxHeight = double.PositiveInfinity;
        dlg.Show();
        try
        {
            dlg.UpdateLayout();
            return dlg.ActualHeight;
        }
        finally
        {
            dlg.Close();
        }
    }

    [Theory]
    [MemberData(nameof(UiLanguageScope.All), MemberType = typeof(UiLanguageScope))]
    public void EveryDialog_FitsASmallScreen_OrCapsItself(string language) => OnSta(() =>
    {
        using var uiLanguage = new UiLanguageScope(language);
        using var iso = new IsolatedDatabase();
        var dialogs = new (string Name, Func<Window> Make, bool CapsItself)[]
        {
            ("Specimen", () => new SpecimenDialog(), false),
            ("Patient", () => new PatientDialog("MRN-1", null), false),
            ("Panel", () => new PanelDialog(), false),
            ("Panel run", () => new PanelRunDialog(), false),
            ("Rule", () => new RuleDialog(), false),
            ("Reason", () => new ReasonDialog("Enter the reason for this change."), false),
            ("Purge database", () => new PurgeDatabaseDialog(iso.Db), false),
            ("Genotype import", () => new GenotypeImportDialog(iso.Db, "MRN-1"), false),
            ("Antigen-negative units", () => new AntigenNegativeCalculatorDialog("anti-K; anti-E"), false),
            ("Preferences", () => new SettingsDialog(), true),
            ("Roles and permissions", () => new RolePermissionsDialog(iso.Db), false),
            ("De-identified export", () => new DeidentifiedExportDialog(iso.Db, "S-1"), false),
            ("De-identified free-text review", () => new DeidReviewDialog(DeidReviewTests.SampleReview(iso.Db)), false),
            ("Report template", () => new ReportTemplateDialog(HemoIQ.Models.LabSettings.CreateDefault()), false),
            ("LIS message log", () => new LisMessageLogDialog(iso.Db), false),
            ("Database connection", () => new DatabaseConnectionDialog(iso.Db, new HemoIQ.Data.Providers.DatabaseConnectionSettings()), false),
            ("Copy to SQL Server", () => new CopyToSqlServerDialog(iso.Db, new HemoIQ.Data.Providers.DatabaseConnectionSettings()), false),
            ("Record titer", () => new TiterDialog("ACC-1", new[] { "anti-D" }), false),
            ("Prenatal details", () => new PrenatalDialog("ACC-1", null), false),
            ("Clinical workup", () => new ClinicalWorkupDialog(iso.Db, new Specimen { AccessionNumber = "CW-1", Type = "serum", Mrn = "M-1" }, HemoIQ.Models.LabSettings.CreateDefault(), true), false),
            ("Grid review", () => new GridReviewDialog(iso.Db, "CW-1", HemoIQ.Models.LabSettings.CreateDefault(), true), false),
            ("Start training", () => new TrainingStartDialog(HemoIQ.Services.TrainingCaseLibrary.LoadEmbedded(), "trainee"), false),
            ("Competency results", () => new CompetencyResultsDialog(Array.Empty<CompetencyRecord>()), false),
            ("Proficiency testing", () => new ProficiencyDialog(iso.Db), false),
            ("Compare investigations", () => new CompareInvestigationsWindow(iso.Db, new Specimen { AccessionNumber = "CMP-1", Mrn = "M-1" }), false),
            ("Lab setup wizard", () => new LabSetupWizard(iso.Db, new HemoIQ.Services.SettingsProvider()), false),
            ("Sign in", () => new SignInDialog(iso.Db), false),
            ("Change password", () => new SignInDialog(iso.Db, SignInDialog.Mode.ChangePassword, "tester"), false),
            ("Users", () => new UsersDialog(iso.Db), false),
        };
        var tooTall = new List<string>();
        foreach (var (name, make, caps) in dialogs)
        {
            var height = NaturalHeight(make(), caps);
            var limit = caps ? Math.Max(300, SystemParameters.WorkArea.Height - 40) + 0.5 : SmallScreenWorkArea;
            if (height > limit) tooTall.Add($"{name}: {height:0} px (limit {limit:0})");
        }
        Assert.True(tooTall.Count == 0,
            "Dialogs taller than a 1366×768 screen hide their buttons. Scroll the fields and cap the window " +
            "(see SettingsDialog): " + string.Join("; ", tooTall));
    });
}
