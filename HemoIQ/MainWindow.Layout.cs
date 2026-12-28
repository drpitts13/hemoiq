using HemoIQ.Resources;
using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using HemoIQ.ViewModels;
using HemoIQ.Views;

namespace HemoIQ
{
    /// <summary>Per-user layout memory (round 2 #43) and the notifications centre (round 2 #42) of the main window.</summary>
    public partial class MainWindow
    {
        public const string MainTabKey = "MainWindow/tab";

        private LayoutMemory? _layoutMemory;

        /// <summary>The window's layout memory (for tests: what it tracks).</summary>
        public LayoutMemory? Layout => _layoutMemory;

        private Rect _defaultBounds;

        private void WireLayoutAndNotifications(MainViewModel vm)
        {
            _layoutMemory = new LayoutMemory(vm.UserLayout);
            vm.ResetLayoutCommand = new RelayCommand(ResetLayout);
            vm.ShowNotificationsCommand = new RelayCommand(() => vm.Notifications.IsOpen = !vm.Notifications.IsOpen);
            vm.ShowSetupWizardCommand = new RelayCommand(ShowSetupWizard, () => !_lock.IsLocked && !vm.IsTrainingMode);
            _defaultBounds = new Rect(double.NaN, double.NaN, Width, Height);
            RestoreWindowBounds();
        }

        /// <summary>Puts the window where this user left it, when that is still on a screen.</summary>
        private void RestoreWindowBounds()
        {
            var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            if (!LayoutMemory.TryParseBounds(ViewModel.UserLayout.Get(LayoutMemory.WindowKey), screen, out var bounds, out var maximized))
                return;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = bounds.Left;
            Top = bounds.Top;
            Width = bounds.Width;
            Height = bounds.Height;
            if (maximized) WindowState = WindowState.Maximized;
        }

        private void SaveLayout()
        {
            if (_layoutMemory == null) return;
            var layout = ViewModel.UserLayout;
            var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            if (!bounds.IsEmpty && bounds.Width > 0)
                layout.Set(LayoutMemory.WindowKey, LayoutMemory.FormatBounds(bounds, WindowState == WindowState.Maximized));
            layout.Set(MainTabKey, MainTabControl.SelectedIndex.ToString(CultureInfo.InvariantCulture));
            _layoutMemory.CaptureAll();
        }

        private void RestoreLastTab()
        {
            if (int.TryParse(ViewModel.UserLayout.Get(MainTabKey), NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) &&
                index >= 0 && index < MainTabControl.Items.Count)
                ViewModel.SelectedTabIndex = index;
        }

        private void OnMainTabChanged()
        {
            ViewModel.UserLayout.Set(MainTabKey, MainTabControl.SelectedIndex.ToString(CultureInfo.InvariantCulture));
            // After the tab's content is laid out, so its grids and splitters exist.
            Dispatcher.BeginInvoke(AttachLayout, DispatcherPriority.Loaded);
        }

        /// <summary>Tracks the grids, splitters and sub-tabs of the shown tab (restoring this user's layout the first time).</summary>
        private void AttachLayout()
        {
            if (_layoutMemory == null) return;
            if (MainTabControl.SelectedItem is TabItem { Content: FrameworkElement view })
                _layoutMemory.Attach(view, view.GetType().Name);
        }

        private void ResetLayout()
        {
            _layoutMemory?.ResetAll();
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
            Width = _defaultBounds.Width;
            Height = _defaultBounds.Height;
            var area = SystemParameters.WorkArea;
            Left = area.Left + Math.Max(0, (area.Width - Width) / 2);
            Top = area.Top + Math.Max(0, (area.Height - Height) / 2);
            ViewModel.SetStatus(Strings.Main_Msg_LayoutResetDefaults + ViewModel.UserLayout.Login + ".");
        }

        // ── First-run lab setup (round 2 #38) ─────────────────────────────────

        /// <summary>At start-up, on a database with no lab profile and no setup on record (never in a test host).</summary>
        private void OfferLabSetupIfNeeded()
        {
            if (_launch.IsUiTest) return; // UI automation (#44): no first-run prompts on the throwaway database
            if (!Services.LabSetup.ShouldOfferAtStartup(Application.Current is App, ViewModel.IsTrainingMode,
                    ViewModel.Database, ViewModel.Settings.Current))
                return;
            ShowSetupWizard();
        }

        private void ShowSetupWizard()
        {
            var wizard = new Views.Dialogs.LabSetupWizard(ViewModel.Database, ViewModel.Settings) { Owner = this };
            if (wizard.ShowDialog() != true) return;
            ViewModel.RefreshSession();
            ViewModel.SetStatus(wizard.Changed.Count == 0
                ? Strings.Main_Msg_LabSetupFinishedNoSettingChanged
                : Strings.Format(nameof(Strings.Main_Msg_LabSetupSavedSettingSRecorded), wizard.Changed.Count) +
                  (wizard.RegisteredAdministrator != null ? Strings.Format(nameof(Strings.Main_Msg_FirstAdministrator), wizard.RegisteredAdministrator) : "."));
        }

        // ── Notifications popup ───────────────────────────────────────────────

        private void NotificationsPopup_Opened(object? sender, System.EventArgs e)
        {
            ViewModel.Notifications.Rebuild();
            // Keyboard users land on the first button of the list.
            Dispatcher.BeginInvoke(() =>
            {
                if (NotificationsPopup.Child is FrameworkElement panel)
                    panel.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            }, DispatcherPriority.Input);
        }

        private void NotificationsPanel_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            ViewModel.Notifications.IsOpen = false;
            NotificationsButton.Focus();
            e.Handled = true;
        }
    }
}
