using HemoIQ.Resources;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    public class RulesViewModel : BaseViewModel
    {
        private readonly DatabaseService _db;
        private readonly MainViewModel _main;

        public ObservableCollection<Rule> Rules { get; } = new();

        private Rule? _selectedRule;
        public Rule? SelectedRule
        {
            get => _selectedRule;
            set
            {
                var previous = _selectedRule?.RuleId;
                if (!SetField(ref _selectedRule, value)) return;
                if (_main.SelectedTabIndex == 8 && previous != _selectedRule?.RuleId)
                    AnnounceStatus();
            }
        }

        public ICommand AddCommand { get; }
        public ICommand EditCommand { get; }
        public ICommand DeleteCommand { get; }
        public ICommand RefreshCommand { get; }
        public ICommand ExportCommand { get; }
        public ICommand ImportCommand { get; }
        /// <summary>Opens the rule sandbox (Supervisor or Administrator): proposed rules run against past cases, nothing saved.</summary>
        public ICommand SandboxCommand { get; }

        /// <summary>Who is using the application; change commands are disabled while it may not record.</summary>
        private readonly ISessionContext _session;

        /// <param name="session">The session; the database's session when null.</param>
        public RulesViewModel(DatabaseService db, MainViewModel main, ISessionContext? session = null)
        {
            _db = db;
            _session = session ?? db.Session;
            _main = main;
            AddCommand = new RelayCommand(AddRule, () => _session.CanRecord);
            EditCommand = new RelayCommand(EditRule, () => _session.CanRecord && (SelectedRule != null));
            DeleteCommand = new RelayCommand(DeleteRule, () => _session.CanRecord && (SelectedRule != null));
            RefreshCommand = new RelayCommand(Refresh);
            ExportCommand = new RelayCommand(ExportRules, () => Rules.Count > 0);
            ImportCommand = new RelayCommand(ImportRules, () => _session.CanRecord);
            SandboxCommand = new RelayCommand(OpenSandbox);
            Refresh();
        }

        public void AnnounceStatus() =>
            _main.SetStatus(ScreenStatus.Rules(Rules.Count, SelectedRule?.Name));

        public void Refresh()
        {
            var sid = SelectedRule?.RuleId;
            Rules.Clear();
            foreach (var r in _db.GetAllRules()) Rules.Add(r);
            SelectedRule = Rules.FirstOrDefault(r => r.RuleId == sid) ?? Rules.FirstOrDefault();
        }

        private void OpenSandbox()
        {
            if (!CanConfigure()) return;
            new Views.Dialogs.RuleSandboxDialog(_db) { Owner = Application.Current?.MainWindow }.ShowDialog();
        }

        /// <summary>Rules change rule-outs, so they need the supervisor or administrator role once users are registered.</summary>
        private bool CanConfigure()
        {
            try
            {
                AccessControl.Demand(_db, Permission.ConfigureRules);
                return true;
            }
            catch (System.UnauthorizedAccessException ex)
            {
                MessageBox.Show(ex.Message, Strings.Rules_Msg_Rules, MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }

        private const string StaleNote = " Open investigations analyzed before this change are listed on the Worklist as Stale analysis.";

        private void AddRule()
        {
            if (!CanConfigure()) return;
            var dlg = new Views.Dialogs.RuleDialog();
            if (dlg.ShowDialog() != true) return;
            int id;
            try
            {
                id = _db.AddRule(dlg.RuleName, dlg.Description, dlg.Antibody,
                    dlg.ExceptionAntigen, dlg.HeterozygousOk, dlg.MinRuleoutCount,
                    dlg.SeparationExempt, dlg.SeparationExemptFrom);
            }
            catch (System.ArgumentException ex)
            {
                MessageBox.Show(ex.Message, Strings.Rules_Msg_RuleNotAdded, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _main.WorklistVM.Refresh();
            Refresh();
            SelectedRule = Rules.FirstOrDefault(r => r.RuleId == id);
            _main.SetStatus(Strings.Format(nameof(Strings.Rules_Msg_RuleAdded), dlg.RuleName) + StaleNote);
        }

        private void EditRule()
        {
            if (SelectedRule == null || !CanConfigure()) return;
            // The rule as it is now; its row version is checked again on save (#22).
            var current = _db.GetRule(SelectedRule.RuleId) ?? SelectedRule;
            var dlg = new Views.Dialogs.RuleDialog(current);
            if (dlg.ShowDialog() != true) return;
            try
            {
                _db.UpdateRule(current.RuleId, dlg.RuleName, dlg.Description, dlg.Antibody,
                    dlg.ExceptionAntigen, dlg.HeterozygousOk, dlg.MinRuleoutCount,
                    dlg.SeparationExempt, dlg.SeparationExemptFrom, current.RowVersion);
            }
            catch (Data.ConcurrencyConflictException ex)
            {
                MessageBox.Show(ex.Message, Strings.Rules_Msg_ChangedAnotherWorkstation, MessageBoxButton.OK, MessageBoxImage.Warning);
                Refresh();
                return;
            }
            catch (System.ArgumentException ex)
            {
                MessageBox.Show(ex.Message, Strings.Rules_Msg_RuleNotSaved, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _main.WorklistVM.Refresh();
            Refresh();
            _main.SetStatus(Strings.Format(nameof(Strings.Rules_Msg_RuleUpdated), dlg.RuleName) + StaleNote);
        }

        private void DeleteRule()
        {
            if (SelectedRule == null || !CanConfigure()) return;
            if (MessageBox.Show(Strings.Format(nameof(Strings.Rules_Msg_DeleteRule), SelectedRule.Name),
                Strings.Rules_Msg_Confirm, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            try
            {
                _db.DeleteRule(SelectedRule.RuleId, SelectedRule.RowVersion);
            }
            catch (Data.ConcurrencyConflictException ex)
            {
                MessageBox.Show(ex.Message, Strings.Rules_Msg_ChangedAnotherWorkstation, MessageBoxButton.OK, MessageBoxImage.Warning);
                Refresh();
                return;
            }
            _main.WorklistVM.Refresh();
            Refresh();
            _main.SetStatus(Strings.Rules_Msg_RuleDeletedItsSettingsKeptAudit + StaleNote);
        }

        private void ExportRules()
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = Strings.Rules_Msg_ExportRules,
                Filter = "HemoIQ rules (*.json)|*.json",
                FileName = $"hemoiq-rules-{System.DateTime.Now:yyyyMMdd}.json",
            };
            if (dlg.ShowDialog() != true) return;
            System.IO.File.WriteAllText(dlg.FileName, RuleTransfer.Export(_db.GetAllRules(), System.DateTime.Now));
            _main.SetStatus(Strings.Format(nameof(Strings.Rules_Msg_RuleSExported), Rules.Count, System.IO.Path.GetFileName(dlg.FileName)));
        }

        private void ImportRules()
        {
            if (!CanConfigure()) return;
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = Strings.Rules_Msg_ImportRules, Filter = "HemoIQ rules (*.json)|*.json" };
            if (dlg.ShowDialog() != true) return;
            System.Collections.Generic.List<RuleImportLine> preview;
            try
            {
                preview = RuleTransfer.Preview(System.IO.File.ReadAllText(dlg.FileName), _db.GetAllRules(), _db.GetKnownAntigens());
            }
            catch (System.Exception ex) when (ex is System.ArgumentException or System.IO.IOException)
            {
                MessageBox.Show(ex.Message, Strings.Rules_Msg_RulesNotImported, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var summary = RuleTransfer.Summarize(preview);
            if (!preview.Any(l => l.Action is RuleImportAction.Add or RuleImportAction.Update))
            {
                MessageBox.Show(Strings.Rules_Msg_NothingImport + summary,Strings.Rules_Msg_ImportRules, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show(summary + Strings.Rules_Msg_RefusedEntriesSkippedRulesNotFile,
                    Strings.Rules_Msg_ImportRules, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            try
            {
                var (added, updated) = RuleTransfer.Apply(_db, preview);
                _main.SetStatus(Strings.Format(nameof(Strings.Rules_Msg_RulesImportedAddedUpdated), added, updated) + StaleNote);
            }
            catch (System.Exception ex) when (ex is System.ArgumentException or System.UnauthorizedAccessException)
            {
                MessageBox.Show(Strings.Rules_Msg_NoRulesWereChanged + ex.Message,Strings.Rules_Msg_RulesNotImported, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _main.WorklistVM.Refresh();
            Refresh();
        }
    }
}
