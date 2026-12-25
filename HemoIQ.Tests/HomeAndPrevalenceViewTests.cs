using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.ViewModels;
using HemoIQ.Views;
using HemoIQ.Views.Dialogs;

namespace HemoIQ.Tests;

/// <summary>
/// The Home view, the Analytics prevalence chart and table, and the report template dialog lay out
/// off-screen with a seeded database and no binding errors.
/// </summary>
[Collection("PersistentDatabase")]
public class HomeAndPrevalenceViewTests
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

    private sealed class BindingErrors : TraceListener
    {
        public List<string> Errors { get; } = new();
        public override void Write(string? message) { }
        public override void WriteLine(string? message)
        {
            if (message != null && message.Contains("HemoIQ", StringComparison.Ordinal))
                lock (Errors) Errors.Add(message);
        }
    }

    private static List<string> Show(FrameworkElement content, Action? exercise = null)
    {
        var listener = new BindingErrors();
        var source = PresentationTraceSources.DataBindingSource;
        var previous = source.Switch.Level;
        PresentationTraceSources.Refresh();
        source.Listeners.Add(listener);
        source.Switch.Level = SourceLevels.Error;
        Window? window = null;
        try
        {
            window = content as Window ?? new Window { Content = content, Width = 1300, Height = 900 };
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -10000;
            window.Top = -10000;
            window.ShowInTaskbar = false;
            window.ShowActivated = false;
            window.Show();
            Flush();
            exercise?.Invoke();
            Flush();
        }
        finally
        {
            window?.Close();
            source.Listeners.Remove(listener);
            source.Switch.Level = previous;
        }
        return listener.Errors;
    }

    private static void Flush() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static MainViewModel NewMain(IsolatedDatabase iso) =>
        new(iso.Db, iso.Analyzer, iso.Reports, AppSettings.Instance, iso.Session);

    [Fact]
    public void HomeView_ShowsTheDashboard_WithoutBindingErrors() => OnSta(() =>
    {
        using var iso = new IsolatedDatabase();
        iso.Db.AddSpecimen("HV-1", "serum", null);
        iso.Db.SetSpecimenFinalCall("HV-1", "anti-E", null, "DP");
        var main = NewMain(iso);
        try
        {
        main.SelectedTabIndex = MainTabs.Home;
        main.HomeVM.Refresh();

        Assert.Equal(LabSettings_WorklistCategoryCount(), main.HomeVM.Categories.Count);
        Assert.Equal(2, main.HomeVM.Periods.Count);
        Assert.Contains(main.HomeVM.RecentSpecimens, r => r.Accession == "HV-1");
        Assert.StartsWith("Home:", main.StatusText);

        var errors = Show(new HomeView { DataContext = main.HomeVM });
        Assert.True(errors.Count == 0, "Binding errors:\n" + string.Join("\n", errors));

        // A category card opens the Worklist with only that category shown.
        main.HomeVM.OpenCategoryCommand.Execute("Stale");
        Assert.Equal(MainTabs.Worklist, main.SelectedTabIndex);
        Assert.True(AppSettings.Current.IsWorklistCategoryIsolated("Stale"));

        main.HomeVM.OpenSpecimenCommand.Execute(main.HomeVM.RecentSpecimens[0]);
        Assert.Equal(MainTabs.Specimens, main.SelectedTabIndex);
        }
        finally
        {
            foreach (var c in HemoIQ.Models.LabSettings.WorklistCategories) AppSettings.Current.SetWorklistCategory(c, true);
            main.Dispose(); // detaches from the shared settings
        }
    });

    private static int LabSettings_WorklistCategoryCount() => HemoIQ.Models.LabSettings.WorklistCategories.Length;

    [Fact]
    public void AnalyticsView_PrevalenceChartAndTable_BindWithoutErrors() => OnSta(() =>
    {
        using var iso = new IsolatedDatabase();
        var at = DateTime.Today.AddDays(-3);
        foreach (var (accession, mrn, id) in new[] { ("AP-1", "M1", "anti-E"), ("AP-2", "M2", "anti-E; anti-K"), ("AP-3", "M1", "anti-E") })
        {
            iso.Db.AddSpecimen(accession, "serum", null);
            iso.Db.UpdateSpecimenMrn(accession, mrn);
            iso.Db.SetSpecimenFinalCall(accession, id, null, "DP", at);
        }
        var vm = new AnalyticsViewModel(iso.Db);
        Assert.Equal(new[] { "anti-E", "anti-K" }, vm.PrevalenceChoices.Select(c => c.Antibody));
        Assert.All(vm.PrevalenceChoices, c => Assert.True(c.IsSelected));
        Assert.Equal(2, vm.PrevalenceRows.Single(r => r.Antibody == "anti-E").Patients); // M1 counted once

        var errors = Show(new AnalyticsView { DataContext = vm }, () =>
        {
            vm.PrevalenceChoices.Single(c => c.Antibody == "anti-K").IsSelected = false;
            vm.PrevalenceShowPercent = true;
        });
        Assert.True(errors.Count == 0, "Binding errors:\n" + string.Join("\n", errors));
        Assert.Single(vm.PrevalenceRows);
        Assert.False(vm.PrevalenceShowCounts);

        // The selection survives a refresh while one of its antibodies is still present.
        vm.Refresh();
        Assert.Equal(new[] { "anti-E" }, vm.SelectedPrevalenceAntibodies);
        vm.SelectTopPrevalence();
        Assert.Equal(2, vm.SelectedPrevalenceAntibodies.Count);

        var path = Path.Combine(TestDataRoot.Path, $"prev_{Guid.NewGuid():N}.xlsx");
        vm.ExportPrevalence(path);
        var sheets = XlsxGridReader.ReadSheets(File.ReadAllBytes(path));
        Assert.Contains("anti-K", sheets[0].Rows[0]);
    });

    [Fact]
    public void ReportTemplateDialog_EditsAWorkingCopy_AndPreviewsTheOrder() => OnSta(() =>
    {
        var working = HemoIQ.Models.LabSettings.CreateDefault();
        var dialog = new ReportTemplateDialog(working, TestDataRoot.Path);
        var errors = Show(dialog, () =>
        {
            ((TextBox)dialog.FindName("FooterBox")).Text = "Dialog footer";
            dialog.MoveSection(Enum.GetValues<HemoIQ.Models.ReportSection>().Length - 1, -100); // out of range: ignored
            dialog.MoveSection(1, -1); // Specimen above Patient
        });
        Assert.True(errors.Count == 0, "Binding errors:\n" + string.Join("\n", errors));
        Assert.Equal("Dialog footer", dialog.Result.ReportFooter);
        Assert.StartsWith("Specimen,Patient", dialog.Result.ReportSections);
        Assert.Contains("Dialog footer", ((TextBox)dialog.FindName("PreviewBox")).Text);
        Assert.Equal(HemoIQ.Models.ReportTemplate.DefaultSectionsText, HemoIQ.Models.LabSettings.CreateDefault().ReportSections);
    });
}
