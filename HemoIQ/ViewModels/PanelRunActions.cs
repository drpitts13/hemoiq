using HemoIQ.Resources;
using System;
using System.Linq;
using System.Windows;
using HemoIQ.Data;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    /// <summary>
    /// The Reactions tab's run and deletion commands: + Run, Delete Run and Clear. A deletion after
    /// analysis asks for a reason, which the audit log keeps with the deleted grades.
    /// </summary>
    internal sealed class PanelRunActions
    {
        private readonly ReactionsViewModel _vm;
        private readonly DatabaseService _db;
        private readonly MainViewModel _main;

        public PanelRunActions(ReactionsViewModel vm, DatabaseService db, MainViewModel main)
        {
            _vm = vm;
            _db = db;
            _main = main;
        }

        /// <summary>
        /// Confirms a deletion of recorded results. After analysis, when graded cells would
        /// be deleted, asks for a reason instead of a Yes/No. Returns false when cancelled.
        /// </summary>
        private bool TryGetDeletionReason(int runId, string question, string title, out string? reason)
        {
            reason = null;
            var graded = _db.CountGradedReactions(runId);
            var analyzed = _vm.SelectedSpecimen != null &&
                           _db.GetSpecimen(_vm.SelectedSpecimen.AccessionNumber)?.LastAnalyzedAt != null;
            if (graded > 0 && analyzed)
            {
                var dlg = new Views.Dialogs.ReasonDialog(ReactionMessages.DeletionReasonPrompt(question, graded))
                {
                    Owner = Application.Current?.MainWindow,
                    Title = title,
                };
                if (dlg.ShowDialog() != true) return false;
                reason = dlg.Reason;
                return true;
            }
            return MessageBox.Show(question, Strings.PanelRunActions_Msg_Confirm, MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
        }

        public void ClearReactions()
        {
            var run = _vm.SelectedRun;
            if (_vm.SelectedSpecimen == null || run == null) return;
            if (!TryGetDeletionReason(run.RunId, Strings.PanelRunActions_Msg_ClearAllReactionsRun,
                    Strings.PanelRunActions_Msg_ClearReactions, out var reason)) return;
            try
            {
                _db.DeleteReactions(run.RunId, reason);
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(ex.Message, Strings.PanelRunActions_Msg_ReactionsNotCleared, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _vm.ClearGrid();
            _main.SetStatus(Strings.PanelRunActions_Msg_ReactionsCleared);
        }

        public void AddRun()
        {
            var specimen = _vm.SelectedSpecimen;
            var panel = _vm.SelectedPanel;
            if (specimen == null || panel == null) return;
            var dlg = new Views.Dialogs.PanelRunDialog { Owner = Application.Current.MainWindow };
            if (dlg.ShowDialog() != true) return;

            var sourceRun = _vm.SelectedRun;
            var inGridGrades = _vm.Rows.Select(r => (r.CellNumber, r.IS, r.C37, r.AHG, r.CC, r.ExtraPhaseValues)).ToList();

            try
            {
                var runId = _db.AddPanelRun(
                    specimen.AccessionNumber, panel.PanelId,
                    dlg.SelectedCellTreatment, dlg.SelectedSerumTreatment,
                    dlg.RunLabel, dlg.AdsorbingPhenotype, dlg.AdsorptionCompletenessCode);

                int copied = 0;
                if (dlg.CopyGradesFromCurrentRun)
                {
                    if (inGridGrades.Count > 0)
                    {
                        foreach (var g in inGridGrades)
                            _db.SaveReaction(runId, g.CellNumber, g.IS, g.C37, g.AHG, g.CC, g.ExtraPhaseValues);
                        copied = inGridGrades.Count;
                    }
                    else if (sourceRun != null)
                    {
                        copied = _db.CopyReactions(sourceRun.RunId, runId);
                    }
                }

                _vm.RefreshRuns();
                _vm.SelectedRun = _vm.Runs.FirstOrDefault(r => r.RunId == runId);
                _vm.LoadReactions();
                _main.SetStatus(ReactionMessages.AddedRun(_vm.SelectedRun?.DisplayLabel, copied));
            }
            catch (Exception ex)
            {
                MessageBox.Show(Strings.Format(nameof(Strings.PanelRunActions_Msg_CouldNotAddRun), ex.Message), Strings.PanelRunActions_Msg_Error,
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public void DeleteRun()
        {
            var run = _vm.SelectedRun;
            if (run == null || run.IsUntreated)
            {
                MessageBox.Show(Strings.PanelRunActions_Msg_UntreatedDefaultRunCannotDeleted,
                    Strings.PanelRunActions_Msg_Info, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (!TryGetDeletionReason(run.RunId, Strings.Format(nameof(Strings.PanelRunActions_Msg_DeleteRunAllItsReactions), run.DisplayLabel),
                    Strings.PanelRunActions_Msg_DeleteRun, out var reason)) return;
            try
            {
                _db.DeletePanelRun(run.RunId, reason);
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(ex.Message, Strings.PanelRunActions_Msg_RunNotDeleted, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _vm.Rows.Clear();
            _vm.RefreshRuns();
            _main.SetStatus(Strings.PanelRunActions_Msg_RunDeleted);
        }
    }
}
