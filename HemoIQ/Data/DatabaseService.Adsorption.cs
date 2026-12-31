using System;
using System.Text.Json;
using HemoIQ.Data.Providers;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data
{
    /// <summary>
    /// The adsorbing cells' phenotype and the adsorption's completeness on an adsorbed panel run (round 3 #27).
    /// Stored on <c>panel_runs</c> (migration 17); see <see cref="AdsorptionModel"/> for how the analysis reads them.
    /// </summary>
    public partial class DatabaseService
    {
        /// <summary>Longest adsorbing-cell phenotype stored ("R1R1 K- Jk(a-) Fy(a+b-) S+s- ...").</summary>
        public const int MaxAdsorbingPhenotypeLength = 200;

        internal const string AdsorbingPhenotypeMigrationDescription =
            "Adsorbing-cell phenotype and adsorption completeness on panel runs (panel_runs.adsorbing_phenotype, adsorption_completeness)";

        /// <summary>Migration 17 (SQLite): two nullable columns on panel_runs.</summary>
        private void MigrateAdsorbingPhenotype()
        {
            var cols = GetColumnNames("panel_runs");
            if (!cols.Contains("adsorbing_phenotype"))
                ExecNonQuery("ALTER TABLE panel_runs ADD COLUMN adsorbing_phenotype TEXT " +
                             "CHECK (adsorbing_phenotype IS NULL OR length(adsorbing_phenotype) BETWEEN 1 AND 200)");
            if (!cols.Contains("adsorption_completeness"))
                ExecNonQuery("ALTER TABLE panel_runs ADD COLUMN adsorption_completeness TEXT " +
                             "CHECK (adsorption_completeness IS NULL OR adsorption_completeness IN ('complete', 'incomplete'))");
        }

        /// <summary>Migration 17 (SQL Server): the same columns and checks as <see cref="MigrateAdsorbingPhenotype"/>.</summary>
        private void SqlServerAdsorbingPhenotype()
        {
            ExecNonQuery($@"
                ALTER TABLE panel_runs ADD
                    adsorbing_phenotype {T(MaxAdsorbingPhenotypeLength)} NULL
                        CHECK (adsorbing_phenotype IS NULL OR LEN(adsorbing_phenotype) BETWEEN 1 AND 200),
                    adsorption_completeness {T(16)} NULL
                        CHECK (adsorption_completeness IS NULL OR adsorption_completeness IN ('complete', 'incomplete'))");
        }

        /// <summary>
        /// Checks and normalizes an adsorbing phenotype and completeness: both only on an adsorbed aliquot,
        /// the phenotype at most <see cref="MaxAdsorbingPhenotypeLength"/> characters, the completeness a
        /// known code. Blank values become null.
        /// </summary>
        internal static (string? Phenotype, string? Completeness) ValidateAdsorption(
            SerumTreatment serum, string? phenotype, string? completeness)
        {
            var p = string.IsNullOrWhiteSpace(phenotype) ? null : phenotype.Trim();
            var c = string.IsNullOrWhiteSpace(completeness) ? null : completeness.Trim().ToLowerInvariant();
            var adsorbed = serum == SerumTreatment.AutoAdsorption || AdsorptionModel.IsAlloAdsorption(serum);
            if (!adsorbed && (p != null || c != null))
                throw new InvalidOperationException("An adsorbing-cell phenotype or completeness can be recorded only on an adsorbed aliquot.");
            if (p != null && p.Length > MaxAdsorbingPhenotypeLength)
                throw new InvalidOperationException($"The adsorbing-cell phenotype is longer than {MaxAdsorbingPhenotypeLength} characters.");
            if (c != null && c != AdsorptionCompleteness.Complete && c != AdsorptionCompleteness.Incomplete)
                throw new InvalidOperationException("Adsorption completeness must be blank, \"complete\" or \"incomplete\".");
            return (p, c);
        }

        /// <summary>
        /// Records or changes the adsorbing cells' phenotype and the completeness of an adsorbed run. Audited
        /// (<c>update_run_adsorption</c>); a save that changes nothing writes nothing. Refused on a locked specimen.
        /// </summary>
        public void UpdatePanelRunAdsorption(int runId, string? adsorbingPhenotype, string? adsorptionCompleteness, string? reason = null)
        {
            EnsureCanRecord();
            var run = GetPanelRun(runId) ?? throw new InvalidOperationException($"Panel run {runId} does not exist.");
            EnsureSpecimenUnlocked(run.SpecimenId);
            var (phenotype, completeness) = ValidateAdsorption(run.SerumTreatment, adsorbingPhenotype, adsorptionCompleteness);
            var beforePhenotype = string.IsNullOrEmpty(run.AdsorbingPhenotype) ? null : run.AdsorbingPhenotype;
            var beforeCompleteness = string.IsNullOrEmpty(run.AdsorptionCompleteness) ? null : run.AdsorptionCompleteness;
            if (beforePhenotype == phenotype && beforeCompleteness == completeness) return;
            RunInTransaction(() =>
            {
                using var cmd = CreateCommand();
                cmd.CommandText = @"
                    UPDATE panel_runs SET adsorbing_phenotype = $aph, adsorption_completeness = $acp
                    WHERE run_id = $id";
                cmd.Parameters.AddWithValue("$aph", (object?)phenotype ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$acp", (object?)completeness ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$id", runId);
                cmd.ExecuteNonQuery();
                AppendAudit("update_run_adsorption", "specimen", run.SpecimenId, reason,
                    JsonSerializer.Serialize(new { runId, adsorbingPhenotype = beforePhenotype, adsorptionCompleteness = beforeCompleteness }),
                    JsonSerializer.Serialize(new { runId, adsorbingPhenotype = phenotype, adsorptionCompleteness = completeness }));
            });
        }
    }
}
