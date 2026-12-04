using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    public class PanelsViewModel : BaseViewModel
    {
        private readonly DatabaseService _db;
        private readonly MainViewModel _main;

        public ObservableCollection<Panel> Panels { get; } = new();
        public ObservableCollection<PanelCellRow> CellRows { get; } = new();
        public ObservableCollection<string> ExtraAntigens { get; } = new();
        public ObservableCollection<string> AntigenDisplayOrder { get; } = new();

        private int _antigenColumnsRevision;
        public int AntigenColumnsRevision
        {
            get => _antigenColumnsRevision;
            private set => SetField(ref _antigenColumnsRevision, value);
        }

        private Panel? _selectedPanel;
        public Panel? SelectedPanel
        {
            get => _selectedPanel;
            set
            {
                if (IsEditingAntigens && !ReferenceEquals(_selectedPanel, value))
                {
                    _main.SetStatus("Save or Cancel antigen edits before selecting another panel.");
                    OnPropertyChanged(nameof(SelectedPanel));
                    return;
                }
                var previous = _selectedPanel?.PanelId;
                if (!SetField(ref _selectedPanel, value)) return;
                if (!_applyingFocusedCell)
                {
                    _focusCellNumber = null;
                    _focusAntigen = null;
                    _focusAntigens = null;
                }
                LoadCells();
                if (_main.SelectedTabIndex == 2 && previous != _selectedPanel?.PanelId)
                    AnnounceStatus();
            }
        }

        private bool _showInactive = false;
        public bool ShowInactive
        {
            get => _showInactive;
            set
            {
                if (IsEditingAntigens) { OnPropertyChanged(nameof(ShowInactive)); return; }
                if (SetField(ref _showInactive, value)) ApplyFilter();
            }
        }

        private string _listFilter = string.Empty;
        public string ListFilter
        {
            get => _listFilter;
            set
            {
                if (IsEditingAntigens) { OnPropertyChanged(nameof(ListFilter)); return; }
                if (SetField(ref _listFilter, value)) ApplyFilter();
            }
        }

        private bool _isEditingAntigens;
        public bool IsEditingAntigens
        {
            get => _isEditingAntigens;
            private set
            {
                if (SetField(ref _isEditingAntigens, value))
                {
                    OnPropertyChanged(nameof(GridAntigens));
                    OnPropertyChanged(nameof(PanelColumnNote));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        /// <summary>
        /// Columns drawn on the antigen grid. While browsing, an antigen that is
        /// NT on every cell is omitted. Edit mode shows the full order so those
        /// cells can be typed.
        /// </summary>
        public IReadOnlyList<string> GridAntigens
        {
            get
            {
                var browsing = AntigensForGrid(AntigenDisplayOrder, CellRows, IsEditingAntigens);
                if (IsEditingAntigens) return browsing;
                return PlaceSearchAntigensFirst(browsing, _focusAntigens);
            }
        }

        public string PanelColumnNote
        {
            get
            {
                if (IsEditingAntigens || _selectedPanel == null || CellRows.Count == 0)
                    return "";
                var hidden = AntigenDisplayOrder.Count - GridAntigens.Count;
                if (hidden <= 0) return "";
                return hidden == AntigenDisplayOrder.Count
                    ? "Every antigen is NT, so those columns are hidden. Press Edit to type them."
                    : "Columns that are NT on every cell are hidden. Press Edit to type them.";
            }
        }

        public static IReadOnlyList<string> AntigensForGrid(
            IReadOnlyList<string> order,
            IReadOnlyList<PanelCellRow> rows,
            bool showUntypedColumns)
        {
            if (showUntypedColumns || rows.Count == 0)
                return order.ToList();
            var cells = new List<PanelCell>(rows.Count);
            foreach (var row in rows)
                cells.Add(row.Cell);
            return PanelCell.AntigensTypedOnAnyCell(order, cells);
        }

        /// <summary>
        /// Several search antigens lead the browsing grid so the earlier
        /// one stays beside the later one. One antigen, or an antigen the
        /// panel is not showing, keeps the panel order.
        /// </summary>
        public static IReadOnlyList<string> PlaceSearchAntigensFirst(
            IReadOnlyList<string> browsing,
            IReadOnlyList<string>? searchAntigens)
        {
            if (searchAntigens == null || searchAntigens.Count < 2)
                return browsing;

            var leading = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var antigen in searchAntigens)
            {
                if (string.IsNullOrWhiteSpace(antigen) || !seen.Add(antigen)) continue;
                if (browsing.Contains(antigen))
                    leading.Add(antigen);
            }
            if (leading.Count < 2)
                return browsing;

            var leadingSet = new HashSet<string>(leading, StringComparer.Ordinal);
            return leading.Concat(browsing.Where(a => !leadingSet.Contains(a))).ToList();
        }

        public ICommand AddCommand { get; }
        public ICommand EditCommand { get; }
        public ICommand EditDetailsCommand { get; }
        public ICommand DeleteCommand { get; }
        public ICommand CopyCommand { get; }
        public ICommand ImportCsvCommand { get; }
        public ICommand DownloadVendorCommand { get; }
        public ICommand ExportCsvCommand { get; }
        public ICommand PrintAntigramCommand { get; }
        public ICommand AddExtraAntigenCommand { get; }
        public ICommand RemoveExtraAntigenCommand { get; }
        public ICommand SaveCellsCommand { get; }
        public ICommand CancelEditCommand { get; }
        public ICommand RefreshCommand { get; }
        public ICommand ActivateCommand { get; }
        public ICommand ViewArtifactCommand { get; }
        public ICommand CompareCommand { get; }

        public PanelsViewModel(DatabaseService db, MainViewModel main)
        {
            _db = db;
            _main = main;
            AddCommand = new RelayCommand(AddPanel, () => SessionAccess.CanRecord && (!IsEditingAntigens));
            EditCommand = new RelayCommand(BeginEditAntigens, () => SessionAccess.CanRecord && (SelectedPanel != null && !IsEditingAntigens));
            EditDetailsCommand = new RelayCommand(EditPanel, () => SessionAccess.CanRecord && (SelectedPanel != null && !IsEditingAntigens));
            DeleteCommand = new RelayCommand(DeletePanel, () => SessionAccess.CanRecord && (SelectedPanel != null && !IsEditingAntigens));
            CopyCommand = new RelayCommand(CopyPanel, () => SessionAccess.CanRecord && (SelectedPanel != null && !IsEditingAntigens));
            ImportCsvCommand = new RelayCommand(ImportCsv, () => SessionAccess.CanRecord && (!IsEditingAntigens));
            DownloadVendorCommand = new RelayCommand(DownloadFromVendor, () => SessionAccess.CanRecord && (!IsEditingAntigens));
            ExportCsvCommand = new RelayCommand(ExportCsv, () => SelectedPanel != null && !IsEditingAntigens);
            PrintAntigramCommand = new RelayCommand(PrintAntigram, () => SelectedPanel != null && !IsEditingAntigens);
            AddExtraAntigenCommand = new RelayCommand(AddExtraAntigen, () => SessionAccess.CanRecord && (SelectedPanel != null && !IsEditingAntigens));
            RemoveExtraAntigenCommand = new RelayCommand(RemoveExtraAntigen, () => SessionAccess.CanRecord && (SelectedPanel != null && !IsEditingAntigens && ExtraAntigens.Count > 0));
            SaveCellsCommand = new RelayCommand(SaveAllCells, () => IsEditingAntigens);
            CancelEditCommand = new RelayCommand(CancelEdit, () => IsEditingAntigens);
            RefreshCommand = new RelayCommand(Refresh);
            ActivateCommand = new RelayCommand(ActivatePanel,
                () => SessionAccess.CanRecord && (SelectedPanel != null && !SelectedPanel.IsActive && !IsEditingAntigens));
            ViewArtifactCommand = new RelayCommand(ViewArtifact,
                () => SelectedPanel != null && SelectedPanel.HasImportArtifact && !IsEditingAntigens);
            CompareCommand = new RelayCommand(ComparePanels,
                () => SelectedPanel != null && !IsEditingAntigens);
            Refresh();
        }

        private List<Panel> _allPanels = new();

        public void Refresh()
        {
            var sid = SelectedPanel?.PanelId;
            _allPanels = _db.GetAllPanels();
            foreach (var p in _allPanels)
            {
                var summary = PanelIntegrityCheck.Summarize(_db.GetPanelCells(p.PanelId));
                p.TypingDisplay = summary.Display;
                p.TypingHasIssues = summary.HasIssues;
            }
            ApplyFilter(sid);
        }

        public void AnnounceStatus() =>
            _main.SetStatus(ScreenStatus.Panels(
                Panels.Count, SelectedPanel?.Name, SelectedPanel?.LotNumber, FocusCellNumber));

        private bool _applyingFocusedCell;
        private string? _focusCellNumber;
        private string? _focusAntigen;
        private IReadOnlyList<string>? _focusAntigens;
        public string? FocusCellNumber => _focusCellNumber;

        /// <summary>
        /// Antigen the search was filtering on. The grid scrolls this column
        /// into view when a result opens. Empty when the panel was not opened
        /// from a search.
        /// </summary>
        public string? FocusAntigen => _focusAntigen;

        /// <summary>
        /// Antigens the search was filtering on, in criteria order. When
        /// there are several, the antigen grid shows them first and keeps
        /// them on screen with the cell when the grid is scrolled. Empty
        /// when the panel was not opened from a search.
        /// </summary>
        public IReadOnlyList<string>? FocusAntigens => _focusAntigens;

        public void SelectPanel(
            int panelId,
            string? cellNumber = null,
            string? antigen = null,
            IReadOnlyList<string>? searchAntigens = null)
        {
            if (IsEditingAntigens && _selectedPanel?.PanelId != panelId)
            {
                _main.SetStatus("Save or Cancel antigen edits before selecting another panel.");
                return;
            }

            // A lot registered on another workstation after this list loaded is found by reloading once (not while
            // editing, which a reload would disturb).
            if (!IsEditingAntigens && !_allPanels.Any(p => p.PanelId == panelId))
                Refresh();

            _applyingFocusedCell = true;
            _focusCellNumber = string.IsNullOrWhiteSpace(cellNumber) ? null : cellNumber.Trim();
            _focusAntigen = string.IsNullOrWhiteSpace(antigen) ? null : antigen.Trim();
            _focusAntigens = searchAntigens == null
                ? null
                : searchAntigens.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim()).ToList();
            var samePanel = _selectedPanel?.PanelId == panelId;
            try
            {
                var match = _allPanels.FirstOrDefault(p => p.PanelId == panelId);
                if (match != null && !IsEditingAntigens)
                {
                    if (!_showInactive && !match.IsActive)
                    {
                        _showInactive = true;
                        OnPropertyChanged(nameof(ShowInactive));
                    }
                    if (!match.MatchesFilter(_listFilter))
                    {
                        _listFilter = string.Empty;
                        OnPropertyChanged(nameof(ListFilter));
                    }
                    ApplyFilter(panelId);
                }
                SelectedPanel = Panels.FirstOrDefault(p => p.PanelId == panelId) ?? SelectedPanel;
            }
            finally
            {
                _applyingFocusedCell = false;
            }

            if (samePanel)
            {
                OnPropertyChanged(nameof(GridAntigens));
                AntigenColumnsRevision++;
            }

            MarkSearchFocus();
            OnPropertyChanged(nameof(FocusCellNumber));
            OnPropertyChanged(nameof(FocusAntigen));
            ListReveal++;
            if (_main.SelectedTabIndex == 2 && _focusCellNumber != null)
                AnnounceStatus();
        }

        private int _listReveal;

        /// <summary>
        /// Bumps when a search result opens a lot, including the same lot
        /// again, so the panel list brings that row into view.
        /// </summary>
        public int ListReveal
        {
            get => _listReveal;
            private set => SetField(ref _listReveal, value);
        }

        private void ApplyFilter(int? preferredId = null)
        {
            if (IsEditingAntigens) return;
            preferredId ??= SelectedPanel?.PanelId;
            Panels.Clear();
            foreach (var p in _allPanels)
            {
                if (!_showInactive && !p.IsActive) continue;
                if (!p.MatchesFilter(_listFilter)) continue;
                Panels.Add(p);
            }
            SelectedPanel = Panels.FirstOrDefault(p => p.PanelId == preferredId)
                ?? Panels.FirstOrDefault();
        }

        private void LoadCells()
        {
            CellRows.Clear();
            ExtraAntigens.Clear();
            AntigenDisplayOrder.Clear();
            if (_selectedPanel == null)
            {
                AntigenColumnsRevision++;
                return;
            }
            foreach (var ag in _db.GetPanelExtraAntigens(_selectedPanel.PanelId))
                ExtraAntigens.Add(ag);
            foreach (var ag in _db.GetPanelDisplayAntigens(_selectedPanel.PanelId))
                AntigenDisplayOrder.Add(ag);
            foreach (var c in _db.GetPanelCells(_selectedPanel.PanelId))
                CellRows.Add(new PanelCellRow(c));
            OnPropertyChanged(nameof(GridAntigens));
            OnPropertyChanged(nameof(PanelColumnNote));
            AntigenColumnsRevision++;
            CommandManager.InvalidateRequerySuggested();
            MarkSearchFocus();
        }

        private void MarkSearchFocus()
        {
            foreach (var row in CellRows)
                row.IsSearchFocus = _focusCellNumber != null
                    && string.Equals(row.CellNumber, _focusCellNumber, StringComparison.Ordinal);
        }

        /// <summary>
        /// Updates the in-memory column order from a header drag. Does not persist
        /// until Save, and does not rebuild the grid.
        /// </summary>
        public void ReplaceAntigenDisplayOrder(IReadOnlyList<string> order)
        {
            if (!IsEditingAntigens) return;
            AntigenDisplayOrder.Clear();
            foreach (var ag in order)
            {
                if (AntigenConstants.IsKnown(ag))
                    AntigenDisplayOrder.Add(ag);
            }
        }

        /// <summary>
        /// After any panel CRUD, refresh this tab and all other tabs that hold a panel list.
        /// </summary>
        private void NotifyPanelsChanged()
        {
            Refresh();
            _main.ReactionsVM.RefreshSpecimens();
            _main.ReportsVM.Refresh();
            _main.WorklistVM.Refresh();
        }

        private void AddPanel()
        {
            var dlg = new Views.Dialogs.PanelDialog();
            if (dlg.ShowDialog() != true) return;
            if (!ConfirmLotNotDuplicate(dlg.Vendor, dlg.LotNumber, null)) return;
            var id = _db.AddPanel(dlg.PanelName, dlg.LotNumber, dlg.Vendor,
                dlg.NumCells, dlg.ExpirationDate, dlg.IncludeAc, dlg.StartCell, dlg.ItemIsActive,
                dlg.CatalogNumber, dlg.ProductLine, dlg.EnzymeTreated);
            _main.SetStatus($"Panel '{dlg.PanelName}' created (cells {dlg.StartCell}–{dlg.StartCell + dlg.NumCells - 1}).");
            NotifyPanelsChanged();
            SelectedPanel = Panels.FirstOrDefault(p => p.PanelId == id);
        }

        /// <summary>
        /// Warns before saving a lot number another stored panel already uses. The user may
        /// continue (for example, a deliberate re-entry); the Worklist keeps flagging it.
        /// </summary>
        private bool ConfirmLotNotDuplicate(string? vendor, string? lot, int? panelId)
        {
            var dupes = PanelIntegrityCheck.DuplicatesOf(_db.GetAllPanels(), vendor, lot, panelId);
            if (dupes.Count == 0) return true;
            return OverrideConfirm.Ask(
                $"Lot {lot?.Trim()} is already stored: {PanelIntegrityCheck.DescribeDuplicates(dupes)}.\n\n" +
                "Two panels with the same lot can lead to results being recorded against the wrong copy. Save anyway?",
                "Duplicate lot");
        }

        private void EditPanel()
        {
            if (SelectedPanel == null) return;
            var dlg = new Views.Dialogs.PanelDialog(SelectedPanel);
            if (dlg.ShowDialog() != true) return;
            if (!ConfirmLotNotDuplicate(dlg.Vendor, dlg.LotNumber, SelectedPanel.PanelId)) return;
            var panelId = SelectedPanel.PanelId;
            // Ticking Active on an inactive lot goes through Activate (antigram review prompt, coverage check
            // against the prior lot, activate_panel audit) instead of switching it on with the other details.
            var activationRequested = Services.PanelEditActivation.NeedsActivationReview(SelectedPanel.IsActive, dlg.ItemIsActive);
            try
            {
                _db.UpdatePanel(panelId, dlg.PanelName, dlg.LotNumber,
                    dlg.Vendor, dlg.NumCells, dlg.ExpirationDate, dlg.IncludeAc, dlg.StartCell,
                    Services.PanelEditActivation.ActiveToSave(SelectedPanel.IsActive, dlg.ItemIsActive),
                    dlg.CatalogNumber, dlg.ProductLine, dlg.EnzymeTreated, SelectedPanel.SpecialNotes);
            }
            catch (System.InvalidOperationException ex)
            {
                MessageBox.Show(ex.Message, "Edit panel", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _main.SetStatus($"Panel '{dlg.PanelName}' updated.");
            NotifyPanelsChanged();
            if (!activationRequested) return;
            SelectedPanel = Panels.FirstOrDefault(p => p.PanelId == panelId)
                            ?? _allPanels.FirstOrDefault(p => p.PanelId == panelId);
            if (SelectedPanel != null) ActivatePanel();
            if (_db.GetPanel(panelId) is { IsActive: false })
                _main.SetStatus($"Panel '{dlg.PanelName}' updated; it stays inactive until you activate it.");
        }

        private void DeletePanel()
        {
            if (SelectedPanel == null) return;
            if (!DestructiveConfirm.Ask($"Delete panel '{SelectedPanel.Name}'?", "Confirm")) return;
            try
            {
                _db.DeletePanel(SelectedPanel.PanelId);
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(ex.Message, "Panel not deleted", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _main.SetStatus("Panel deleted.");
            NotifyPanelsChanged();
        }

        private void ActivatePanel()
        {
            if (SelectedPanel == null || SelectedPanel.IsActive) return;
            var hash = string.IsNullOrWhiteSpace(SelectedPanel.SourceSha256)
                ? "no source hash"
                : SelectedPanel.SourceSha256;
            var coverage = Services.PanelActivationCoverage.Check(_db, SelectedPanel);
            var expiry = Services.PanelEditActivation.ExpiryWarning(SelectedPanel.ExpirationDate, System.DateTime.Today);
            if (MessageBox.Show(
                    $"Activate '{SelectedPanel.Name}' (lot {SelectedPanel.LotNumber ?? "—"}) for analysis?\n\n" +
                    $"Source SHA-256: {hash}\n\n" +
                    (expiry == null ? "" : expiry + "\n\n") +
                    (coverage == null ? "" : "ANTIGEN COVERAGE: " + coverage.Message + "\n\n") +
                    "Activate only after reviewing the antigram. This is decision support, not a diagnosis.",
                    "Activate imported panel",
                    MessageBoxButton.YesNo, coverage == null && expiry == null ? MessageBoxImage.Question : MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            _db.SetPanelActive(SelectedPanel.PanelId, true, coverage);
            _main.SetStatus($"Activated panel '{SelectedPanel.Name}'." +
                            (coverage == null ? "" : $" Coverage gaps against {coverage.PriorLabel} were recorded in the audit log."));
            NotifyPanelsChanged();
        }

        /// <summary>True to go ahead: the lot is not expired, or the user confirmed activating it anyway.</summary>
        internal static bool ConfirmExpiredActivation(string? expirationDate)
        {
            var expiry = Services.PanelEditActivation.ExpiryWarning(expirationDate, System.DateTime.Today);
            return expiry == null || OverrideConfirm.Ask(expiry + "\n\nActivate it anyway? No keeps it inactive.",
                "Activate expired lot");
        }

        private void ComparePanels()
        {
            if (SelectedPanel == null) return;
            var others = _db.GetAllPanels()
                .Where(p => p.PanelId != SelectedPanel.PanelId)
                .OrderBy(p => p.Name)
                .ThenBy(p => p.LotNumber)
                .ToList();
            if (others.Count == 0)
            {
                MessageBox.Show("Store another panel to compare antigen typings.",
                    "Compare panels", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var prior = _db.FindPriorVendorPanel(SelectedPanel.Vendor, SelectedPanel.ProductLine,
                SelectedPanel.LotNumber);
            var dlg = new Views.Dialogs.PanelCompareDialog(_db, SelectedPanel, others, prior?.PanelId)
            {
                Owner = Application.Current?.MainWindow
            };
            dlg.ShowDialog();
            _main.SetStatus($"Compared '{SelectedPanel.Name}' with another stored panel.");
        }

        private void ViewArtifact()
        {
            if (SelectedPanel == null) return;
            var inspection = ImportArtifactInspector.Inspect(SelectedPanel);
            var dlg = new Views.Dialogs.ArtifactViewerDialog(inspection)
            {
                Owner = Application.Current?.MainWindow
            };
            dlg.ShowDialog();
            _main.SetStatus(inspection.Explanation);
        }

        private void CopyPanel()
        {
            if (SelectedPanel == null) return;
            // Pre-populate from source so the user sees the original settings
            var dlg = new Views.Dialogs.PanelDialog(new Panel
            {
                Name = SelectedPanel.Name + " (copy)",
                LotNumber = SelectedPanel.LotNumber,
                Vendor = SelectedPanel.Vendor,
                NumCells = SelectedPanel.NumCells,
                StartCell = SelectedPanel.StartCell,
                IncludeAc = SelectedPanel.IncludeAc,
                CatalogNumber = SelectedPanel.CatalogNumber,
                ProductLine = SelectedPanel.ProductLine,
                EnzymeTreated = SelectedPanel.EnzymeTreated,
                // A copy carries another lot's antigram; it starts inactive like an import.
                IsActive = false,
            });
            dlg.Title = "Copy Panel — Edit Details";
            if (dlg.ShowDialog() != true) return;
            // Every source cell is copied in order, renumbered from the new Start cell; the counts must match.
            var sourceCount = _db.GetPanelCells(SelectedPanel.PanelId).Count(c => c.CellNumber != "AC");
            if (sourceCount != dlg.NumCells)
            {
                MessageBox.Show(Data.DatabaseService.CopyCellCountMismatch(sourceCount, dlg.NumCells),
                    "Panel not copied", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!ConfirmLotNotDuplicate(dlg.Vendor, dlg.LotNumber, null)) return;
            // AddPanel creates placeholder cells; CopyPanelCells then replaces them with the real data.
            var sourceId = SelectedPanel.PanelId;
            var newId = _db.RunInTransaction(() =>
            {
                // Saved inactive whatever the Active box says; activation goes through the Activate review below.
                var id = _db.AddPanel(dlg.PanelName, dlg.LotNumber, dlg.Vendor,
                    dlg.NumCells, dlg.ExpirationDate, dlg.IncludeAc, dlg.StartCell,
                    Services.PanelEditActivation.ActiveToSave(storedActive: false, dlg.ItemIsActive),
                    dlg.CatalogNumber, dlg.ProductLine, dlg.EnzymeTreated);
                _db.CopyPanelCells(sourceId, id);
                return id;
            });
            _main.SetStatus($"Panel copied as '{dlg.PanelName}' (inactive). Check the copied antigram against the new lot's sheet, then Activate.");
            ShowInactive = true;
            NotifyPanelsChanged();
            SelectedPanel = Panels.FirstOrDefault(p => p.PanelId == newId)
                            ?? _allPanels.FirstOrDefault(p => p.PanelId == newId);
            if (SelectedPanel != null && Services.PanelEditActivation.NeedsActivationReview(false, dlg.ItemIsActive))
                ActivatePanel();
        }

        private void DownloadFromVendor()
        {
            var dlg = new Views.Dialogs.DownloadFromVendorDialog(_db)
            {
                Owner = Application.Current?.MainWindow
            };
            if (dlg.ShowDialog() != true || dlg.ImportedPanelId is not int id) return;
            ShowInactive = true;
            NotifyPanelsChanged();
            SelectedPanel = Panels.FirstOrDefault(p => p.PanelId == id)
                            ?? _allPanels.FirstOrDefault(p => p.PanelId == id);
            var stored = _db.GetPanel(id);
            _main.SetStatus(stored is { IsActive: true }
                ? $"Imported and activated vendor panel '{dlg.ImportedPanelName}'."
                : $"Imported vendor panel '{dlg.ImportedPanelName}' (inactive — review before use).");
        }

        private void ImportCsv()
        {
            var open = new OpenFileDialog
            {
                Filter = "Panel files|*.csv;*.json;*.xml;*.xlsx|CSV|*.csv|JSON|*.json|XML|*.xml|Excel|*.xlsx|All Files|*.*",
                Title = "Import panel"
            };
            if (open.ShowDialog() != true) return;

            var imported = PanelCsvService.Import(open.FileName);
            if (!imported.Success)
            {
                MessageBox.Show(
                    "Could not import panel:\n" + string.Join("\n", imported.Errors.Take(12)),
                    "Import", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var includeAc = imported.Cells.Any(c =>
                string.Equals(c.CellNumber, "AC", System.StringComparison.OrdinalIgnoreCase));
            var numCells = imported.Cells.Count(c =>
                !string.Equals(c.CellNumber, "AC", System.StringComparison.OrdinalIgnoreCase));
            int startCell = 1;
            foreach (var c in imported.Cells)
            {
                if (int.TryParse(c.CellNumber, out var n)) { startCell = n; break; }
            }

            var dlg = new Views.Dialogs.PanelDialog(new Panel
            {
                Name = System.IO.Path.GetFileNameWithoutExtension(open.FileName),
                NumCells = numCells,
                StartCell = startCell,
                IncludeAc = includeAc,
                IsActive = false,
            });
            dlg.Title = "Import Panel — Details";
            if (dlg.ShowDialog() != true) return;

            PanelImportOutcome outcome;
            try
            {
                outcome = new LabPanelImportService(_db).Import(imported, new LabPanelImportRequest
                {
                    Name = dlg.PanelName,
                    LotNumber = dlg.LotNumber,
                    Vendor = dlg.Vendor,
                    ExpirationDate = dlg.ExpirationDate,
                    CatalogNumber = dlg.CatalogNumber,
                    ProductLine = dlg.ProductLine,
                    EnzymeTreated = dlg.EnzymeTreated,
                    IncludeAc = dlg.IncludeAc,
                    NumCells = dlg.NumCells,
                    StartCell = dlg.StartCell,
                });
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(ex.Message, "Import", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var reviewDlg = new Views.Dialogs.ImportReviewDialog(outcome.Review)
            {
                Owner = Application.Current?.MainWindow
            };
            if (reviewDlg.ShowDialog() == true && reviewDlg.ActivateRequested
                && ConfirmExpiredActivation(_db.GetPanel(outcome.PanelId)?.ExpirationDate))
                _db.SetPanelActive(outcome.PanelId, true, Services.PanelActivationCoverage.Check(_db, _db.GetPanel(outcome.PanelId)!));

            ShowInactive = true;
            NotifyPanelsChanged();
            SelectedPanel = Panels.FirstOrDefault(p => p.PanelId == outcome.PanelId)
                            ?? _allPanels.FirstOrDefault(p => p.PanelId == outcome.PanelId);
            var stored = _db.GetPanel(outcome.PanelId);
            _main.SetStatus(stored is { IsActive: true }
                ? $"Imported and activated panel '{dlg.PanelName}'."
                : $"Imported panel '{dlg.PanelName}' (inactive — review before use).");
        }

        private void ExportCsv()
        {
            if (SelectedPanel == null) return;
            var save = new SaveFileDialog
            {
                Filter = "CSV Files|*.csv",
                DefaultExt = "csv",
                FileName = ExportFileName.ForPanel(SelectedPanel, "", "csv")
            };
            if (save.ShowDialog() != true) return;
            try
            {
                PanelCsvService.Export(
                    _db.GetPanelCells(SelectedPanel.PanelId),
                    save.FileName,
                    _db.GetPanelAntigenOrder(SelectedPanel.PanelId));
            }
            catch (System.Exception ex) when (ex is System.IO.IOException or System.UnauthorizedAccessException)
            {
                MessageBox.Show($"The panel was not exported: {ex.Message}", "Export",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _main.SetStatus($"Panel CSV exported: {save.FileName}");
            MessageBox.Show("Panel CSV exported.", "Export", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void PrintAntigram()
        {
            if (SelectedPanel == null) return;
            var save = new SaveFileDialog
            {
                Filter = "PDF Files|*.pdf",
                DefaultExt = "pdf",
                FileName = ExportFileName.ForPanel(SelectedPanel, "antigram", "pdf")
            };
            if (save.ShowDialog() != true) return;
            try
            {
                new ReportService(_db).ExportToPdf(ReportType.PanelAntigram, save.FileName,
                    panelId: SelectedPanel.PanelId);
                _main.SetStatus($"Antigram PDF saved: {save.FileName}");
                MessageBox.Show("Antigram PDF saved.", "Print antigram",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (System.Exception ex)
            {
                MessageBox.Show($"Could not save antigram:\n{ex.Message}", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void AddExtraAntigen()
        {
            if (SelectedPanel == null) return;
            var already = new HashSet<string>(ExtraAntigens);
            var available = AntigenConstants.WarehouseCatalog
                .Where(d => !already.Contains(d.Name))
                .ToList();
            if (available.Count == 0)
            {
                MessageBox.Show("All warehouse antigens are already on this panel.", "Add antigen",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dlg = new Views.Dialogs.SelectWarehouseAntigenDialog(
                available,
                "Add antigen",
                "Select non-standard antigens to add to this panel. Type +/− on each cell after adding.");
            if (dlg.ShowDialog() != true) return;

            foreach (var ag in dlg.SelectedAntigens)
                _db.AddPanelExtraAntigen(SelectedPanel.PanelId, ag);
            LoadCells();
            _main.SetStatus($"Added {string.Join(", ", dlg.SelectedAntigens)} to '{SelectedPanel.Name}'.");
        }

        private void RemoveExtraAntigen()
        {
            if (SelectedPanel == null || ExtraAntigens.Count == 0) return;
            var assigned = AntigenConstants.WarehouseCatalog
                .Where(d => ExtraAntigens.Contains(d.Name))
                .ToList();
            var dlg = new Views.Dialogs.SelectWarehouseAntigenDialog(
                assigned,
                "Remove antigen",
                "Remove extra antigens from this panel. Typed values for those columns will be deleted.");
            if (dlg.ShowDialog() != true) return;
            if (!DestructiveConfirm.Ask(
                    $"Remove {string.Join(", ", dlg.SelectedAntigens)} from '{SelectedPanel.Name}'?", "Confirm"))
                return;

            try
            {
                foreach (var ag in dlg.SelectedAntigens)
                    _db.RemovePanelExtraAntigen(SelectedPanel.PanelId, ag);
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(ex.Message, "Antigen not removed", MessageBoxButton.OK, MessageBoxImage.Warning);
                LoadCells();
                return;
            }
            LoadCells();
            _main.SetStatus($"Removed extra antigen(s) from '{SelectedPanel.Name}'.");
        }

        private void BeginEditAntigens()
        {
            if (SelectedPanel == null) return;
            IsEditingAntigens = true;
            _main.SetStatus($"Editing antigens for '{SelectedPanel.Name}'. Save or Cancel when done.");
        }

        public void SaveAllCells()
        {
            if (SelectedPanel == null || !IsEditingAntigens) return;
            var cells = CellRows.Select(r => r.Cell).ToList();
            var changes = _db.DescribePanelCellChanges(SelectedPanel.PanelId, cells);
            string? reason = null;
            var usage = _db.GetPanelUsage(SelectedPanel.PanelId);
            if (changes.Count > 0 && usage.ProtectsHistory)
            {
                var dlg = new Views.Dialogs.ReasonDialog(
                    $"This lot holds test history ({usage.Describe()}). Changing its typing changes the evidence " +
                    "behind those results the next time they are analyzed or printed.\n\n" +
                    string.Join("\n", changes.Take(12)) + (changes.Count > 12 ? $"\n… and {changes.Count - 12} more" : "") +
                    "\n\nEnter the reason (for example, the vendor's corrected antigram).")
                {
                    Owner = Application.Current?.MainWindow,
                    Title = "Reason for changing panel typing",
                };
                if (dlg.ShowDialog() != true)
                {
                    _main.SetStatus("Typing not saved: no reason was given. Keep editing or Cancel.");
                    return;
                }
                reason = dlg.Reason;
            }
            var reanalyze = changes.Any(DatabaseService.ChangesAnalysisInput)
                ? _db.OpenInvestigationsOnPanel(SelectedPanel.PanelId)
                : new List<string>();
            try
            {
                _db.SavePanelCellEdits(SelectedPanel.PanelId, cells, reason);
            }
            catch (System.Exception ex)
            {
                MessageBox.Show($"Typing was not saved.\n\n{ex.Message}", "Panel not saved",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _db.SetPanelAntigenOrder(SelectedPanel.PanelId, AntigenDisplayOrder.ToList());
            IsEditingAntigens = false;
            NotifyPanelsChanged();
            _main.SetStatus(changes.Count == 0
                ? $"Panel '{SelectedPanel.Name}': no typing changes."
                : $"Panel '{SelectedPanel.Name}': {changes.Count} typing change(s) saved and audited." +
                  (reanalyze.Count == 0 ? "" :
                      $" Analysis is now out of date for {reanalyze.Count} open investigation(s): {string.Join(", ", reanalyze.Take(5))}" +
                      (reanalyze.Count > 5 ? ", …" : "") + ". Run analysis again before confirming."));
        }

        /// <summary>
        /// Edit mode: types every NT cell of one antigen column as negative, skipping the
        /// autocontrol. Nothing is stored until Save, which audits each change.
        /// </summary>
        public int FillColumnNegative(string antigen)
        {
            if (!IsEditingAntigens) return 0;
            var filled = PanelCellRow.FillNotTestedNegative(CellRows, antigen);
            _main.SetStatus(filled == 0
                ? $"{antigen}: no NT cells to fill."
                : $"{antigen}: {filled} NT cell(s) set to negative. Save to keep them.");
            return filled;
        }

        private void CancelEdit()
        {
            IsEditingAntigens = false;
            LoadCells();
            _main.SetStatus("Antigen edits cancelled.");
        }
    }

    /// <summary>
    /// Wraps a PanelCell for DataGrid editing; exposes each antigen as a named property.
    /// </summary>
    public class PanelCellRow : BaseViewModel
    {
        public PanelCell Cell { get; }
        public string CellNumber => Cell.CellNumber;

        private bool _isSearchFocus;
        public bool IsSearchFocus
        {
            get => _isSearchFocus;
            set => SetField(ref _isSearchFocus, value);
        }

        public PanelCellRow(PanelCell cell) => Cell = cell;

        public IReadOnlyDictionary<string, string> AntigenValues => Cell.Antigens;

        public string GetAntigen(string ag) => GetEditorValue(ag);

        public string GetEditorValue(string ag) =>
            Cell.GetTypedValue(ag) ?? AntigenConstants.AntigenNotTested;

        public void SetAntigen(string ag, string val)
        {
            Cell.SetAntigen(ag, val);
            OnPropertyChanged(ag);
            OnPropertyChanged($"AntigenValues[{ag}]");
        }

        /// <summary>Sets NT cells of one antigen to negative, skipping the autocontrol. Returns the count.</summary>
        public static int FillNotTestedNegative(IEnumerable<PanelCellRow> rows, string antigen)
        {
            var filled = 0;
            foreach (var row in rows)
            {
                if (string.Equals(row.CellNumber, "AC", System.StringComparison.OrdinalIgnoreCase)) continue;
                if (row.GetEditorValue(antigen) != AntigenConstants.AntigenNotTested) continue;
                row.SetAntigen(antigen, "-");
                filled++;
            }
            return filled;
        }

        public void ToggleAntigen(string ag) =>
            SetAntigen(ag, AntigenConstants.NextEditorAntigenValue(GetEditorValue(ag), ag));

        // Individual antigen properties for DataGrid column bindings
        public string D { get => GetEditorValue("D"); set { SetAntigen("D", value); } }
        public string C { get => GetEditorValue("C"); set { SetAntigen("C", value); } }
        public string c { get => GetEditorValue("c"); set { SetAntigen("c", value); } }
        public string E { get => GetEditorValue("E"); set { SetAntigen("E", value); } }
        public string e { get => GetEditorValue("e"); set { SetAntigen("e", value); } }
        public string f { get => GetEditorValue("f"); set { SetAntigen("f", value); } }
        public string Cw { get => GetEditorValue("Cw"); set { SetAntigen("Cw", value); } }
        public string V { get => GetEditorValue("V"); set { SetAntigen("V", value); } }
        public string K { get => GetEditorValue("K"); set { SetAntigen("K", value); } }
        public string k { get => GetEditorValue("k"); set { SetAntigen("k", value); } }
        public string Kpa { get => GetEditorValue("Kpa"); set { SetAntigen("Kpa", value); } }
        public string Kpb { get => GetEditorValue("Kpb"); set { SetAntigen("Kpb", value); } }
        public string Jsa { get => GetEditorValue("Jsa"); set { SetAntigen("Jsa", value); } }
        public string Jsb { get => GetEditorValue("Jsb"); set { SetAntigen("Jsb", value); } }
        public string Jka { get => GetEditorValue("Jka"); set { SetAntigen("Jka", value); } }
        public string Jkb { get => GetEditorValue("Jkb"); set { SetAntigen("Jkb", value); } }
        public string Fya { get => GetEditorValue("Fya"); set { SetAntigen("Fya", value); } }
        public string Fyb { get => GetEditorValue("Fyb"); set { SetAntigen("Fyb", value); } }
        public string Lea { get => GetEditorValue("Lea"); set { SetAntigen("Lea", value); } }
        public string Leb { get => GetEditorValue("Leb"); set { SetAntigen("Leb", value); } }
        public string M { get => GetEditorValue("M"); set { SetAntigen("M", value); } }
        public string N { get => GetEditorValue("N"); set { SetAntigen("N", value); } }
        public string S { get => GetEditorValue("S"); set { SetAntigen("S", value); } }
        public string s { get => GetEditorValue("s"); set { SetAntigen("s", value); } }
        public string Lua { get => GetEditorValue("Lua"); set { SetAntigen("Lua", value); } }
        public string Lub { get => GetEditorValue("Lub"); set { SetAntigen("Lub", value); } }
        public string Xga { get => GetEditorValue("Xga"); set { SetAntigen("Xga", value); } }
        public string P1 { get => GetEditorValue("P1"); set { SetAntigen("P1", value); } }
    }
}
