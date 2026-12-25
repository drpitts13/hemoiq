using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    /// <summary>
    /// "Compare" on the Reactions tab: another run's recorded grades beside the grades on the grid.
    /// Bound from ReactionsView as <c>Compare.*</c>.
    /// </summary>
    public sealed class RunCompareViewModel : BaseViewModel
    {
        private readonly DatabaseService _db;
        private readonly ObservableCollection<ReactionRow> _rows;
        private readonly ObservableCollection<PanelRun> _runs;
        private readonly Func<PanelRun?> _selectedRun;

        public RunCompareViewModel(DatabaseService db, ObservableCollection<ReactionRow> rows,
            ObservableCollection<PanelRun> runs, Func<PanelRun?> selectedRun)
        {
            _db = db;
            _rows = rows;
            _runs = runs;
            _selectedRun = selectedRun;
        }

        public ObservableCollection<CompareReactionRow> CompareRows { get; } = new();
        public ObservableCollection<PanelRun> CompareRunChoices { get; } = new();
        public IReadOnlyList<string> CompareExtraPhases { get; private set; } = Array.Empty<string>();

        private bool _compareMode;
        public bool CompareMode
        {
            get => _compareMode;
            set
            {
                if (SetField(ref _compareMode, value))
                {
                    OnPropertyChanged(nameof(ComparePanelVisibility));
                    RefreshChoices();
                    Rebuild();
                }
            }
        }

        public Visibility ComparePanelVisibility =>
            CompareMode ? Visibility.Visible : Visibility.Collapsed;

        private PanelRun? _compareRun;
        public PanelRun? CompareRun
        {
            get => _compareRun;
            set
            {
                if (SetField(ref _compareRun, value))
                    Rebuild();
            }
        }

        /// <summary>Empties the compare grid.</summary>
        public void Reset()
        {
            CompareRows.Clear();
            if (CompareExtraPhases.Count == 0) return;
            CompareExtraPhases = Array.Empty<string>();
            OnPropertyChanged(nameof(CompareExtraPhases));
        }

        /// <summary>The runs that can be compared: every run of the panel except the one on the grid.</summary>
        public void RefreshChoices()
        {
            var keep = CompareRun?.RunId;
            var selected = _selectedRun();
            CompareRunChoices.Clear();
            foreach (var r in _runs)
            {
                if (selected != null && r.RunId == selected.RunId) continue;
                CompareRunChoices.Add(r);
            }
            CompareRun = CompareRunChoices.FirstOrDefault(r => r.RunId == keep)
                ?? CompareRunChoices.FirstOrDefault();
        }

        /// <summary>Pairs each grid row with the compared run's recorded grades for the same cell.</summary>
        public void Rebuild()
        {
            Reset();
            var selected = _selectedRun();
            if (!CompareMode || selected == null || CompareRun == null || _rows.Count == 0)
                return;

            var other = _db.GetReactions(CompareRun.RunId).ToDictionary(r => r.CellNumber);
            var extras = ExtraPhaseParser.Parse(AppSettings.Current.ExtraPhases);
            foreach (var row in _rows)
            {
                other.TryGetValue(row.CellNumber, out var rxn);
                CompareRows.Add(CompareReactionRow.Build(
                    row.CellNumber,
                    row.IS, row.C37, row.AHG, row.CC,
                    rxn?.IS ?? "NT", rxn?.C37 ?? "NT", rxn?.AHG ?? "NT", rxn?.CC ?? "NT",
                    row.ExtraPhaseValues,
                    rxn?.ExtraPhases,
                    extras,
                    selected.DisplayLabel,
                    CompareRun.DisplayLabel));
            }
            CompareExtraPhases = CompareRows
                .SelectMany(r => r.ExtraPhaseNames)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            OnPropertyChanged(nameof(CompareExtraPhases));
        }
    }
}
