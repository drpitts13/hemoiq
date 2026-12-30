using System;
using System.Collections.Generic;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data.Repositories
{
    /// <summary>
    /// Panel runs and the reaction grades recorded on them.
    /// Implemented by <see cref="DatabaseService"/>; depend on this narrower interface when a class
    /// needs only this area.
    /// </summary>
    public interface IReactionRepository
    {
        void TouchSpecimenReactionsUpdated(string specimenId);

        /// <summary>
        /// Creates a new panel run and returns its run_id.
        /// Throws a <see cref="System.Data.Common.DbException"/> if a run with the same
        /// (specimen, panel, cell_treatment, serum_treatment) already exists.
        /// </summary>
        int AddPanelRun(string specimenId, int panelId,
            CellTreatment cellTreatment,
            SerumTreatment serumTreatment,
            string label = "",
            string? adsorbingPhenotype = null,
            string? adsorptionCompleteness = null);

        /// <summary>
        /// Returns the run_id of the untreated (default) run for a specimen/panel pair,
        /// creating one if it does not yet exist.
        /// </summary>
        int GetOrCreateDefaultRun(string specimenId, int panelId);

        PanelRun? GetPanelRun(int runId);

        List<PanelRun> GetPanelRuns(string specimenId, int panelId);

        List<PanelRun> GetAllSpecimenRuns(string specimenId);

        /// <summary>Cells on a run with at least one graded (not NT or blank) result.</summary>
        int CountGradedReactions(int runId);

        /// <summary>
        /// Deletes a treatment run and its reactions. Refused after a confirmed
        /// identification; after analysis, graded results need a reason. Audited
        /// (<c>delete_run</c>) with every deleted grade.
        /// </summary>
        void DeletePanelRun(int runId, string? reason = null);

        int CopyReactions(int sourceRunId, int targetRunId);

        /// <summary>
        /// Recorded results the given grades would replace on a run, one line per phase,
        /// e.g. "Cell 3 AHG: 2+ → 0". A phase counts only when it already held a graded
        /// value (not NT or blank) and the new value differs.
        /// </summary>
        List<string> DescribeReactionChanges(int runId, IEnumerable<ReactionInput> rows);

        /// <summary>
        /// Saves a run's grades in one transaction. Once the specimen has been analyzed,
        /// changing a recorded result needs a reason, which is stored on each change's
        /// audit entry; without one, nothing is saved. With <paramref name="expectedRowVersion"/> (the
        /// run's version when its grades were loaded), refused with <see cref="ConcurrencyConflictException"/>
        /// when the run's grades changed meanwhile at another workstation.
        /// </summary>
        void SaveReactions(int runId, IReadOnlyList<ReactionInput> rows, string? reason = null, long? expectedRowVersion = null);

        /// <summary>Primary overload: saves a reaction for a specific run.</summary>
        void SaveReaction(int runId, string cellNumber,
            string is_, string c37, string ahg, string cc,
            IReadOnlyDictionary<string, string>? extraPhases = null, string? reason = null);

        /// <summary>
        /// Compatibility overload: resolves (or creates) the untreated default run,
        /// then saves the reaction.
        /// </summary>
        void SaveReaction(string specimenId, int panelId, string cellNumber,
            string is_, string c37, string ahg, string cc);

        /// <summary>
        /// Every stored reaction (or one specimen's), with whether its panel is still attached to the
        /// specimen and whether the panel still has its cell, for <see cref="Services.DataConsistencyCheck"/>.
        /// Grades are returned as stored, not normalized.
        /// </summary>
        List<Services.ReactionRecord> GetReactionRecords(string? specimenId = null);

        /// <summary>Returns reactions for a specific run.</summary>
        List<Reaction> GetReactions(int runId);

        /// <summary>
        /// Compatibility overload: returns reactions for the untreated default run of
        /// a (specimen, panel) pair. Returns empty if no default run exists.
        /// </summary>
        List<Reaction> GetReactions(string specimenId, int panelId);

        /// <summary>Returns all reactions for a specimen across every run.</summary>
        List<Reaction> GetAllSpecimenReactions(string specimenId);

        /// <summary>
        /// Clears every reaction on a run. Refused after a confirmed identification;
        /// after analysis, graded results need a reason. Audited (<c>clear_reactions</c>)
        /// with every deleted grade; clearing an empty run writes nothing.
        /// </summary>
        void DeleteReactions(int runId, string? reason = null);

        /// <summary>
        /// Compatibility overload: deletes reactions for the untreated default run.
        /// </summary>
        void DeleteReactions(string specimenId, int panelId, string? reason = null);

        /// <summary>Every distinct grade stored in any reaction, normalized (for the grade-scale check).</summary>
        HashSet<string> GetGradesInUse();
    }
}
