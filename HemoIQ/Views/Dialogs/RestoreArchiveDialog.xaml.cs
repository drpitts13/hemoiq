using HemoIQ.Resources;
using System;
using System.Windows;
using HemoIQ.Data;
using HemoIQ.Models;
using Microsoft.Win32;

namespace HemoIQ.Views.Dialogs
{
    public partial class RestoreArchiveDialog : Window
    {
        private readonly DatabaseService _db;
        private ArchiveInspection? _inspection;
        private readonly DialogBusy _busy;

        public RestoreResult? RestoreResult { get; private set; }

        public RestoreArchiveDialog(DatabaseService db, string? initialPath = null)
        {
            _db = db;
            InitializeComponent();
            _busy = new DialogBusy(this);
            if (!string.IsNullOrWhiteSpace(initialPath))
                LoadArchive(initialPath);
        }

        private void BrowseClick(object sender, RoutedEventArgs e)
        {
            var open = new OpenFileDialog
            {
                Title = Strings.RestoreArchiveDialog_Msg_OpenSpecimenArchive,
                Filter = "SQLite Database|*.db|All Files|*.*",
                DefaultExt = "db"
            };
            if (open.ShowDialog(this) != true) return;
            LoadArchive(open.FileName);
        }

        private void LoadArchive(string path)
        {
            try
            {
                _inspection = _db.InspectArchive(path);
                PathBox.Text = _inspection.Path;
                SpecimenGrid.ItemsSource = _inspection.Specimens;
                RestoreButton.IsEnabled = _inspection.RestorableCount > 0;

                var range = _inspection.SpecimenCount == 0
                    ? Strings.RestoreArchiveDialog_Msg_NoSpecimens
                    : Strings.Format(nameof(Strings.RestoreArchiveDialog_Msg_Created), _inspection.EarliestCreatedDate, _inspection.LatestCreatedDate);
                SummaryText.Text =
                    Strings.Format(nameof(Strings.RestoreArchiveDialog_Msg_SpecimenSPanelSCanRestored), _inspection.SpecimenCount, range, _inspection.PanelCount, DatabaseCapacityStatus.FormatBytes(_inspection.FileBytes), _inspection.RestorableCount, _inspection.AlreadyInLiveCount);
            }
            catch (Exception ex)
            {
                _inspection = null;
                SpecimenGrid.ItemsSource = null;
                RestoreButton.IsEnabled = false;
                SummaryText.Text = "";
                PathBox.Text = path;
                MessageBox.Show(ex.Message, Strings.RestoreArchiveDialog_Msg_OpenArchive, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        // async void: a WPF event handler. The restore runs in the background.
        private async void RestoreClick(object sender, RoutedEventArgs e)
        {
            if (_busy.IsBusy || _inspection == null || _inspection.RestorableCount <= 0) return;

            var confirm = MessageBox.Show(
                Strings.Format(nameof(Strings.RestoreArchiveDialog_Msg_RestoreSpecimenSArchiveIntoLive), _inspection.RestorableCount),
                Strings.RestoreArchiveDialog_Msg_ConfirmRestore,
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            try
            {
                var path = _inspection.Path;
                var includeInventory = InventoryCheck.IsChecked == true;
                RestoreResult = await _busy.RunAsync(Strings.RestoreArchiveDialog_Msg_Restoring, () => _db.RunExclusive(() => _db.RestoreArchive(path, includeInventory)));
                DialogResult = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(Strings.Format(nameof(Strings.RestoreArchiveDialog_Msg_RestoreFailed), ex.Message),
                    Strings.RestoreArchiveDialog_Msg_Error, MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
