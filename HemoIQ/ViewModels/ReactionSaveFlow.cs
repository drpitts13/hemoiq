using HemoIQ.Resources;
using System;
using System.Linq;
using System.Windows;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    /// <summary>
    /// Saving the Reactions grid: the inactive and expired-lot checks, the reason for changing analyzed
    /// results, the database write, and Save &amp; Analyze.
    /// </summary>
    internal sealed class ReactionSaveFlow
    {
        private readonly ReactionsViewModel _vm;
        private readonly DatabaseService _db;
        private readonly AntibodyAnalyzer _analyzer;
        private readonly MainViewModel _main;

        public ReactionSaveFlow(ReactionsViewModel vm, DatabaseService db, AntibodyAnalyzer analyzer, MainViewModel main)
        {
            _vm = vm;
            _db = db;
            _analyzer = analyzer;
            _main = main;
        }

        /// <summary>Save button: saves and reports on the status line and the banner.</summary>
        public void SaveGradesOnly()
        {
            if (!TrySaveGrades(out var entered)) return;
            var msg = ReactionMessages.SavedGrades(entered, _vm.Rows.Count);
            _main.SetStatus(msg);
            _vm.SetSaveStatus(true, msg);
            _main.WorklistVM.Refresh();
        }

        /// <summary>Saves before leaving the grades (for example before analysis); reports on the banner only.</summary>
        public bool SaveUnsavedGrades()
        {
            if (!TrySaveGrades(out var entered)) return false;
            _vm.SetSaveStatus(true, ReactionMessages.SavedGrades(entered, _vm.Rows.Count));
            _main.WorklistVM.Refresh();
            return true;
        }

        public bool TrySaveGrades(out int entered)
        {
            entered = 0;
            var specimen = _vm.SelectedSpecimen;
            var run = _vm.SelectedRun;
            var panel = _vm.SelectedPanel;
            var rows = _vm.Rows;
            if (specimen == null || run == null) return false;

            if (specimen.IsActive == false || panel?.IsActive == false)
            {
                MessageBox.Show(ReactionMessages.InactiveItem(Strings.ReactionSaveFlow_Msg_Save, specimen.IsActive == false),
                    Strings.ReactionSaveFlow_Msg_InactiveItem, MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (panel?.IsExpired == true && rows.Any(r => r.HasEnteredGrade) &&
                MessageBox.Show(ReactionMessages.ExpiredPanelPrompt(panel.LotNumber, panel.ExpirationDate),
                    Strings.ReactionSaveFlow_Msg_ExpiredPanel, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            {
                var notSaved = Strings.ReactionSaveFlow_Msg_NotSavedPanelLotExpired;
                _main.SetStatus(notSaved);
                _vm.SetSaveStatus(false, notSaved);
                return false;
            }

            try
            {
                var inputs = rows.Select(r => new ReactionInput(r.CellNumber, r.IS, r.C37, r.AHG, r.CC, r.ExtraPhaseValues))
                    .ToList();
                string? reason = null;
                if (specimen.LastAnalyzedAt != null || _db.GetSpecimen(specimen.AccessionNumber)?.LastAnalyzedAt != null)
                {
                    var changes = _db.DescribeReactionChanges(run.RunId, inputs);
                    if (changes.Count > 0)
                    {
                        var dlg = new Views.Dialogs.ReasonDialog(ReactionMessages.ChangeReasonPrompt(changes))
                        {
                            Owner = Application.Current?.MainWindow,
                            Title = Strings.ReactionSaveFlow_Msg_ReasonChangingResults,
                        };
                        if (dlg.ShowDialog() != true)
                        {
                            const string cancelled = "Not saved: no reason was given for changing recorded results.";
                            _main.SetStatus(cancelled);
                            _vm.SetSaveStatus(false, cancelled);
                            return false;
                        }
                        reason = dlg.Reason;
                    }
                }
                _db.SaveReactions(run.RunId, inputs, reason, _vm.LoadedRunVersion);
                _vm.LoadedRunVersion = _db.GetPanelRun(run.RunId)?.RowVersion;
                entered = rows.Count(r => r.HasEnteredGrade);
                _vm.MarkGradesClean();
                _vm.Drafts.Delete();
                return true;
            }
            catch (ConcurrencyConflictException ex)
            {
                // Never overwrite: say what happened and show the grades as they are now.
                const string clash = "Not saved: these grades were changed at another workstation. The grid was reloaded.";
                MessageBox.Show(ex.Message, Strings.ReactionSaveFlow_Msg_ChangedAnotherWorkstation, MessageBoxButton.OK, MessageBoxImage.Warning);
                _vm.LoadReactions();
                _main.SetStatus(clash);
                _vm.SetSaveStatus(false, clash);
                return false;
            }
            catch (Exception ex)
            {
                var msg = Strings.Format(nameof(Strings.ReactionSaveFlow_Msg_SaveFailed), ex.Message);
                _main.SetStatus(msg);
                _vm.SetSaveStatus(false, msg);
                return false;
            }
        }

        /// <summary>
        /// Save &amp; Analyze: saves on the UI thread (it may ask for a reason), then runs the analysis on a
        /// background thread while the screen and status bar show the work.
        /// </summary>
        public async Task SaveAndAnalyzeAsync()
        {
            if (_vm.IsBusy || !TrySaveGrades(out _)) return;

            try
            {
                const string running = "Reactions saved. Running analysis...";
                _main.SetStatus(running);
                var accession = _vm.SelectedSpecimen!.AccessionNumber;
                AnalysisResult result;
                using (_vm.BeginBusy(running))
                using (_main.BeginBusy(running))
                    result = await Task.Run(() => AnalyzerCalls.Analyze(_analyzer, accession));
                _vm.RefreshRuledOutAntigens();
                var msg = Strings.Format(nameof(Strings.ReactionSaveFlow_Msg_AnalysisCompleteSuspected), result.Suspected.Count) +
                          Strings.Format(nameof(Strings.ReactionSaveFlow_Msg_RuledOut), result.RuledOut.Count);
                _main.SetStatus(msg);
                _main.SpecimensVM.Refresh();
                await _main.WorklistVM.RefreshAsync();
                _vm.Compare.Rebuild();
                _vm.SetSaveStatus(true, msg);
            }
            catch (Exception ex)
            {
                var msg = Strings.Format(nameof(Strings.ReactionSaveFlow_Msg_SaveAnalyzeFailed), ex.Message);
                _main.SetStatus(msg);
                _vm.SetSaveStatus(false, msg);
            }
        }
    }
}
