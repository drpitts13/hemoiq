using HemoIQ.Resources;
using System.Collections.ObjectModel;
using System.Windows.Input;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    /// <summary>
    /// The Panels tab's Selected cell inventory: single cells and rare-cell vials with their profile, source, lot,
    /// expiry, vials, location and status. Every change goes through audited <see cref="DatabaseService"/> methods.
    /// </summary>
    public sealed class SelectedCellInventoryViewModel : BaseViewModel
    {
        private readonly DatabaseService _db;
        private readonly ISessionContext _session;
        private readonly Action<string> _status;
        private List<SelectedCellVial> _all = new();

        public ObservableCollection<SelectedCellVial> Items { get; } = new();

        /// <summary>Shows the add/edit form; returns the edited vial, or null when cancelled. Set by the view.</summary>
        public Func<SelectedCellVial, SelectedCellVial?>? EditVial { get; set; }

        /// <summary>Reports a refused change to the user. Set by the view; tests leave it unset.</summary>
        public Action<string>? ShowProblem { get; set; }

        public ICommand AddCommand { get; }
        public ICommand EditCommand { get; }
        public ICommand UseVialCommand { get; }
        public ICommand MarkUsedUpCommand { get; }
        public ICommand MarkExpiredCommand { get; }
        public ICommand ReactivateCommand { get; }

        public SelectedCellInventoryViewModel(DatabaseService db, ISessionContext session, Action<string> status)
        {
            _db = db;
            _session = session;
            _status = status;
            AddCommand = new RelayCommand(Add, () => _session.CanRecord);
            EditCommand = new RelayCommand(Edit, () => _session.CanRecord && Selected != null);
            UseVialCommand = new RelayCommand(() => UseVials(1), () => _session.CanRecord && Selected?.IsInStock == true);
            MarkUsedUpCommand = new RelayCommand(() => SetStatus(SelectedCellVial.UsedUp),
                () => _session.CanRecord && Selected != null && Selected.Status != SelectedCellVial.UsedUp);
            MarkExpiredCommand = new RelayCommand(() => SetStatus(SelectedCellVial.Expired),
                () => _session.CanRecord && Selected != null && Selected.Status != SelectedCellVial.Expired);
            ReactivateCommand = new RelayCommand(() => SetStatus(SelectedCellVial.Active),
                () => _session.CanRecord && Selected != null && Selected.Status != SelectedCellVial.Active);
        }

        private string _query = string.Empty;
        /// <summary>A profile ("Jk(a-b-) K-") or words to find in label, source, lot, location or notes.</summary>
        public string Query
        {
            get => _query;
            set { if (SetField(ref _query, value)) Apply(); }
        }

        private bool _inStockOnly;
        public bool InStockOnly
        {
            get => _inStockOnly;
            set { if (SetField(ref _inStockOnly, value)) Apply(); }
        }

        private SelectedCellVial? _selected;
        public SelectedCellVial? Selected
        {
            get => _selected;
            set { if (SetField(ref _selected, value)) CommandManager.InvalidateRequerySuggested(); }
        }

        private string _header = Strings.SelectedCellInventory_Msg_SelectedCellInventory;
        public string Header
        {
            get => _header;
            private set => SetField(ref _header, value);
        }

        public void Refresh()
        {
            _all = _db.GetSelectedCells();
            Apply();
        }

        private void Apply()
        {
            var keep = Selected?.Id;
            Items.Clear();
            foreach (var v in SelectedCellInventory.Search(_all, Query, InStockOnly)) Items.Add(v);
            Selected = Items.FirstOrDefault(v => v.Id == keep);
            var inStock = _all.Count(v => v.IsInStock);
            var (expired, expiring) = SelectedCellInventory.Expiry(_all, DateTime.Today, AppSettings.Current.ExpirationWarningDays);
            var alerts = expired.Count + expiring.Count;
            Header = Strings.Format(nameof(Strings.SelectedCellInventory_Msg_SelectedCellInventoryStock), inStock) + (alerts > 0 ? Strings.Format(nameof(Strings.SelectedCellInventory_Msg_ExpiredExpiring), expired.Count, expiring.Count) : "");
        }

        /// <summary>Adds the vial (validated and audited by the database). Returns false and reports why when refused.</summary>
        public bool Add(SelectedCellVial vial) => Try(() =>
        {
            _db.AddSelectedCell(vial);
            _status(Strings.Format(nameof(Strings.SelectedCellInventory_Msg_SelectedCellAddedInventory), vial.CellLabel));
        });

        public bool Save(SelectedCellVial vial) => Try(() =>
        {
            _db.UpdateSelectedCell(vial);
            _status(Strings.Format(nameof(Strings.SelectedCellInventory_Msg_SelectedCellSaved), vial.CellLabel));
        });

        /// <summary>Records vials of the selected cell used for testing.</summary>
        public bool UseVials(int count) => Selected is { } v && Try(() =>
        {
            var left = _db.UseSelectedCellVials(v.Id, count);
            _status(left == 0 ? Strings.Format(nameof(Strings.SelectedCellInventory_Msg_LastVialUsedMarkedUsedUp), v.CellLabel) : Strings.Format(nameof(Strings.SelectedCellInventory_Msg_VialSLeft), v.CellLabel, left));
        });

        public bool SetStatus(string status) => Selected is { } v && Try(() =>
        {
            _db.SetSelectedCellStatus(v.Id, status);
            _status($"{v.CellLabel} marked {status.Replace('_', ' ')}.");
        });

        private void Add()
        {
            var vial = EditVial?.Invoke(new SelectedCellVial { ExpirationDate = null });
            if (vial != null) Add(vial);
        }

        private void Edit()
        {
            if (Selected == null) return;
            var copy = _db.GetSelectedCell(Selected.Id);
            if (copy == null) return;
            var edited = EditVial?.Invoke(copy);
            if (edited != null) Save(edited);
        }

        private bool Try(Action change)
        {
            try
            {
                change();
                Refresh();
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
            {
                ShowProblem?.Invoke(ex.Message);
                _status(Strings.SelectedCellInventory_Msg_SelectedCellNotChanged + ex.Message);
                return false;
            }
        }
    }
}
