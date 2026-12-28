using HemoIQ.Resources;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using HemoIQ.Data;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    /// <summary>
    /// Startup recovery of unsaved grades. A recovery file means the application did not close
    /// normally; this offers to put the recovered grades back on the grid, still unsaved.
    /// </summary>
    internal sealed class ReactionDraftRecovery
    {
        private readonly ReactionsViewModel _vm;
        private readonly DatabaseService _db;
        private readonly MainViewModel _main;

        public ReactionDraftRecovery(ReactionsViewModel vm, DatabaseService db, MainViewModel main)
        {
            _vm = vm;
            _db = db;
            _main = main;
        }

        public void Offer()
        {
            var drafts = _vm.Drafts;
            var draft = drafts.Load();
            if (draft == null) { drafts.Delete(); return; }
            var run = _db.GetPanelRun(draft.RunId);
            var specimen = _db.GetSpecimen(draft.SpecimenId);
            var changed = run == null ? new List<ReactionDraftRow>()
                : ReactionDraftStore.ChangedRows(draft, _db.GetReactions(draft.RunId));
            if (run == null || specimen == null || changed.Count == 0)
            {
                drafts.Delete();
                return;
            }
            var when = ReactionMessages.DraftLastEdited(draft.SavedAtUtc);
            if (specimen.HasFinalCall)
            {
                MessageBox.Show(ReactionMessages.DraftBehindConfirmedId(draft, when, changed),
                    Strings.ReactionDraftRecovery_Msg_RecoveredGrades, MessageBoxButton.OK, MessageBoxImage.Warning);
                drafts.Delete();
                return;
            }
            var answer = MessageBox.Show(ReactionMessages.DraftRestorePrompt(draft, when, changed.Count),
                Strings.ReactionDraftRecovery_Msg_RecoveredGrades, MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                drafts.Delete();
                return;
            }

            _main.OpenSpecimenReactions(draft.SpecimenId);
            _vm.SelectedPanel = _vm.Panels.FirstOrDefault(p => p.PanelId == run.PanelId) ?? _vm.SelectedPanel;
            _vm.SelectedRun = _vm.Runs.FirstOrDefault(r => r.RunId == run.RunId) ?? _vm.SelectedRun;
            if (_vm.SelectedRun?.RunId != run.RunId)
            {
                MessageBox.Show(ReactionMessages.DraftRunNotOpened(draft, drafts.FilePath),
                    Strings.ReactionDraftRecovery_Msg_RecoveredGrades, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _vm.RestoreDraftRows(changed);
            var msg = ReactionMessages.DraftRestored(changed.Count);
            _main.SetStatus(msg);
            _vm.SetSaveStatus(false, msg);
        }
    }
}
