using HemoIQ.Resources;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services.Analysis;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>One row of the sandbox comparison table.</summary>
    public sealed class RuleSandboxRow
    {
        public string SpecimenId { get; init; } = string.Empty;
        public string CreatedDate { get; init; } = string.Empty;
        public string FinalId { get; init; } = string.Empty;
        public string CurrentSuspectedText { get; init; } = string.Empty;
        public string ProposedSuspectedText { get; init; } = string.Empty;
        public string RuledOutCounts { get; init; } = string.Empty;
        public string Agreement { get; init; } = string.Empty;
        public string Changes { get; init; } = string.Empty;

        public static RuleSandboxRow From(RuleSandboxCase c) => new()
        {
            SpecimenId = c.SpecimenId,
            CreatedDate = c.CreatedDate,
            FinalId = c.FinalId,
            CurrentSuspectedText = string.Join(", ", c.CurrentSuspected),
            ProposedSuspectedText = string.Join(", ", c.ProposedSuspected),
            RuledOutCounts = $"{c.CurrentRuledOut.Count} / {c.ProposedRuledOut.Count}",
            Agreement = $"{Yes(c.CurrentAgreesWithFinal)} / {Yes(c.ProposedAgreesWithFinal)}",
            Changes = (c.RulesOutFinalId ? Strings.RuleSandboxDialog_Msg_RULESOUTCONFIRMEDANTIBODY : "") + c.ChangeSummary,
        };

        private static string Yes(bool? v) => v switch { true => "Yes", false => "No", null => "-" };
    }

    /// <summary>
    /// Rules tab > Rule sandbox (Supervisor or Administrator): a proposed rule set run against past cases in
    /// memory, compared case by case with the current rules. Logic in <see cref="RuleSandbox"/>.
    /// </summary>
    public partial class RuleSandboxDialog : Window
    {
        private readonly DatabaseService _db;
        private readonly DialogBusy _busy;

        public ObservableCollection<Rule> ProposedRules { get; }

        public RuleSandboxDialog(DatabaseService db)
        {
            InitializeComponent();
            _db = db;
            _busy = new DialogBusy(this);
            ProposedRules = new ObservableCollection<Rule>(db.GetAllRules().Select(RuleSandbox.Copy));
            RulesGrid.ItemsSource = ProposedRules;
            FromDate.SelectedDate = DateTime.Today.AddDays(-90);
            ToDate.SelectedDate = DateTime.Today;
        }

        private async void RunClick(object sender, RoutedEventArgs e)
        {
            RulesGrid.CommitEdit();
            RulesGrid.CommitEdit();
            var rules = ProposedRules.Where(r => !string.IsNullOrWhiteSpace(r.Antibody)).ToList();
            string scope;
            System.Collections.Generic.List<string> ids;
            if (ListScope.IsChecked == true)
            {
                ids = AccessionBox.Text.Split(new[] { ',', ';', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Trim()).Distinct(StringComparer.Ordinal).ToList();
                scope = Strings.Format(nameof(Strings.RuleSandboxDialog_Msg_ListedSpecimenS), ids.Count);
            }
            else
            {
                var from = FromDate.SelectedDate ?? DateTime.Today.AddDays(-90);
                var to = ToDate.SelectedDate ?? DateTime.Today;
                ids = RuleSandbox.SpecimensInRange(_db, from, to);
                scope = Strings.Format(nameof(Strings.RuleSandboxDialog_Msg_SpecimensCreated), from, to);
            }
            try
            {
                var run = await _busy.RunAsync(Strings.RuleSandboxDialog_Msg_RunningSandbox, () => RuleSandbox.Run(_db, ids, rules, scope));
                ResultsGrid.ItemsSource = run.Cases.Select(RuleSandboxRow.From).ToList();
                SummaryText.Text = run.Summary;
            }
            catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException or InvalidOperationException)
            {
                MessageBox.Show(ex.Message, Strings.RuleSandboxDialog_Msg_RuleSandbox, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
