# System and software architecture

```mermaid
flowchart LR
  ui[WPF Views and ViewModels] --> svc[Services]
  svc --> db[DatabaseService SQLite file or shared SQL Server]
  svc --> settings[settings.json]
  svc --> logs[AppLog files]
  analyzer[AntibodyAnalyzer] --> db
  analyzer --> snap[analysis_snapshots]
  db --> audit[audit_events]
```

## Layers

- **Views / ViewModels:** WPF tabs (Worklist through Rules) and dialogs.
- **Services:** `AntibodyAnalyzer`, `ReportService`, `SettingsService`, `SoftwareIdentity`, `AppLog`, seeders, vendor import.
- **Data:** `DatabaseService` — schema, migrations, audit, snapshots, lock checks. One partial
  class split by area under `HemoIQ/Data/` (see below), with a narrow interface per area in
  `HemoIQ/Data/Repositories/`.
- **Models:** specimens, panels, reactions, analysis DTOs, `RecordLockedException`.

## Composition and shared state

[AppServices.cs](../../HemoIQ/AppServices.cs) is the composition root
(Microsoft.Extensions.DependencyInjection). `App.OnStartup` builds it once and resolves
`MainWindow`; it registers, all as singletons:

| Service | Implementation | Notes |
|---|---|---|
| `ISettingsProvider` | `AppSettings.Instance` (`SettingsProvider`, settings.json) | The `AppSettings.Current` facade reads the same instance |
| `ISessionContext` | `SessionContext` | Windows login used by permission checks and audit entries; cached `CanRecord` for the screens |
| `DatabaseService` and its eight repository interfaces | one object | Takes the session and settings |
| `AntibodyAnalyzer`, `ReportService` | | |
| `LisExportService` | | Subscribes to `DatabaseService.FinalIdentificationChanged` and writes HL7 ORU^R01 files when an outbound folder is set |
| `UpdateCheckService` | | Opt-in signed-manifest update check; owns its `HttpClient` |
| `MainViewModel` | | Creates the tab view models, passing the same services |

Each `DatabaseService` carries its own session (`DatabaseService.Session`), so `AccessControl` and
`SessionAccess` are stateless: they read the login from the database they are given. Tests give each
temporary database its own session. The remaining static facades (`AppSettings`, `SettingsService`)
hold no state of their own; `MutableStaticGuardTests` fails on any new mutable static.

## Threading

Slow, user-started work runs on a thread-pool thread and is awaited on the UI thread, which then
updates the screen: Run Analysis, Save & Analyze, Worklist refresh, Analytics refresh,
investigation search, report preview and CSV/PDF export, purge/archive/restore, vendor file
parsing and import, and the scheduled data-consistency check. View models show `IsBusy` /
`BusyText`, and the status bar shows an indeterminate progress bar with the text. Commands that
must not overlap are disabled while busy (`AsyncRelayCommand` cannot start twice). Exceptions are
rethrown on the UI thread, where they are handled as before (message box or the application's
unhandled-exception handler and AppLog).

`DatabaseService` serializes use of its one SQLite connection with a re-entrant gate: each
command holds it from creation to disposal (so a reader is read under it), and
`RunInTransaction` / `RunExclusive` hold it for their whole body, so a background write and a UI
read never run on the connection at once and no other thread's statement can land inside an open
savepoint. Purge and restore run under `RunExclusive`. `AntibodyAnalyzer` keeps working state in
fields, so screens call it through `AnalyzerCalls`, which takes the analyzer's lock.
`BackgroundWorkTests` hammers the connection from several threads.

## Safety-related modules

- Identification engine: [AntibodyAnalyzer.cs](../../HemoIQ/Services/AntibodyAnalyzer.cs), which runs the
  stages in [Services/Analysis](../../HemoIQ/Services/Analysis) (see the identification pipeline below)
- Confirmation / lock: [DatabaseService.Specimens.cs](../../HemoIQ/Data/DatabaseService.Specimens.cs), [AnalysisViewModel.cs](../../HemoIQ/ViewModels/AnalysisViewModel.cs)
- Audit log: [DatabaseService.Audit.cs](../../HemoIQ/Data/DatabaseService.Audit.cs)
- Schema migrations: [DatabaseService.Schema.cs](../../HemoIQ/Data/DatabaseService.Schema.cs)
- Labeling: [SoftwareIdentity.cs](../../HemoIQ/Services/SoftwareIdentity.cs), [ReportService.cs](../../HemoIQ/Services/ReportService.cs)

## Identification pipeline

`AntibodyAnalyzer.AnalyzeSpecimen` is a thin orchestrator. It creates one `AnalysisContext`
(specimen, reactions, runs and their treatment contexts, panel cells and names, rules, settings)
and runs the stages of `AnalysisPipeline.Stages` in order. Each stage implements
`IAnalysisStage` (`Name`, `Execute(context)`), reads the inputs and earlier outputs on the
context, adds its own outputs, and returns a one-line summary. The runner times each stage and
records an `AnalysisStageTrace` (order, stage, elapsed milliseconds, suspected antibodies before
and after, ruled-out count, summary) in `AnalysisResult.StageTrace`. The trace is diagnostic: it
is not serialized and is not part of the stored analysis snapshot.

The context holds its own copy of the lab settings (`LabSettings.Clone`), taken once when the run
starts. Every stage, the explanations, the likelihood error model and the stored snapshot read that
copy, never the shared `AppSettings.Current` object, so saving Preferences while an analysis runs
cannot give one run a mix of old and new values; the snapshot records exactly the values used. The
copy is returned as `AnalysisResult.SettingsUsed` (not serialized). Other long operations do the
same: a report (`ReportService`) and its analyses, the Worklist build, the study runner and the
self-test take one copy at their start.

A specimen may carry a per-analysis identification rule override (round 3 #31, table
`identification_rule_overrides`). `AntibodyAnalyzer` applies it to its copy of the settings before
the context is created (`IdentificationRuleOverrides.Apply`: only `IdentificationCellCount` and
`IdentificationRuleMode` change), passes the override on the context (`AnalysisContext.RuleOverride`)
so the stored rule trace records who set it, when and why; `AnalysisPipeline.Run` records the rule
used on the result (`IdentificationRuleOverrides.Record`).
The lab-wide settings are never changed. Analysis currency compares the snapshot with the current
settings with the override applied, so setting or clearing it makes the analysis stale.

Run-level evidence gates are shared on the context: `ExcludedFromOrdinaryScores` leaves a run out
of a specificity's scores (panreactive untreated run beside adsorption, prewarmed run for a cold
antibody, adsorbed aliquot expected to remove the antibody) and records why. Stages that only read
the assembled inputs (rule-out, scoring, second pass, identification rule, pattern, evidence,
combination, phase, dosage, treatment inference) can run on a hand-built context without a
database; the others read the specimen, patient and inventory from `DatabaseService`.

The pipeline was split out of the former 2,066-line analyzer without changing any result: the full
output of all 406 study scenarios and every seeded demo, clinical and workflow specimen was
compared byte for byte before and after. `AnalysisPipelineTests` checks that the stage order below
matches `AnalysisPipeline.Stages`.

| # | Stage | What it does |
|---|---|---|
| 1 | `InputAssembly` | Reads reactions, runs, panel typing and rules; builds each run's treatment context and the analyzed antigens. No reactions: empty result, pipeline stops. |
| 2 | `AdsorptionPairing` | Marks panreactive untreated runs paired with an adsorbed aliquot, so ordinary scores leave them out. |
| 3 | `Interference` | Before rule-outs and scoring (round 3 #23–#25): finds cold-autoantibody, rouleaux, HTLA and anti-CD38 pictures per run and publishes the interference model and the scoring view (`ScoringByRun`) that rule-out, scoring, identification-rule, residual and solver stages read. Set-aside cells read as not read (no conflict, no rule-out); an untreated run whose anti-CD38 panreactivity a DTT run resolves is left out. Each adjustment has a Preferences switch. |
| 4 | `RuleOut` | Counts nonreactive antigen-positive cells with the prewarm, serum-removal and destroyed-antigen gates and the dosage rule; builds rule-out evaluations with conflicting reactive cells. |
| 5 | `DosageEvidence` | Before scoring (round 3 #6, #7): for every antibody to an antigen with an antithetical partner, homozygous against heterozygous cells (distinct donors), untreated and ficin/papain runs apart, with a one-sided Mann–Whitney grade-trend test per phase. Publishes the dosage signature (reactive cells all homozygous, nonreactive cells all heterozygous; those heterozygous cells stop counting against the antibody in the score, the solver and the likelihood) and a per-antibody heterozygous false-negative rate that the solver, the likelihood and rule-out reconsideration read. |
| 6 | `CandidateScoring` | Fisher exact and pattern scores per antigen; suspected list (ruled-out antibodies excluded) and N + N cell counts. |
| 7 | `ResidualAntibodies` | Second pass on the cells the leading antibody cannot explain; proposes up to three antibodies as seeds for the solver (added directly only when the solver does not run). |
| 8 | `MultipleAntibodySolver` | Smallest set of antibodies (up to four, none ruled out) that explains every reactive cell, scored on unexplained cells, conflicting nonreactive cells, per-phase reaction strength with dosage, set size and small priors (antibody frequency, patient typing, compound Rh antigens last). Adds members not yet suspected and ranks suspected antibodies the set fully explains just below it (not excluded); compound Rh antigens (f, Ce, cE, CE, G) are ranked below a component that explains them. Round 3: up to 3 alternative sets; adds the residual proposals in a set of similar cost; probably-excluded antibodies at a penalty (reported, never added back); possibly masked antibodies by reaction strength; reactive autocontrol read on clean runs or as a baseline; haplotype-linked passengers ranked last with an "explained by" note. |
| 9 | `IdentificationRule` | Fails the identification rule when an antigen-positive cell that should react did not. Antigen-negative cells reacting because of another member of the solver's set are unavailable, not failures; records the cells still needed for the lab's rule; a possibly masked antibody does not meet it. An antibody whose every reactive antigen-positive cell is explained by other antibodies, and whose own antigen-positive cells were tested and did not react, is "not separately demonstrated" and does not meet it either (not ruled out). |
| 10 | `RuleoutReconsideration` | After the solver (round 3 #1): for every ruled-out antibody, the grade-aware likelihood ratio on the cells the solver's best set does not explain, with dosage rates, enzyme enhancement (#8), each donor once and rule-out quality. At the lab's threshold (Preferences; ten times it for an Excluded rule-out) the antibody is marked "ruled out, but evidence suggests a false-negative rule-out": it stays ruled out, returns to the suspected list below every antibody not ruled out, never meets the identification rule on this alone, and carries a retest recommendation. Replaces the old hard-coded gate in `CandidateScoring`. |
| 11 | `PatternMatching` | Matches and mismatches of reactive cells for antibodies not ruled out. |
| 12 | `SuspectedEvidence` | Supporting and conflicting reactive cells for each suspected antibody. |
| 13 | `AntibodyCombinations` | Pairs of suspected antibodies (and solver set members) that together explain the reactive cells; common pairs get a pattern check and a separation note. |
| 14 | `PhaseProbabilities` | Fisher and pattern score per interpretable phase. |
| 15 | `DosageEffects` | Reports a dosage effect for each suspected antibody from the dosage evidence of stage 5: the grade trend (p ≤ 0.05) or the dosage signature, with the panel's heterozygous false-negative rate. |
| 16 | `TreatmentInferences` | Reactivity lost on enzyme- or DTT-treated cells, consistent with a suspected antibody. A treated run with no untreated run on its own panel is paired with an untreated run on another panel (lot or vendor), cells matched by antigen profile (`CrossPanelTreatmentPairing`). |
| 17 | `LockCheck` | A storing run refuses a locked specimen (`RecordLockedException`). |
| 18 | `Coverage` | Clinically significant antigens not typed, and specificities the panels cannot type. |
| 19 | `AcsEvaluation` | All clinically significant antibodies ruled out, with exceptions. |
| 20 | `ResultAssembly` | Creates the `AnalysisResult` with the rule engine version, rule note and operator. |
| 21 | `PatientHistory` | Phenotype and history evidence: transfusion and transplant context, patient typing, earlier phenotype, prior antibodies, review notes. |
| 22 | `SpecialReactionNotes` | Weak, mixed-field and hemolysis grades, mixed-field autocontrol or DAT, eluate evidence. |
| 23 | `ReactionPatterns` | Panreactive, autoantibody, HTLA and similar patterns; HTLA titration and neutralization notes; copies the interference adjustments and adsorption assessments to the result, reports interference pictures, and flags a single unexplained reactive cell as a possible random false positive. |
| 24 | `MultipleAntibodySeparation` | Separation criterion for antibodies that meet the identification rule. |
| 25 | `SelectedCells` | Inventory cells that would resolve remaining candidates or fill a separation shortfall; full-expression cells that would confirm or overturn a doubtful rule-out, and cells lacking the masking antigens for a masked or not separately demonstrated antibody (round 3 #28). |
| 26 | `WorkupPlan` | Withdraws the panreactive tag when a small set explains the cells; cold reactivity removed by prewarm; low-incidence and high-prevalence workups; the 3 + 3 gap plan (cells needed and which inventory cells or selected-cell vials supply them); the possible / probable / meets-rule tier of every candidate (never confirmed). |
| 27 | `TreatmentComparisons` | Enzyme, DTT and adsorption comparisons (including cross-panel pairs matched by antigen profile, with per-antigen effect and match quality); the sorted score-exclusion notes. |
| 28 | `LikelihoodScoring` | Supporting evidence only: likelihood ratio and posterior per suspected antibody (error model in Preferences, priors in the embedded `antibody-priors.json`, the panel's heterozygous false-negative rate where the dosage evidence gives one) and the explicit identification-rule status; and the grade-aware "preponderance of evidence" likelihood of every candidate, ruled-out ones included (round 3 #19). Changes no verdict. |
| 29 | `Explanations` | Candidate explanations, each with a one-line plain-language reasoning (round 3 #29), and the ordered suggestion list. |
| 30 | `ClinicalWorkup` | Notes only (round 2 #11, #13, #15, #18, #20): anti-CD38 interference and DTT/K− guidance, warm-autoantibody adsorption plan and what each adsorbed aliquot rules out, eluate interpretation, evanescent antibodies in the patient's history, specimen age. Appended to the suggestions as WORKUP lines; changes no candidate, score or rule-out. |
| 31 | `Persist` | Storing run only: rule-outs, suspected antibodies and the analysis snapshot. |

The rule sandbox (`RuleSandbox`, Rules › Sandbox…) runs these stages without `Persist`, in a preview context, once with the stored rules and once with proposed rules substituted after `InputAssembly`; its only write is one `rule_sandbox_run` audit entry. Reference data used by stages 16 and 26 and by the genotype import and unit calculator are embedded JSON tables (`HemoIQ/Resources/Data`: ISBT allele catalog, antibody priors, antigen frequencies), each naming its source and version, validated at startup (`EmbeddedDataValidation`).

## Data stores

SQLite file with foreign keys enabled (the default), or a shared Microsoft SQL Server database (#44,
see [SQL_SERVER.md](../SQL_SERVER.md)). Audit table is append-only (no delete API). Analysis snapshots cascade-delete with the specimen.

### Database providers (#44)

`DatabaseService` works on a `DbConnection`: a `SqliteConnection` (default, unchanged behavior) or a
`SqlConnection` (Microsoft.Data.SqlClient), chosen at startup from `database.json`
(`DatabaseConnectionStore`: `HEMOIQ_DB_CONFIG`, then `%ProgramData%\HemoIQ`, then `%AppData%\HemoIQ`;
`HEMOIQ_DB` and an explicit path still mean a SQLite file). Most SQL is written once: on SQL Server
`SqlServerCommand` translates lexical differences (`$p` parameters, `last_insert_rowid()`, `LIMIT`,
`length`, `COLLATE NOCASE`) and refuses SQLite-only statements, and `SqliteCompatibleDataReader`
returns values as SQLite does (64-bit integers, doubles, text). Statements whose structure differs
(upserts, `INSERT OR IGNORE/REPLACE`, introspection, savepoints) are written for both with
`Sql(sqlite, sqlServer)`.

- **Schema:** `DatabaseService.SqlServerSchema.cs` holds a SQL Server migration list in lockstep with
  the SQLite list (same numbers and descriptions; `SqlServerProviderTests` checks it and compares the
  tables and columns of the two). The version is kept in a `schema_version` table; migrations run under
  the application lock `HemoIQ.schema`, so two workstations starting together cannot both upgrade.
  Text columns use a binary collation (case-sensitive, like SQLite: antigen K is not k); logins are
  case-insensitive in both.
- **Concurrency:** every write transaction (`RunInTransaction`, used by every audit entry) takes the
  exclusive application lock `HemoIQ.write` (`sp_getapplock`, transaction-owned, 30 s timeout), so
  writes from different workstations are serialized and the audit hash chain cannot fork.
  `audit_chain_head` holds the highest audit id issued, updated in the same transaction (SQL Server
  does not roll identity values back). Readers do not wait for writers when the database has
  `READ_COMMITTED_SNAPSHOT ON` (required by SQL_SERVER.md; HemoIQ logs a warning when it is off).
- **Optimistic concurrency (migration 9, both providers):** `specimens.row_version` and
  `panel_cells.row_version`, incremented by an update trigger. Confirm ID passes the version it read
  (`SetSpecimenFinalCall(expectedRowVersion)`) and panel typing saves check each cell's version inside
  the transaction (`SavePanelCellEdits`); a change made elsewhere raises `ConcurrencyConflictException`
  with what changed, and nothing is saved. Migration 11 adds the same column and trigger to patients,
  panels, panel_runs (also bumped by reaction changes), rules and users (round 2 #22).
- **SQLite-only features:** archives and training workspaces are always SQLite files (on SQL Server,
  purge copies rows into a new SQLite archive and restore copies them back,
  `DatabaseService.ArchiveSqlServer.cs`); scheduled backups do not run on SQL Server and the backup
  status says backups are the DBA's job.
- **Migration path:** Tools > Copy SQLite Data to SQL Server (`DatabaseCopyService`,
  `DatabaseService.ImportFromSqlite`): one transaction, `SqlBulkCopy` with ids kept, in foreign-key
  order; row counts and the audit chain verified before commit; audited in both databases.

### Persistence layer structure

`DatabaseService` owns the one SQLite connection. It is a partial class; each file holds one area:

| File (`HemoIQ/Data/`) | Area | Interface (`HemoIQ/Data/Repositories/`) |
|---|---|---|
| `DatabaseService.cs` | Connection, constructor, transactions (`RunInTransaction`), row readers, helpers | — |
| `DatabaseService.Schema.cs` | Table creation, numbered migrations, startup deactivation of expired records | — |
| `DatabaseService.Specimens.cs` | Specimens, final call, review, cancel, record lock | `ISpecimenRepository` |
| `DatabaseService.Patients.cs` | Patient records by MRN | `IPatientRepository` |
| `DatabaseService.Panels.cs`, `.Search.cs` | Panels, cells, antigen order, extra antigens, specimen-panel links, cell search | `IPanelRepository` |
| `DatabaseService.Reactions.cs` | Panel runs and reaction grades | `IReactionRepository` |
| `DatabaseService.Analysis.cs` | Suspected antibodies, rule-outs, snapshots, analysis currency | `IAnalysisRepository` |
| `DatabaseService.Rules.cs` | Rule-out rules | `IRuleRepository` |
| `DatabaseService.Audit.cs` | Audit log | `IAuditLog` |
| `DatabaseService.Users.cs` | Registered users | `IUserRepository` |
| `DatabaseService.Titers.cs` | Recorded antibody titers (`specimen_titers`) | `ITiterRepository` |
| `DatabaseService.Prenatal.cs` | Prenatal records (`prenatal_records`) | `IPrenatalRepository` |
| `DatabaseService.Competency.cs` | Competency records (`competency_records`), training-database marker | `ICompetencyRepository` |
| `DatabaseService.Worklist.cs` | Worklist items | — |
| `DatabaseService.Archive.cs` | Capacity, purge, archive, restore | — |
| `DatabaseService.ArchiveSqlServer.cs` | Archive and restore when the database is on SQL Server | — |
| `DatabaseService.Provider.cs`, `.SqlServerSchema.cs`, `.Concurrency.cs`, `.Copy.cs` | Provider selection and transactions, SQL Server migrations, row versions, copy from SQLite | — |

`DatabaseService` implements every interface. A class that needs one area can depend on its
interface (for example `AmendmentHistory` takes an `IAuditLog`, and `EncounterCheck` and
`PatientHistory` take an `ISpecimenRepository`); most callers still take `DatabaseService`.
`RepositoryInterfaceTests` keeps each interface in step with the public methods of its files.
The guard tests that read the source (`AuditCoverageGuardTests`, `RecordResultsPermissionTests`)
scan every `DatabaseService*.cs` file.

### Schema versioning

The schema version is stored in `PRAGMA user_version` (on SQL Server, the `schema_version` table). On open, `DatabaseService` applies each
numbered migration above the stored version in order, each in one transaction together with the
version update, and logs it; on a database that already had tables it is also audited
(`schema_migration`, with the version before and after). Migration 1 is the baseline and brings a
database from any release before versioning (version 0) to the current schema. Changes are added as
new numbered migrations; released migrations are never edited. `SchemaMigrationTests` checks
that old databases upgrade to the same schema as a new one.

## External interfaces

Optional vendor HTTPS clients under `HemoIQ/Services/Vendors`.

- **LIS (outbound, optional):** `Services/Lis/LisExportService` writes HL7 v2.5 ORU^R01 files to the
  Preferences outbound folder when an identification is confirmed or cleared (raised by
  `DatabaseService.FinalIdentificationChanged` after the change commits) and on demand from Reports.
  Files are written under a temporary name and renamed. Each message is audited by control id and
  file name, never content. A failed write never undoes the confirmation.
- **Update check (outbound, opt-in):** `Services/Updates/UpdateCheckService` GETs
  `release-manifest.json` and `.sig` over HTTPS, verifies the ECDSA P-256 signature with the public key
  in `ReleaseSigningKey`, and only shows a notice. It never downloads or installs anything.
- **Barcode images (local input):** `Services/Barcodes` decodes barcodes in antigram images and scanned
  PDFs (ZXing.Net) to prefill or cross-check a panel's lot and expiry.
