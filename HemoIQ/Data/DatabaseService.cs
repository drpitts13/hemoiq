using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using HemoIQ.Data.Providers;
using HemoIQ.Data.Repositories;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data
{
    /// <summary>
    /// Full CRUD layer over hemoiq.db (mirrors database.py). A partial class: each area is in its own
    /// DatabaseService.&lt;Area&gt;.cs file, and each area has a narrow interface in
    /// <see cref="Repositories"/> for classes that need only that area.
    /// <para>
    /// Thread safety: the one connection is never used by two threads at once.
    /// Every command is created through <see cref="CreateCommand"/>, which holds the connection gate
    /// (a re-entrant lock) until the command is disposed, so a reader is iterated under the gate too;
    /// <see cref="RunInTransaction(Action)"/> and <see cref="RunExclusive{T}(Func{T})"/> hold it for their
    /// whole body, so another thread can never slip a statement into an open savepoint. Background
    /// work (<see cref="RunAsync{T}(Func{DatabaseService, T})"/>) may therefore run while the UI thread
    /// reads: the two simply take turns.
    /// </para>
    /// <para>
    /// Providers (#44): a SQLite file (the default, unchanged) or a shared SQL Server database
    /// (<see cref="OpenConfigured"/>).
    /// The code works on ADO.NET base types; SQL that differs is written twice with <c>Sql(sqlite, sqlServer)</c>,
    /// and lexical differences are translated by <see cref="SqlServerSql"/>. See DatabaseService.Provider.cs.
    /// </para>
    /// </summary>
    public partial class DatabaseService : IDisposable,
        ISpecimenRepository, IPatientRepository, IPanelRepository, IReactionRepository,
        IAnalysisRepository, IRuleRepository, IAuditLog, IUserRepository, IDatabaseMaintenance,
        ITiterRepository, IPrenatalRepository, ICompetencyRepository, IClinicalWorkupRepository,
        IProficiencyRepository
    {
        private readonly DbConnection _conn;

        /// <summary>The connection gate; see the class remarks.</summary>
        private readonly object _gate = new();

        public string DbPath { get; }

        /// <summary>Who is using this database: the login permission checks and audit entries use.</summary>
        public ISessionContext Session { get; }

        /// <summary>The workstation settings this database reads (clinical settings, worklist thresholds).</summary>
        public ISettingsProvider Settings { get; }

        public string ArtifactDirectory => IsSqlServer
            ? SqlServerArtifactDirectory()
            : Path.Combine(Path.GetDirectoryName(DbPath) ?? ".",
                Path.GetFileNameWithoutExtension(DbPath) + "-artifacts");

        /// <param name="dbPath">The database file; the default location when null.</param>
        /// <param name="session">Who is using it; a new session for the signed-in Windows login when null.</param>
        /// <param name="settings">Workstation settings; <see cref="AppSettings.Instance"/> when null.</param>
        public DatabaseService(string? dbPath = null, ISessionContext? session = null, ISettingsProvider? settings = null)
        {
            Session = session ?? new SessionContext();
            Settings = settings ?? AppSettings.Instance;
            DbPath = dbPath ?? DefaultDbPath();
            _conn = new SqliteConnection($"Data Source={DbPath};Pooling=False");
            _conn.Open();
            EnableForeignKeys();
            Initialize();
        }

        /// <summary>The steps every constructor runs once the connection is open.</summary>
        private void Initialize()
        {
            ApplyMigrations();
            if (IsSqlServer) EnsureSqlServerAuditKey();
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
            if (IsSqlServer) return; // SQL Server always enforces foreign keys.
            using var cmd = CreateCommand();
            cmd.CommandText = "PRAGMA foreign_keys = ON;";
            cmd.ExecuteNonQuery();
        }

        /// <summary>Data changes need a registered user who may record results, once users are registered.</summary>
        private void EnsureCanRecord()
        {
            if (IsReadOnly)
                throw new InvalidOperationException("This database was opened read-only (export); nothing can be changed.");
            Services.AccessControl.Demand(this, Services.Permission.RecordResults);
        }

        // ── Readers ───────────────────────────────────────────────────────────

        private static Specimen ReadSpecimen(DbDataReader r) => new Specimen
        {
            RowVersion = SafeGetLong(r, "row_version"),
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

        private static Panel ReadPanel(DbDataReader r) => new Panel
        {
            PanelId = r.GetInt32(r.GetOrdinal("panel_id")),
            RowVersion = SafeGetLong(r, "row_version"),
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

        private static PanelCell ReadPanelCell(DbDataReader r)
        {
            var cell = new PanelCell
            {
                Id = r.GetInt32(r.GetOrdinal("id")),
                PanelId = r.GetInt32(r.GetOrdinal("panel_id")),
                CellNumber = r.GetString(r.GetOrdinal("cell_number")),
                DonorId = SafeGetString(r, "donor_id"),
                RhPhenotype = SafeGetString(r, "rh_phenotype"),
                SpecialTypes = SafeGetString(r, "special_types"),
                RowVersion = SafeGetLong(r, "row_version"),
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

        private static PanelRun ReadPanelRun(DbDataReader r)
        {
            var run = new PanelRun
            {
                RunId = r.GetInt32(r.GetOrdinal("run_id")),
                SpecimenId = r.GetString(r.GetOrdinal("specimen_id")),
                PanelId = r.GetInt32(r.GetOrdinal("panel_id")),
                Label = SafeGetString(r, "label") ?? string.Empty,
                RowVersion = SafeGetLong(r, "row_version"),
                CreatedDate = SafeGetString(r, "created_date") ?? string.Empty,
                PanelName = SafeGetString(r, "panel_name") ?? string.Empty,
            };
            var ctStr = SafeGetString(r, "cell_treatment") ?? "None";
            var stStr = SafeGetString(r, "serum_treatment") ?? "None";
            run.CellTreatment = Enum.TryParse<CellTreatment>(ctStr, out var ct) ? ct : CellTreatment.None;
            run.SerumTreatment = Enum.TryParse<SerumTreatment>(stStr, out var st) ? st : SerumTreatment.None;
            run.AdsorbingPhenotype = SafeGetString(r, "adsorbing_phenotype") ?? string.Empty;
            run.AdsorptionCompleteness = AdsorptionCompleteness.Normalize(SafeGetString(r, "adsorption_completeness"));
            return run;
        }

        /// <summary>
        /// Reads a reaction from a result set that includes denormalized panel_run columns
        /// (specimen_id, panel_id, cell_treatment, serum_treatment).
        /// </summary>
        private static Reaction ReadReactionFull(DbDataReader r)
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

        private static Rule ReadRule(DbDataReader r) => new Rule
        {
            RuleId = r.GetInt32(r.GetOrdinal("rule_id")),
            RowVersion = SafeGetLong(r, "row_version"),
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

        /// <summary>
        /// A command on the connection that holds the connection gate until it is disposed. Always
        /// create it with <c>using</c>, on the thread that disposes it.
        /// </summary>
        private DbCommand CreateCommand()
        {
            Monitor.Enter(_gate);
            try
            {
                return IsSqlServer
                    ? new GatedSqlServerCommand((Microsoft.Data.SqlClient.SqlConnection)_conn, _sqlTransaction, _gate)
                    : new GatedCommand((SqliteConnection)_conn, _gate);
            }
            catch
            {
                Monitor.Exit(_gate);
                throw;
            }
        }

        private sealed class GatedCommand : SqliteCommand
        {
            private object? _gate;

            public GatedCommand(SqliteConnection connection, object gate) : base(null, connection)
            {
                _gate = gate;
            }

            protected override void Dispose(bool disposing)
            {
                try
                {
                    base.Dispose(disposing);
                }
                finally
                {
                    var gate = Interlocked.Exchange(ref _gate, null);
                    if (gate != null && disposing && Monitor.IsEntered(gate))
                        Monitor.Exit(gate);
                }
            }
        }

        /// <summary>
        /// Runs <paramref name="body"/> holding the connection gate, so no other thread uses the
        /// database until it returns. For multi-step work that must see a consistent database.
        /// </summary>
        public T RunExclusive<T>(Func<T> body)
        {
            lock (_gate)
                return body();
        }

        /// <summary>
        /// Runs database work on a thread-pool thread. Each command still takes the connection gate,
        /// so the UI thread can keep reading meanwhile. Await it from the UI thread and update bound
        /// state after the await (the continuation returns to the dispatcher); exceptions surface at
        /// the await.
        /// </summary>
        public Task<T> RunAsync<T>(Func<DatabaseService, T> work) => Task.Run(() => work(this));

        /// <summary><see cref="RunAsync{T}(Func{DatabaseService, T})"/> for work without a result.</summary>
        public Task RunAsync(Action<DatabaseService> work) => Task.Run(() => work(this));

        private void ExecNonQuery(string sql)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }

        private static IEnumerable<string> GetAllAntigenColumns(Func<string, string> transform)
        {
            foreach (var ag in AntigenConstants.Antigens)
                yield return transform(AntigenMapper.GetColumn(ag));
        }

        private static string? SafeGetString(DbDataReader r, string col)
        {
            try
            {
                var ord = r.GetOrdinal(col);
                return r.IsDBNull(ord) ? null : r.GetString(ord);
            }
            catch { return null; }
        }

        /// <summary>A whole-number column, or null when it is missing or NULL.</summary>
        private static long? SafeGetLong(DbDataReader r, string col)
        {
            if (r is OrdinalCachingReader cached)
            {
                var ord = cached.TryGetOrdinal(col);
                return ord < 0 || r.IsDBNull(ord) ? null : r.GetInt64(ord);
            }
            for (var i = 0; i < r.FieldCount; i++)
                if (string.Equals(r.GetName(i), col, StringComparison.OrdinalIgnoreCase))
                    return r.IsDBNull(i) ? null : r.GetInt64(i);
            return null;
        }

        private static int SafeGetInt(DbDataReader r, string col, int defaultValue = 0)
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
            List<FinalIdentificationChangedEventArgs>? committed = null;
            lock (_gate)
            {
                RunInTransactionCore(body);
                if (_savepointDepth == 0 && _pendingIdentificationEvents.Count > 0)
                {
                    committed = new List<FinalIdentificationChangedEventArgs>(_pendingIdentificationEvents);
                    _pendingIdentificationEvents.Clear();
                }
            }
            // Raised only once the outermost transaction has committed, and outside the gate.
            if (committed != null)
                foreach (var e in committed) FinalIdentificationChanged?.Invoke(this, e);
        }

        private void RunInTransactionCore(Action body)
        {
            var name = $"sp_{++_savepointDepth}";
            var pendingAtStart = _pendingIdentificationEvents.Count;
            try
            {
                BeginSavepoint(name);
                try
                {
                    body();
                }
                catch
                {
                    // Changes rolled back here never happened: drop their notifications.
                    _pendingIdentificationEvents.RemoveRange(pendingAtStart, _pendingIdentificationEvents.Count - pendingAtStart);
                    RollbackSavepoint(name);
                    throw;
                }
                ReleaseSavepoint(name);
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

        /// <summary>
        /// Raised after an identification is confirmed or cleared (for example to send the result to the
        /// LIS). Inside <see cref="RunInTransaction(Action)"/> it is raised only after the outermost
        /// transaction commits. Handlers run on the thread that made the change and must not throw.
        /// </summary>
        public event EventHandler<FinalIdentificationChangedEventArgs>? FinalIdentificationChanged;

        private readonly List<FinalIdentificationChangedEventArgs> _pendingIdentificationEvents = new();

        private void OnFinalIdentificationChanged(FinalIdentificationChangedEventArgs e)
        {
            lock (_gate)
            {
                if (_savepointDepth > 0)
                {
                    _pendingIdentificationEvents.Add(e);
                    return;
                }
            }
            FinalIdentificationChanged?.Invoke(this, e);
        }

        public void Dispose()
        {
            lock (_gate)
                _conn?.Dispose();
        }
    }

    /// <summary>A confirmed identification was recorded or cleared.</summary>
    public sealed class FinalIdentificationChangedEventArgs : EventArgs
    {
        public FinalIdentificationChangedEventArgs(string accession, bool cleared, string? reason = null,
            string? previousAntibodies = null, string? previousIdentifiedBy = null)
        {
            Accession = accession;
            Cleared = cleared;
            Reason = reason;
            PreviousAntibodies = previousAntibodies;
            PreviousIdentifiedBy = previousIdentifiedBy;
        }

        public string Accession { get; }
        /// <summary>True when the identification was cleared (withdrawn); false when it was confirmed.</summary>
        public bool Cleared { get; }
        /// <summary>The reason given for a clear.</summary>
        public string? Reason { get; }
        /// <summary>For a clear: the identification that was withdrawn and who had confirmed it.</summary>
        public string? PreviousAntibodies { get; }
        public string? PreviousIdentifiedBy { get; }
    }
}
