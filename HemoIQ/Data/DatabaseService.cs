using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using HemoIQ.Data.Repositories;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data
{
    /// <summary>
    /// Full CRUD layer over hemoiq.db (mirrors database.py). A partial class: each area is in its own
    /// DatabaseService.&lt;Area&gt;.cs file, and each area has a narrow interface in
    /// <see cref="Repositories"/> for classes that need only that area.
    /// </summary>
    public partial class DatabaseService : IDisposable,
        ISpecimenRepository, IPatientRepository, IPanelRepository, IReactionRepository,
        IAnalysisRepository, IRuleRepository, IAuditLog, IUserRepository
    {
        private readonly SqliteConnection _conn;

        public string DbPath { get; }

        public string ArtifactDirectory =>
            Path.Combine(Path.GetDirectoryName(DbPath) ?? ".",
                Path.GetFileNameWithoutExtension(DbPath) + "-artifacts");

        public DatabaseService(string? dbPath = null)
        {
            DbPath = dbPath ?? DefaultDbPath();
            _conn = new SqliteConnection($"Data Source={DbPath};Pooling=False");
            _conn.Open();
            EnableForeignKeys();
            ApplyMigrations();
            DeactivateExpiredSpecimens();
            DeactivateExpiredPanels();
        }

        private static string DefaultDbPath()
        {
            // ANTIBODY_PANELS_DB is the variable name used before the rename to HemoIQ.
            var envPath = Environment.GetEnvironmentVariable("HEMOIQ_DB");
            if (string.IsNullOrEmpty(envPath))
                envPath = Environment.GetEnvironmentVariable("ANTIBODY_PANELS_DB");
            if (!string.IsNullOrEmpty(envPath))
                return envPath;

            // Prefer an existing database beside the executable (dev / portable runs).
            var exeDir = AppDomain.CurrentDomain.BaseDirectory;
            foreach (var name in new[] { AppDataPaths.DatabaseFileName }.Concat(AppDataPaths.LegacyDatabaseFileNames))
            {
                var local = Path.Combine(exeDir, name);
                if (File.Exists(local))
                    return local;
            }

            // Installed / first-run: store user data in AppData (Program Files is not writable).
            var appData = AppDataPaths.Root;
            Directory.CreateDirectory(appData);
            return Path.Combine(appData, AppDataPaths.DatabaseFileName);
        }

        private void EnableForeignKeys()
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "PRAGMA foreign_keys = ON;";
            cmd.ExecuteNonQuery();
        }

        /// <summary>Data changes need a registered user who may record results, once users are registered.</summary>
        private void EnsureCanRecord() => Services.AccessControl.Demand(this, Services.Permission.RecordResults);

        // ── Readers ───────────────────────────────────────────────────────────

        private static Specimen ReadSpecimen(SqliteDataReader r) => new Specimen
        {
            AccessionNumber = r.GetString(r.GetOrdinal("accession_number")),
            Type = r.GetString(r.GetOrdinal("type")),
            ExpirationDate = r.IsDBNull(r.GetOrdinal("expiration_date")) ? null : r.GetString(r.GetOrdinal("expiration_date")),
            CreatedDate = r.GetString(r.GetOrdinal("created_date")),
            ReactionsUpdatedAt = SafeGetString(r, "reactions_updated_at"),
            LastAnalyzedAt = SafeGetString(r, "last_analyzed_at"),
            IsActive = SafeGetInt(r, "is_active", 1) != 0,
            Notes = SafeGetString(r, "notes"),
            Phenotype = SafeGetString(r, "phenotype"),
            Genotype = SafeGetString(r, "genotype"),
            PreviousAntibodies = SafeGetString(r, "previous_antibodies"),
            DatResult = SafeGetString(r, "dat_result"),
            TransfusionStatus = TransfusionStatus.Normalize(SafeGetString(r, "transfusion_status")),
            LastTransfusionDate = SafeGetString(r, "last_transfusion_date"),
            TransfusionProducts = SafeGetString(r, "transfusion_products"),
            TransfusionUnits = int.TryParse(SafeGetString(r, "transfusion_units"), out var units) ? units : null,
            DatIgg = SafeGetString(r, "dat_igg"),
            Mrn = SafeGetString(r, "mrn"),
            SourceAccession = SafeGetString(r, "source_accession"),
            CollectedAt = SafeGetString(r, "collected_at"),
            Collector = SafeGetString(r, "collector"),
            CollectionLocation = SafeGetString(r, "collection_location"),
            OrderingLocation = SafeGetString(r, "ordering_location"),
            OrderingProvider = SafeGetString(r, "ordering_provider"),
            EncounterNumber = SafeGetString(r, "encounter_number"),
            PregnancyStatus = PregnancyStatus.Normalize(SafeGetString(r, "pregnancy_status")),
            PregnancyEndDate = SafeGetString(r, "pregnancy_end_date"),
            RhigDate = SafeGetString(r, "rhig_date"),
            ReceivedAt = SafeGetString(r, "received_at"),
            DatC3 = SafeGetString(r, "dat_c3"),
            Hemolysis = Services.SpecimenHemolysis.Normalize(SafeGetString(r, "hemolysis")),
            FinalAntibodies = SafeGetString(r, "final_antibodies"),
            FinalComment = SafeGetString(r, "final_comment"),
            IdentifiedBy = SafeGetString(r, "identified_by"),
            IdentifiedAt = SafeGetString(r, "identified_at"),
            ReviewedBy = SafeGetString(r, "reviewed_by"),
            CancelledAt = SafeGetString(r, "cancelled_at"),
            CancelReason = SafeGetString(r, "cancel_reason"),
            ReviewedAt = SafeGetString(r, "reviewed_at"),
        };

        private static Panel ReadPanel(SqliteDataReader r) => new Panel
        {
            PanelId = r.GetInt32(r.GetOrdinal("panel_id")),
            Name = r.GetString(r.GetOrdinal("name")),
            LotNumber = r.IsDBNull(r.GetOrdinal("lot_number")) ? null : r.GetString(r.GetOrdinal("lot_number")),
            Vendor = r.IsDBNull(r.GetOrdinal("vendor")) ? null : r.GetString(r.GetOrdinal("vendor")),
            NumCells = r.GetInt32(r.GetOrdinal("num_cells")),
            StartCell = SafeGetInt(r, "start_cell", 1),
            ExpirationDate = r.IsDBNull(r.GetOrdinal("expiration_date")) ? null : r.GetString(r.GetOrdinal("expiration_date")),
            IncludeAc = r.GetInt32(r.GetOrdinal("include_ac")) != 0,
            IsActive = SafeGetInt(r, "is_active", 1) != 0,
            CatalogNumber = SafeGetString(r, "catalog_number"),
            ProductLine = SafeGetString(r, "product_line"),
            EnzymeTreated = SafeGetInt(r, "enzyme_treated") != 0,
            SourceUrl = SafeGetString(r, "source_url"),
            SourceFormat = SafeGetString(r, "source_format"),
            ImportedAt = SafeGetString(r, "imported_at"),
            SourceSha256 = SafeGetString(r, "source_sha256"),
            SourceArtifactPath = SafeGetString(r, "source_artifact_path"),
            SpecialNotes = SafeGetString(r, "special_notes"),
        };

        private static PanelCell ReadPanelCell(SqliteDataReader r)
        {
            var cell = new PanelCell
            {
                Id = r.GetInt32(r.GetOrdinal("id")),
                PanelId = r.GetInt32(r.GetOrdinal("panel_id")),
                CellNumber = r.GetString(r.GetOrdinal("cell_number")),
                DonorId = SafeGetString(r, "donor_id"),
                RhPhenotype = SafeGetString(r, "rh_phenotype"),
                SpecialTypes = SafeGetString(r, "special_types"),
            };
            foreach (var ag in AntigenConstants.Antigens)
            {
                var col = AntigenMapper.GetColumn(ag);
                var ordinal = r.GetOrdinal(col);
                if (r.IsDBNull(ordinal)) continue;
                var value = r.GetString(ordinal);
                if (AntigenConstants.IsTypedAntigenValue(value) ||
                    value == AntigenConstants.AntigenNotTested)
                    cell.Antigens[ag] = value;
            }
            return cell;
        }

        private static PanelRun ReadPanelRun(SqliteDataReader r)
        {
            var run = new PanelRun
            {
                RunId = r.GetInt32(r.GetOrdinal("run_id")),
                SpecimenId = r.GetString(r.GetOrdinal("specimen_id")),
                PanelId = r.GetInt32(r.GetOrdinal("panel_id")),
                Label = SafeGetString(r, "label") ?? string.Empty,
                CreatedDate = SafeGetString(r, "created_date") ?? string.Empty,
                PanelName = SafeGetString(r, "panel_name") ?? string.Empty,
            };
            var ctStr = SafeGetString(r, "cell_treatment") ?? "None";
            var stStr = SafeGetString(r, "serum_treatment") ?? "None";
            run.CellTreatment = Enum.TryParse<CellTreatment>(ctStr, out var ct) ? ct : CellTreatment.None;
            run.SerumTreatment = Enum.TryParse<SerumTreatment>(stStr, out var st) ? st : SerumTreatment.None;
            return run;
        }

        /// <summary>
        /// Reads a reaction from a result set that includes denormalized panel_run columns
        /// (specimen_id, panel_id, cell_treatment, serum_treatment).
        /// </summary>
        private static Reaction ReadReactionFull(SqliteDataReader r)
        {
            var rxn = new Reaction
            {
                ReactionId = r.GetInt32(r.GetOrdinal("reaction_id")),
                RunId = r.GetInt32(r.GetOrdinal("run_id")),
                CellNumber = r.GetString(r.GetOrdinal("cell_number")),
                IS = SafeGetString(r, "IS") ?? "NT",
                C37 = SafeGetString(r, "C37") ?? "NT",
                AHG = SafeGetString(r, "AHG") ?? "NT",
                CC = SafeGetString(r, "CC") ?? "NT",
                ExtraPhases = ExtraPhaseParser.Deserialize(SafeGetString(r, "extra_phases")),
                SpecimenId = SafeGetString(r, "specimen_id") ?? string.Empty,
                PanelId = SafeGetInt(r, "panel_id"),
            };
            var ctStr = SafeGetString(r, "cell_treatment") ?? "None";
            var stStr = SafeGetString(r, "serum_treatment") ?? "None";
            rxn.CellTreatment = Enum.TryParse<CellTreatment>(ctStr, out var ct) ? ct : CellTreatment.None;
            rxn.SerumTreatment = Enum.TryParse<SerumTreatment>(stStr, out var st) ? st : SerumTreatment.None;
            return rxn;
        }

        private static Rule ReadRule(SqliteDataReader r) => new Rule
        {
            RuleId = r.GetInt32(r.GetOrdinal("rule_id")),
            Name = r.GetString(r.GetOrdinal("name")),
            Description = r.IsDBNull(r.GetOrdinal("description")) ? null : r.GetString(r.GetOrdinal("description")),
            Antibody = r.GetString(r.GetOrdinal("antibody")),
            ExceptionAntigen = r.IsDBNull(r.GetOrdinal("exception_antigen")) ? null : r.GetString(r.GetOrdinal("exception_antigen")),
            HeterozygousOk = r.GetInt32(r.GetOrdinal("heterozygous_ok")) != 0,
            MinRuleoutCount = r.GetInt32(r.GetOrdinal("min_ruleout_count")),
            SeparationExempt = r.GetInt32(r.GetOrdinal("separation_exempt")) != 0,
            SeparationExemptFrom = r.IsDBNull(r.GetOrdinal("separation_exempt_from")) ? null : r.GetString(r.GetOrdinal("separation_exempt_from")),
        };

        // ── Helpers ───────────────────────────────────────────────────────────

        private void ExecNonQuery(string sql)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }

        private static IEnumerable<string> GetAllAntigenColumns(Func<string, string> transform)
        {
            foreach (var ag in AntigenConstants.Antigens)
                yield return transform(AntigenMapper.GetColumn(ag));
        }

        private static string? SafeGetString(SqliteDataReader r, string col)
        {
            try
            {
                var ord = r.GetOrdinal(col);
                return r.IsDBNull(ord) ? null : r.GetString(ord);
            }
            catch { return null; }
        }

        private static int SafeGetInt(SqliteDataReader r, string col, int defaultValue = 0)
        {
            try
            {
                var ord = r.GetOrdinal(col);
                return r.IsDBNull(ord) ? defaultValue : r.GetInt32(ord);
            }
            catch { return defaultValue; }
        }

        private int _savepointDepth;

        /// <summary>
        /// Runs <paramref name="body"/> as one unit: every write it makes, audit entries
        /// included, is kept only if it returns normally, and is rolled back if it throws.
        /// Uses SQL savepoints, so existing methods need no transaction object and calls
        /// may nest. The exception is rethrown after the rollback.
        /// </summary>
        public void RunInTransaction(Action body)
        {
            var name = $"sp_{++_savepointDepth}";
            try
            {
                ExecNonQuery($"SAVEPOINT {name}");
                try
                {
                    body();
                }
                catch
                {
                    ExecNonQuery($"ROLLBACK TO {name}");
                    ExecNonQuery($"RELEASE {name}");
                    throw;
                }
                ExecNonQuery($"RELEASE {name}");
            }
            finally
            {
                _savepointDepth--;
            }
        }

        /// <summary><see cref="RunInTransaction(Action)"/> for work that returns a value.</summary>
        public T RunInTransaction<T>(Func<T> body)
        {
            T result = default!;
            RunInTransaction(() => { result = body(); });
            return result;
        }

        public void Dispose() => _conn?.Dispose();
    }
}
