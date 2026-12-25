using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace HemoIQ.Services
{
    /// <summary>The prompts and status lines of the Reactions tab: saving, deleting, runs and draft recovery.</summary>
    public static class ReactionMessages
    {
        /// <summary>"Cannot save reactions: the selected panel is inactive. …"</summary>
        public static string InactiveItem(string action, bool specimenInactive) =>
            $"Cannot {action} reactions: the selected {(specimenInactive ? "specimen" : "panel")} is inactive. " +
            "Reactivate it first if you need to work with its reactions.";

        public static string ExpiredPanelPrompt(string? lotNumber, string? expirationDate) =>
            $"Panel lot {lotNumber} expired {expirationDate}. Results from expired reagent " +
            "red cells will be flagged for review in analysis and on the Worklist.\n\nRecord these reactions anyway?";

        /// <summary>Asks for a reason when analyzed results change; lists at most twelve changes.</summary>
        public static string ChangeReasonPrompt(IReadOnlyList<string> changes) =>
            "These recorded results were already analyzed and will be changed:\n\n" +
            string.Join("\n", changes.Take(12)) + (changes.Count > 12 ? $"\n… and {changes.Count - 12} more" : "") +
            "\n\nEnter the reason for the change. It is saved in the audit log and shown on the timeline.";

        public static string DeletionReasonPrompt(string question, int gradedCells) =>
            $"{question}\n\n{gradedCells} graded cell(s) on this run were already analyzed. The deleted grades are kept " +
            "in the audit log. Enter the reason for deleting them.";

        public static string SavedGrades(int entered, int total) => $"Saved grades for {entered} of {total} cells.";

        public static string AddedRun(string? runLabel, int copiedGrades) => copiedGrades > 0
            ? $"Added run: {runLabel} (copied {copiedGrades} cell grades)."
            : $"Added run: {runLabel}";

        public static string Pasted(int count, string phase, string firstCell, string lastCell) =>
            $"Pasted {count} {phase} grade(s) into cells {firstCell}–{lastCell}. Save to keep them.";

        /// <summary>"2026-002 (Panel A, Untreated)": the run whose grades are unsaved.</summary>
        public static string UnsavedGradesDescription(string accession, string? panelName, string? runLabel) =>
            $"{accession} ({panelName ?? "panel"}, {runLabel ?? "run"})";

        /// <summary>A draft's UTC save time as local "yyyy-MM-dd HH:mm", or the stored text when it does not parse.</summary>
        public static string DraftLastEdited(string savedAtUtc) =>
            DateTime.TryParse(savedAtUtc, null, DateTimeStyles.RoundtripKind, out var at)
                ? at.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : savedAtUtc;

        public static string DescribeDraftRow(ReactionDraftRow r) =>
            $"Cell {r.Cell}: IS {r.IS}, 37°C {r.C37}, AHG {r.AHG}, CC {r.CC}" +
            string.Concat(r.Extra.Select(kv => $", {kv.Key} {kv.Value}"));

        /// <summary>The identification was confirmed after the draft was written, so it cannot be restored.</summary>
        public static string DraftBehindConfirmedId(ReactionDraft draft, string when, IReadOnlyList<ReactionDraftRow> changed) =>
            $"HemoIQ did not close normally. Unsaved grades for {draft.RunDescription} (last edited {when}) were found, " +
            "but the identification has since been confirmed, so they cannot be restored:\n\n" +
            string.Join("\n", changed.Take(10).Select(DescribeDraftRow)) +
            "\n\nClear the identification first if these grades must be recorded.";

        public static string DraftRestorePrompt(ReactionDraft draft, string when, int changedCells) =>
            $"HemoIQ did not close normally. Unsaved grades for {changedCells} cell(s) of {draft.RunDescription}, " +
            $"last edited {when}{(string.IsNullOrWhiteSpace(draft.Operator) ? "" : $" by {draft.Operator}")}, were recovered.\n\n" +
            "Yes — put them back on the Reactions tab. They stay unsaved until you review them and Save.\n" +
            "No — discard them.";

        public static string DraftRunNotOpened(ReactionDraft draft, string filePath) =>
            $"The run for {draft.RunDescription} could not be opened, so the grades were not restored. " +
            $"The recovery file is kept at {filePath}.";

        public static string DraftRestored(int changedCells) =>
            $"Restored unsaved grades for {changedCells} cell(s). Review them, then Save.";

        /// <summary>"Undid: cell 3 AHG 2+ → 0." or "Redid 12 grade change(s) (cells 1–6)."</summary>
        public static string UndoRedo(string verb, IReadOnlyList<GradeEdit> edits)
        {
            if (edits.Count == 1)
            {
                var e = edits[0];
                return $"{verb}: cell {e.CellNumber} {(e.Phase == "C37" ? "37°C" : e.Phase)} {e.Before} → {e.After}. Not saved.";
            }
            var cells = edits.Select(e => e.CellNumber).Distinct(StringComparer.Ordinal).ToList();
            return $"{verb} {edits.Count} grade change(s) on {cells.Count} cell(s). Not saved.";
        }
    }
}
