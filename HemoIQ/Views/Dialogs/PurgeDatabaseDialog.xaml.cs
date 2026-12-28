using HemoIQ.Resources;
using System;
using System.Windows;
using System.Windows.Controls;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;
using Microsoft.Win32;

namespace HemoIQ.Views.Dialogs
{
    public partial class PurgeDatabaseDialog : Window
    {
        private readonly DatabaseService _db;
        private readonly DialogBusy _busy;

        public int DeletedCount { get; private set; }
        public string? ArchivePath { get; private set; }
        public string SizeAfterDisplay { get; private set; } = "";

        public PurgeDatabaseDialog(DatabaseService db)
        {
            _db = db;
            InitializeComponent();
            _busy = new DialogBusy(this);
            BeforeDatePicker.SelectedDate = DateTime.Today.AddYears(-1);
            RefreshCapacity();
            UpdatePreview();
        }

        private DatabaseCapacityStatus CurrentCapacity()
        {
            var maxBytes = DatabaseCapacityStatus.BytesFromMb(AppSettings.Current.MaxDatabaseSizeMb);
            return _db.GetCapacityStatus(maxBytes);
        }

        private void RefreshCapacity()
        {
            var cap = CurrentCapacity();
            CapacityText.Text =
                Strings.Format(nameof(Strings.PurgeDatabaseDialog_Msg_DatabaseSizeFull), DatabaseCapacityStatus.FormatBytes(cap.FileBytes), DatabaseCapacityStatus.FormatBytes(cap.MaxBytes), cap.PercentUsed);
        }

        private bool TryGetCutoff(out string cutoff, out string? error)
        {
            cutoff = "";
            error = null;
            if (KeepDaysRadio.IsChecked == true)
            {
                if (!int.TryParse(KeepDaysBox.Text.Trim(), out var days) || days < 1 || days > 3650)
                {
                    error = Strings.PurgeDatabaseDialog_Msg_DaysKeepMustBetween13650;
                    return false;
                }
                cutoff = DatabaseService.CutoffForKeepDays(days);
                return true;
            }

            if (BeforeDatePicker.SelectedDate is not DateTime date)
            {
                error = Strings.PurgeDatabaseDialog_Msg_ChooseCutoffDate;
                return false;
            }
            cutoff = date.ToString("yyyy-MM-dd");
            return true;
        }

        private void CutoffChanged(object sender, RoutedEventArgs e) => UpdatePreview();

        private void CutoffTextChanged(object sender, TextChangedEventArgs e) => UpdatePreview();

        private void CutoffDateChanged(object sender, SelectionChangedEventArgs e) => UpdatePreview();

        private void KeepDaysBox_GotFocus(object sender, RoutedEventArgs e) =>
            KeepDaysRadio.IsChecked = true;

        private void BeforeDatePicker_GotFocus(object sender, RoutedEventArgs e) =>
            BeforeDateRadio.IsChecked = true;

        private void UpdatePreview()
        {
            if (PreviewText == null) return;
            if (!TryGetCutoff(out var cutoff, out var error))
            {
                PreviewText.Text = error ?? "";
                return;
            }

            var count = _db.CountSpecimensCreatedBefore(cutoff);
            PreviewText.Text = count == 0
                ? Strings.Format(nameof(Strings.PurgeDatabaseDialog_Msg_NoSpecimensWereCreatedBefore), cutoff)
                : Strings.Format(nameof(Strings.PurgeDatabaseDialog_Msg_WillPermanentlyDeleteSpecimenSCreated), count, cutoff);
        }

        // async void: a WPF event handler. The purge (and archive) runs in the background.
        private async void PurgeClick(object sender, RoutedEventArgs e)
        {
            if (_busy.IsBusy) return;
            if (!TryGetCutoff(out var cutoff, out var error))
            {
                MessageBox.Show(error, Strings.PurgeDatabaseDialog_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var count = _db.CountSpecimensCreatedBefore(cutoff);
            if (count == 0)
            {
                MessageBox.Show(Strings.PurgeDatabaseDialog_Msg_NoSpecimensMatchCutoff,
                    Strings.PurgeDatabaseDialog_Msg_PurgeDatabase, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string? archivePath = null;
            if (ArchiveCheck.IsChecked == true)
            {
                var save = new SaveFileDialog
                {
                    Title = Strings.PurgeDatabaseDialog_Msg_SavePurgedDataArchive,
                    Filter = "SQLite Database|*.db",
                    DefaultExt = "db",
                    FileName = $"hemoiq_archive_{DateTime.Today:yyyyMMdd}.db"
                };
                if (save.ShowDialog(this) != true)
                    return;
                archivePath = save.FileName;
            }

            var confirm = MessageBox.Show(
                Strings.Format(nameof(Strings.PurgeDatabaseDialog_Msg_PermanentlyDeleteSpecimenSCreatedBefore), count, cutoff) +
                (archivePath != null
                    ? Strings.PurgeDatabaseDialog_Msg_ArchivePurgedDataWillCreatedFirst
                    : Strings.PurgeDatabaseDialog_Msg_CannotUndoneNoArchiveWillCreated),
                Strings.PurgeDatabaseDialog_Msg_ConfirmPurge,
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes)
                return;

            var includeInventory = InventoryCheck.IsChecked == true;
            try
            {
                var result = await _busy.RunAsync(archivePath != null ? Strings.PurgeDatabaseDialog_Msg_ArchivingPurging : Strings.PurgeDatabaseDialog_Msg_Purging,
                    // Exclusive: the archive ATTACH, delete and VACUUM must not interleave with other work.
                    () => _db.RunExclusive(() => _db.PurgeSpecimensCreatedBefore(cutoff, archivePath, includeInventory)));
                DeletedCount = result.SpecimensDeleted;
                ArchivePath = result.ArchivePath;
                SizeAfterDisplay = DatabaseCapacityStatus.FormatBytes(result.FileSizeBytesAfter);
                DialogResult = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(Strings.Format(nameof(Strings.PurgeDatabaseDialog_Msg_PurgeFailed), ex.Message),
                    Strings.PurgeDatabaseDialog_Msg_Error, MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
