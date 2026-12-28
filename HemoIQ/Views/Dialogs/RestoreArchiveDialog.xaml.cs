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
                Title = "Open specimen archive",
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
                    ? "no specimens"
                    : $"created {_inspection.EarliestCreatedDate} to {_inspection.LatestCreatedDate}";
                SummaryText.Text =
                    $"{_inspection.SpecimenCount} specimen(s) ({range}), " +
                    $"{_inspection.PanelCount} panel(s), " +
                    $"{DatabaseCapacityStatus.FormatBytes(_inspection.FileBytes)}. " +
                    $"{_inspection.RestorableCount} can be restored; " +
                    $"{_inspection.AlreadyInLiveCount} already in the live database.";
            }
            catch (Exception ex)
            {
                _inspection = null;
                SpecimenGrid.ItemsSource = null;
                RestoreButton.IsEnabled = false;
                SummaryText.Text = "";
                PathBox.Text = path;
                MessageBox.Show(ex.Message, "Open Archive", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        // async void: a WPF event handler. The restore runs in the background.
        private async void RestoreClick(object sender, RoutedEventArgs e)
        {
            if (_busy.IsBusy || _inspection == null || _inspection.RestorableCount <= 0) return;

            var confirm = MessageBox.Show(
                $"Restore {_inspection.RestorableCount} specimen(s) from this archive into the live database?\n\n" +
                "Accessions that already exist will be skipped. Archives contain specimen records.",
                "Confirm restore",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            try
            {
                var path = _inspection.Path;
                var includeInventory = InventoryCheck.IsChecked == true;
                RestoreResult = await _busy.RunAsync("restoring...", () => _db.RunExclusive(() => _db.RestoreArchive(path, includeInventory)));
                DialogResult = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Restore failed:\n{ex.Message}",
                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
