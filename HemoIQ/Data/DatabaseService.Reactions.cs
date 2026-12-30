using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using HemoIQ.Data.Providers;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data
{
    /// <summary>Panel runs (cell and serum treatments) and the reaction grades recorded on them.</summary>
    public partial class DatabaseService
    {
        public void TouchSpecimenReactionsUpdated(string specimenId)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                UPDATE specimens SET reactions_updated_at = $now WHERE accession_number = $id";
            cmd.Parameters.AddWithValue("$now", DateTime.Now.ToString("o")[..19]);
            cmd.Parameters.AddWithValue("$id", specimenId);
            cmd.ExecuteNonQuery();
        }

        // ── Panel Runs ────────────────────────────────────────────────────────

        /// <summary>
        /// Creates a new panel run and returns its run_id.
        /// Throws a <see cref="DbException"/> if a run with the same
        /// (specimen, panel, cell_treatment, serum_treatment) already exists. An adsorbed aliquot may carry the
        /// adsorbing cells' phenotype and the adsorption's completeness (round 3 #27).
        /// </summary>
        public int AddPanelRun(string specimenId, int panelId,
            CellTreatment cellTreatment,
            SerumTreatment serumTreatment,
            string label = "",
            string? adsorbingPhenotype = null,
            string? adsorptionCompleteness = null)
        {
            EnsureCanRecord();
            EnsureSpecimenUnlocked(specimenId);
            var (phenotype, completeness) = ValidateAdsorption(serumTreatment, adsorbingPhenotype, adsorptionCompleteness);
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                INSERT INTO panel_runs (specimen_id, panel_id, cell_treatment, serum_treatment, label, created_date,
                                        adsorbing_phenotype, adsorption_completeness)
                VALUES ($sid, $pid, $ct, $st, $lbl, $dt, $aph, $acp);
                SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("$aph", (object?)phenotype ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$acp", (object?)completeness ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$sid", specimenId);
            cmd.Parameters.AddWithValue("$pid", panelId);
            cmd.Parameters.AddWithValue("$ct", cellTreatment.ToString());
            cmd.Parameters.AddWithValue("$st", serumTreatment.ToString());
            cmd.Parameters.AddWithValue("$lbl", (object?)label ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$dt", DateTime.Now.ToString("yyyy-MM-dd"));
            var runId = Convert.ToInt32(cmd.ExecuteScalar());
            AppendAudit("add_run", "specimen", specimenId, null, null, JsonSerializer.Serialize(new
            {
                runId,
                panel = GetPanel(panelId)?.Name,
                cellTreatment = cellTreatment.ToString(),
                serumTreatment = serumTreatment.ToString(),
                label = string.IsNullOrWhiteSpace(label) ? null : label.Trim(),
                adsorbingPhenotype = phenotype,
                adsorptionCompleteness = completeness,
            }));
            return runId;
        }

        /// <summary>
        /// Returns the run_id of the untreated (default) run for a specimen/panel pair,
        /// creating one if it does not yet exist.
        /// </summary>
        public int GetOrCreateDefaultRun(string specimenId, int panelId)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT run_id FROM panel_runs
                WHERE specimen_id = $sid AND panel_id = $pid
                  AND cell_treatment = 'None' AND serum_treatment = 'None'";
            cmd.Parameters.AddWithValue("$sid", specimenId);
            cmd.Parameters.AddWithValue("$pid", panelId);
            var existing = cmd.ExecuteScalar();
            if (existing != null && existing != DBNull.Value)
                return Convert.ToInt32(existing);

            return AddPanelRun(specimenId, panelId,
                CellTreatment.None,
                SerumTreatment.None,
                "Untreated");
        }

        public PanelRun? GetPanelRun(int runId)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT pr.*, p.name AS panel_name
                FROM panel_runs pr
                JOIN panels p ON pr.panel_id = p.panel_id
                WHERE pr.run_id = $id";
            cmd.Parameters.AddWithValue("$id", runId);
            using var r = cmd.ExecuteReader();
            return r.Read() ? ReadPanelRun(r) : null;
        }

        public List<PanelRun> GetPanelRuns(string specimenId, int panelId)
        {
            var list = new List<PanelRun>();
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT pr.*, p.name AS panel_name
                FROM panel_runs pr
                JOIN panels p ON pr.panel_id = p.panel_id
                WHERE pr.specimen_id = $sid AND pr.panel_id = $pid
                ORDER BY pr.run_id";
            cmd.Parameters.AddWithValue("$sid", specimenId);
            cmd.Parameters.AddWithValue("$pid", panelId);
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(ReadPanelRun(r));
            return list;
        }

        public List<PanelRun> GetAllSpecimenRuns(string specimenId)
        {
            var list = new List<PanelRun>();
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT pr.*, p.name AS panel_name
                FROM panel_runs pr
                JOIN panels p ON pr.panel_id = p.panel_id
                WHERE pr.specimen_id = $sid
                ORDER BY p.name, pr.run_id";
            cmd.Parameters.AddWithValue("$sid", specimenId);
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(ReadPanelRun(r));
            return list;
        }

        /// <summary>Cells on a run with at least one graded (not NT or blank) result.</summary>
        public int CountGradedReactions(int runId) =>
            GetReactions(runId).Count(r => IsGraded(r.IS) || IsGraded(r.C37) || IsGraded(r.AHG) || IsGraded(r.CC) ||
                                           r.ExtraPhases.Values.Any(IsGraded));

        /// <summary>
        /// Checks a deletion of recorded results and returns the snapshot for its audit
        /// entry. Locked specimens are refused; after analysis, deleting graded results
        /// needs a reason.
        /// </summary>
        private object? PrepareReactionDeletion(PanelRun run, string what, string? reason)
        {
            EnsureSpecimenUnlocked(run.SpecimenId);
            var rows = GetReactions(run.RunId);
            var graded = CountGradedReactions(run.RunId);
            if (graded > 0 && string.IsNullOrWhiteSpace(reason) && GetSpecimen(run.SpecimenId)?.LastAnalyzedAt != null)
                throw new ReasonRequiredException(
                    $"{what} would delete {graded} graded cell(s) that were already analyzed. A reason is required.",
                    new[] { $"{graded} graded cell(s) on {run.PanelName}, {run.DisplayLabel}" });
            return new
            {
                runId = run.RunId, panel = run.PanelName, run = run.DisplayLabel, gradedCells = graded,
                reactions = rows.Select(r => new { cell = r.CellNumber, is_ = r.IS, c37 = r.C37, ahg = r.AHG, cc = r.CC, extra = r.ExtraPhases }),
            };
        }

        /// <summary>
        /// Deletes a treatment run and its reactions. Refused after a confirmed
        /// identification; after analysis, graded results need a reason. Audited
        /// (<c>delete_run</c>) with every deleted grade.
        /// </summary>
        public void DeletePanelRun(int runId, string? reason = null)
        {
            EnsureCanRecord();
            var run = GetPanelRun(runId);
            if (run == null) return;
            var snapshot = PrepareReactionDeletion(run, $"Deleting run '{run.DisplayLabel}'", reason);
            RunInTransaction(() =>
            {
                using var cmd = CreateCommand();
                cmd.CommandText = "DELETE FROM panel_runs WHERE run_id = $id";
                cmd.Parameters.AddWithValue("$id", runId);
                cmd.ExecuteNonQuery();
                AppendAudit("delete_run", "specimen", run.SpecimenId,
                    string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(), JsonSerializer.Serialize(snapshot), null);
                TouchSpecimenReactionsUpdated(run.SpecimenId);
            });
        }

        public int CopyReactions(int sourceRunId, int targetRunId)
        {
            EnsureCanRecord();
            var source = GetReactions(sourceRunId);
            foreach (var rxn in source)
                SaveReaction(targetRunId, rxn.CellNumber, rxn.IS, rxn.C37, rxn.AHG, rxn.CC,
                    rxn.ExtraPhases);
            return source.Count;
        }

        // ── Reactions ─────────────────────────────────────────────────────────

        private static bool IsGraded(string? v) =>
            !string.IsNullOrWhiteSpace(v) && !string.Equals(v, "NT", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Recorded results the given grades would replace on a run, one line per phase,
        /// e.g. "Cell 3 AHG: 2+ → 0". A phase counts only when it already held a graded
        /// value (not NT or blank) and the new value differs.
        /// </summary>
        public List<string> DescribeReactionChanges(int runId, IEnumerable<ReactionInput> rows)
        {
            var stored = GetReactions(runId).ToDictionary(r => r.CellNumber, StringComparer.OrdinalIgnoreCase);
            var changes = new List<string>();
            foreach (var row in rows)
            {
                if (!stored.TryGetValue(row.CellNumber, out var old)) continue;
                void Compare(string phase, string? before, string? after)
                {
                    if (IsGraded(before) && !string.Equals(before, after ?? "NT", StringComparison.Ordinal))
                        changes.Add($"Cell {row.CellNumber} {phase}: {before} → {(string.IsNullOrWhiteSpace(after) ? "NT" : after)}");
                }
                Compare("IS", old.IS, row.IS);
                Compare("37°C", old.C37, row.C37);
                Compare("AHG", old.AHG, row.AHG);
                Compare("CC", old.CC, row.CC);
                var oldExtra = old.ExtraPhases;
                foreach (var (phase, value) in oldExtra)
                    Compare(phase, value, row.ExtraPhases != null && row.ExtraPhases.TryGetValue(phase, out var nv) ? nv : null);
            }
            return changes;
        }

        /// <summary>
        /// Saves a run's grades in one transaction. Once the specimen has been analyzed,
        /// changing a recorded result needs a reason, which is stored on each change's
        /// audit entry; without one, nothing is saved.
        /// </summary>
        public void SaveReactions(int runId, IReadOnlyList<ReactionInput> rows, string? reason = null, long? expectedRowVersion = null)
        {
            EnsureCanRecord();
            var run = GetPanelRun(runId);
            if (run != null && string.IsNullOrWhiteSpace(reason) &&
                GetSpecimen(run.SpecimenId)?.LastAnalyzedAt != null)
            {
                var changes = DescribeReactionChanges(runId, rows);
                if (changes.Count > 0)
                    throw new ReasonRequiredException(
                        $"A reason is required to change {changes.Count} recorded result(s) after analysis: " +
                        string.Join("; ", changes.Take(5)) + (changes.Count > 5 ? "; …" : "") + ".", changes);
            }
            RunInTransaction(() =>
            {
                EnsureRowVersion("panel_runs", "run_id", runId, expectedRowVersion,
                    $"The grades of {(run == null ? "this run" : $"specimen {run.SpecimenId}, {run.PanelName}{(string.IsNullOrEmpty(run.Label) ? "" : " (" + run.Label + ")")}")}");
                foreach (var r in rows)
                    SaveReaction(runId, r.CellNumber, r.IS, r.C37, r.AHG, r.CC, r.ExtraPhases, reason);
            });
        }

        /// <summary>Primary overload: saves a reaction for a specific run.</summary>
        public void SaveReaction(int runId, string cellNumber,
            string is_, string c37, string ahg, string cc,
            IReadOnlyDictionary<string, string>? extraPhases = null, string? reason = null)
        {
            EnsureCanRecord();
            // Need specimen_id to call TouchSpecimenReactionsUpdated
            var run = GetPanelRun(runId);
            if (run != null) EnsureSpecimenUnlocked(run.SpecimenId);
            // Grades are stored in their normalized form; anything unrecognized is refused, as is a cell the
            // panel does not have (it could not be matched to antigen typing). See DataConsistencyCheck.
            is_ = RequireGrade(is_, cellNumber, "IS");
            c37 = RequireGrade(c37, cellNumber, "37°C");
            ahg = RequireGrade(ahg, cellNumber, "AHG");
            cc = RequireGrade(cc, cellNumber, "CC");
            if (extraPhases != null)
                extraPhases = extraPhases.ToDictionary(kv => kv.Key, kv => RequireGrade(kv.Value, cellNumber, kv.Key),
                    StringComparer.OrdinalIgnoreCase);
            if (run != null) EnsureCellOnPanel(run.PanelId, cellNumber);
            var extra = ExtraPhaseParser.Serialize(extraPhases);

            // Unchanged saves write nothing, so the audit log holds only real entries and changes.
            object? before = null;
            var replacesResult = false;
            using (var read = CreateCommand())
            {
                read.CommandText = @"SELECT ""IS"", C37, AHG, CC, extra_phases FROM reactions
                                     WHERE run_id = $rid AND cell_number = $cn";
                read.Parameters.AddWithValue("$rid", runId);
                read.Parameters.AddWithValue("$cn", cellNumber);
                using var r = read.ExecuteReader();
                if (r.Read())
                {
                    string Col(int i) => r.IsDBNull(i) ? "" : r.GetString(i);
                    var oldExtra = r.IsDBNull(4) ? null : r.GetString(4);
                    if (Col(0) == is_ && Col(1) == c37 && Col(2) == ahg && Col(3) == cc &&
                        string.IsNullOrEmpty(oldExtra) == string.IsNullOrEmpty(extra) &&
                        (string.IsNullOrEmpty(extra) || oldExtra == extra))
                        return;
                    before = new { runId, cellNumber, is_ = Col(0), c37 = Col(1), ahg = Col(2), cc = Col(3), extra = oldExtra };
                    replacesResult = IsGraded(Col(0)) || IsGraded(Col(1)) || IsGraded(Col(2)) || IsGraded(Col(3)) ||
                                     ExtraPhaseParser.Deserialize(oldExtra).Values.Any(IsGraded);
                }
            }

            using var cmd = CreateCommand();
            cmd.CommandText = Sql(@"
                INSERT OR REPLACE INTO reactions (run_id, cell_number, ""IS"", C37, AHG, CC, extra_phases)
                VALUES ($rid, $cn, $is, $c37, $ahg, $cc, $extra)", @"
                DELETE FROM reactions WHERE run_id = $rid AND cell_number = $cn;
                INSERT INTO reactions (run_id, cell_number, ""IS"", C37, AHG, CC, extra_phases)
                VALUES ($rid, $cn, $is, $c37, $ahg, $cc, $extra);");
            cmd.Parameters.AddWithValue("$rid", runId);
            cmd.Parameters.AddWithValue("$cn", cellNumber);
            cmd.Parameters.AddWithValue("$is", is_);
            cmd.Parameters.AddWithValue("$c37", c37);
            cmd.Parameters.AddWithValue("$ahg", ahg);
            cmd.Parameters.AddWithValue("$cc", cc);
            cmd.Parameters.AddWithValue("$extra", (object?)extra ?? DBNull.Value);
            cmd.ExecuteNonQuery();
            if (run != null)
            {
                TouchSpecimenReactionsUpdated(run.SpecimenId);
                AppendAudit("save_reaction", "specimen", run.SpecimenId,
                    !replacesResult || string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
                    before == null ? null : JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(new
                    {
                        runId,
                        cellNumber,
                        is_,
                        c37,
                        ahg,
                        cc,
                        extra
                    }));
            }
        }

        /// <summary>
        /// Compatibility overload: resolves (or creates) the untreated default run,
        /// then saves the reaction.
        /// </summary>
        public void SaveReaction(string specimenId, int panelId, string cellNumber,
            string is_, string c37, string ahg, string cc)
        {
            EnsureCanRecord();
            var runId = GetOrCreateDefaultRun(specimenId, panelId);
            SaveReaction(runId, cellNumber, is_, c37, ahg, cc);
        }

        private static string RequireGrade(string? raw, string cellNumber, string phase)
        {
            var normalized = ReactionGrade.Normalize(raw);
            if (ReactionGrade.All.Contains(normalized, StringComparer.Ordinal)) return normalized;
            throw new ArgumentException(
                $"Cell {cellNumber} {phase}: \"{raw?.Trim()}\" is not a recognized grade (0, w+, 1+ to 4+, MF, H or NT).");
        }

        private void EnsureCellOnPanel(int panelId, string cellNumber)
        {
            if (string.Equals(cellNumber, "AC", StringComparison.OrdinalIgnoreCase)) return;
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT 1 FROM panel_cells WHERE panel_id = $pid AND cell_number = $cn";
            cmd.Parameters.AddWithValue("$pid", panelId);
            cmd.Parameters.AddWithValue("$cn", cellNumber);
            if (cmd.ExecuteScalar() != null) return;
            throw new ArgumentException(
                $"Cell {cellNumber} is not on {PanelAuditName(panelId) ?? $"panel #{panelId}"}; grades can only be recorded for the panel's own cells.");
        }

        /// <summary>
        /// Every stored reaction (or one specimen's), with whether its panel is still attached to the
        /// specimen and whether the panel still has its cell, for <see cref="Services.DataConsistencyCheck"/>.
        /// Grades are returned as stored, not normalized.
        /// </summary>
        public List<Services.ReactionRecord> GetReactionRecords(string? specimenId = null)
        {
            var list = new List<Services.ReactionRecord>();
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT pr.specimen_id, pr.panel_id, p.name, rxn.cell_number,
                       rxn.""IS"", rxn.C37, rxn.AHG, rxn.CC, rxn.extra_phases,
                       CASE WHEN EXISTS (SELECT 1 FROM specimen_panels sp WHERE sp.specimen_id = pr.specimen_id AND sp.panel_id = pr.panel_id) THEN 1 ELSE 0 END,
                       CASE WHEN EXISTS (SELECT 1 FROM panel_cells pc WHERE pc.panel_id = pr.panel_id AND pc.cell_number = rxn.cell_number) THEN 1 ELSE 0 END
                FROM reactions rxn
                JOIN panel_runs pr ON rxn.run_id = pr.run_id
                JOIN panels p ON p.panel_id = pr.panel_id
                WHERE $sid IS NULL OR pr.specimen_id = $sid";
            cmd.Parameters.AddWithValue("$sid", (object?)specimenId ?? DBNull.Value);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                string? Col(int i) => r.IsDBNull(i) ? null : r.GetString(i);
                var grades = new Dictionary<string, string?>(StringComparer.Ordinal)
                {
                    ["IS"] = Col(4), ["37°C"] = Col(5), ["AHG"] = Col(6), ["CC"] = Col(7),
                };
                foreach (var (phase, value) in ExtraPhaseParser.Deserialize(Col(8)))
                    grades[phase] = value;
                var cell = r.GetString(3);
                list.Add(new Services.ReactionRecord(r.GetString(0), r.GetInt32(1), r.GetString(2), cell, grades,
                    PanelLinked: r.GetInt64(9) != 0,
                    CellOnPanel: r.GetInt64(10) != 0 || string.Equals(cell, "AC", StringComparison.OrdinalIgnoreCase)));
            }
            return list;
        }

        /// <summary>
        /// Every distinct grade stored in any reaction (core and extra phases), normalized. The Preferences
        /// grade scale may not drop one of these (<see cref="Services.GradeScale.TryCreate"/>).
        /// </summary>
        public HashSet<string> GetGradesInUse()
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT DISTINCT ""IS"" FROM reactions UNION SELECT DISTINCT C37 FROM reactions
                UNION SELECT DISTINCT AHG FROM reactions UNION SELECT DISTINCT CC FROM reactions
                UNION SELECT DISTINCT extra_phases FROM reactions WHERE extra_phases IS NOT NULL AND extra_phases <> '{}'";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r.IsDBNull(0)) continue;
                var value = r.GetString(0);
                if (value.StartsWith('{'))
                    foreach (var grade in ExtraPhaseParser.Deserialize(value).Values)
                        used.Add(ReactionGrade.Normalize(grade));
                else
                    used.Add(ReactionGrade.Normalize(value));
            }
            return used;
        }

        /// <summary>Returns reactions for a specific run.</summary>
        public List<Reaction> GetReactions(int runId)
        {
            var list = new List<Reaction>();
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT rxn.reaction_id, rxn.run_id, rxn.cell_number,
                       rxn.""IS"", rxn.C37, rxn.AHG, rxn.CC, rxn.extra_phases,
                       pr.specimen_id, pr.panel_id, pr.cell_treatment, pr.serum_treatment
                FROM reactions rxn
                JOIN panel_runs pr ON rxn.run_id = pr.run_id
                WHERE rxn.run_id = $rid
                ORDER BY CASE WHEN rxn.cell_number = 'AC' THEN 999
                              ELSE CAST(rxn.cell_number AS INTEGER) END";
            cmd.Parameters.AddWithValue("$rid", runId);
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(ReadReactionFull(r));
            return list;
        }

        /// <summary>
        /// Compatibility overload: returns reactions for the untreated default run of
        /// a (specimen, panel) pair. Returns empty if no default run exists.
        /// </summary>
        public List<Reaction> GetReactions(string specimenId, int panelId)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT run_id FROM panel_runs
                WHERE specimen_id = $sid AND panel_id = $pid
                  AND cell_treatment = 'None' AND serum_treatment = 'None'";
            cmd.Parameters.AddWithValue("$sid", specimenId);
            cmd.Parameters.AddWithValue("$pid", panelId);
            var runId = cmd.ExecuteScalar();
            if (runId == null || runId == DBNull.Value) return new();
            return GetReactions(Convert.ToInt32(runId));
        }

        /// <summary>Returns all reactions for a specimen across every run.</summary>
        public List<Reaction> GetAllSpecimenReactions(string specimenId)
        {
            var list = new List<Reaction>();
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT rxn.reaction_id, rxn.run_id, rxn.cell_number,
                       rxn.""IS"", rxn.C37, rxn.AHG, rxn.CC, rxn.extra_phases,
                       pr.specimen_id, pr.panel_id, pr.cell_treatment, pr.serum_treatment
                FROM reactions rxn
                JOIN panel_runs pr ON rxn.run_id = pr.run_id
                JOIN panels p ON pr.panel_id = p.panel_id
                WHERE pr.specimen_id = $sid
                ORDER BY p.name, pr.run_id,
                    CASE WHEN rxn.cell_number = 'AC' THEN 999
                         ELSE CAST(rxn.cell_number AS INTEGER) END";
            cmd.Parameters.AddWithValue("$sid", specimenId);
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(ReadReactionFull(r));
            return list;
        }

        /// <summary>
        /// Clears every reaction on a run. Refused after a confirmed identification;
        /// after analysis, graded results need a reason. Audited (<c>clear_reactions</c>)
        /// with every deleted grade; clearing an empty run writes nothing.
        /// </summary>
        public void DeleteReactions(int runId, string? reason = null)
        {
            EnsureCanRecord();
            var run = GetPanelRun(runId);
            if (run == null) return;
            if (GetReactions(runId).Count == 0) return;
            var snapshot = PrepareReactionDeletion(run, "Clearing this run", reason);
            RunInTransaction(() =>
            {
                using var cmd = CreateCommand();
                cmd.CommandText = "DELETE FROM reactions WHERE run_id = $rid";
                cmd.Parameters.AddWithValue("$rid", runId);
                cmd.ExecuteNonQuery();
                AppendAudit("clear_reactions", "specimen", run.SpecimenId,
                    string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(), JsonSerializer.Serialize(snapshot), null);
                TouchSpecimenReactionsUpdated(run.SpecimenId);
            });
        }

        /// <summary>
        /// Compatibility overload: deletes reactions for the untreated default run.
        /// </summary>
        public void DeleteReactions(string specimenId, int panelId, string? reason = null)
        {
            EnsureCanRecord();
            EnsureSpecimenUnlocked(specimenId);
            foreach (var run in GetPanelRuns(specimenId, panelId).Where(r => r.IsUntreated))
                DeleteReactions(run.RunId, reason);
        }
    }
}
