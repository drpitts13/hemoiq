using HemoIQ.Resources;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    /// <summary>
    /// The Reactions grid filter row: which cells are shown (antigen and zygosity) and in what order.
    /// Hidden cells are still saved and analyzed. Bound from ReactionsView as <c>Filter.*</c>.
    /// </summary>
    public sealed class AntigramFilterViewModel : BaseViewModel
    {
        private readonly ObservableCollection<ReactionRow> _rows;

        public AntigramFilterViewModel(ObservableCollection<ReactionRow> rows) => _rows = rows;

        /// <summary>The rows the grid shows, filtered and ordered.</summary>
        public ObservableCollection<ReactionRow> VisibleRows { get; } = new();

        private IReadOnlyList<string> _filterAntigenChoices = new[] { AntigramRowFilter.AllCells };
        public IReadOnlyList<string> FilterAntigenChoices
        {
            get => _filterAntigenChoices;
            private set => SetField(ref _filterAntigenChoices, value);
        }

        public IReadOnlyList<string> FilterZygosityChoices => AntigenConstants.PositiveZygosityOptions;
        public IReadOnlyList<string> FilterSortChoices => AntigramRowFilter.SortOptions;

        private string _filterAntigen = AntigramRowFilter.AllCells;
        public string FilterAntigen
        {
            get => _filterAntigen;
            set
            {
                if (SetField(ref _filterAntigen, value ?? AntigramRowFilter.AllCells))
                {
                    OnPropertyChanged(nameof(FilterAntigenIsSpecific));
                    Apply();
                }
            }
        }

        public bool FilterAntigenIsSpecific => AntigramRowFilter.IsSpecificAntigen(FilterAntigen);

        private string _filterZygosity = AntigenConstants.ZygosityBoth;
        public string FilterZygosity
        {
            get => _filterZygosity;
            set
            {
                if (SetField(ref _filterZygosity, value ?? AntigenConstants.ZygosityBoth))
                    Apply();
            }
        }

        private string _filterSort = AntigramRowFilter.SortCellNumber;
        public string FilterSort
        {
            get => _filterSort;
            set
            {
                if (SetField(ref _filterSort, value ?? AntigramRowFilter.SortCellNumber))
                    Apply();
            }
        }

        public string FilterExplanation { get; private set; } = Strings.AntigramFilter_Msg_ShowingAllCellsSortedCellNumber;

        /// <summary>
        /// The grid's antigen columns changed: offer those antigens in the filter, and drop a filter
        /// antigen that is no longer shown.
        /// </summary>
        public void SetAntigenOrder(IReadOnlyList<string> order)
        {
            FilterAntigenChoices = new[] { AntigramRowFilter.AllCells }.Concat(order).ToList();
            if (AntigramRowFilter.IsSpecificAntigen(FilterAntigen) && !order.Contains(FilterAntigen))
                FilterAntigen = AntigramRowFilter.AllCells;
            else
                Apply();
        }

        /// <summary>A grade changed: re-sort when the order depends on reactivity.</summary>
        public void OnGradeEdited()
        {
            if (FilterSort == AntigramRowFilter.SortReactiveFirst
                || FilterSort == AntigramRowFilter.SortAntigenFirst)
                Apply();
        }

        /// <summary>Rebuilds <see cref="VisibleRows"/> from all rows.</summary>
        public void Apply()
        {
            var source = _rows.Select(r => new AntigramFilterRow(r.CellNumber, r.AntigenValues, r.IsReactive)).ToList();
            var ordered = AntigramRowFilter.Apply(source, FilterAntigen, FilterZygosity, FilterSort);
            var byCell = _rows.ToDictionary(r => r.CellNumber, StringComparer.OrdinalIgnoreCase);
            VisibleRows.Clear();
            foreach (var item in ordered)
            {
                if (byCell.TryGetValue(item.CellNumber, out var row))
                    VisibleRows.Add(row);
            }
            FilterExplanation = AntigramRowFilter.Explain(ordered, _rows.Count, FilterAntigen, FilterZygosity, FilterSort);
            OnPropertyChanged(nameof(FilterExplanation));
        }
    }
}
