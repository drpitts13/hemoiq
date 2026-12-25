# System and software architecture

```mermaid
flowchart LR
  ui[WPF Views and ViewModels] --> svc[Services]
  svc --> db[DatabaseService SQLite]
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

- Identification engine: [AntibodyAnalyzer.cs](../../HemoIQ/Services/AntibodyAnalyzer.cs)
- Confirmation / lock: [DatabaseService.Specimens.cs](../../HemoIQ/Data/DatabaseService.Specimens.cs), [AnalysisViewModel.cs](../../HemoIQ/ViewModels/AnalysisViewModel.cs)
- Audit log: [DatabaseService.Audit.cs](../../HemoIQ/Data/DatabaseService.Audit.cs)
- Schema migrations: [DatabaseService.Schema.cs](../../HemoIQ/Data/DatabaseService.Schema.cs)
- Labeling: [SoftwareIdentity.cs](../../HemoIQ/Services/SoftwareIdentity.cs), [ReportService.cs](../../HemoIQ/Services/ReportService.cs)

## Data stores

SQLite file with foreign keys enabled. Audit table is append-only (no delete API). Analysis snapshots cascade-delete with the specimen.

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
| `DatabaseService.Worklist.cs` | Worklist items | — |
| `DatabaseService.Archive.cs` | Capacity, purge, archive, restore | — |

`DatabaseService` implements every interface. A class that needs one area can depend on its
interface (for example `AmendmentHistory` takes an `IAuditLog`, and `EncounterCheck` and
`PatientHistory` take an `ISpecimenRepository`); most callers still take `DatabaseService`.
`RepositoryInterfaceTests` keeps each interface in step with the public methods of its files.
The guard tests that read the source (`AuditCoverageGuardTests`, `RecordResultsPermissionTests`)
scan every `DatabaseService*.cs` file.

### Schema versioning

The schema version is stored in `PRAGMA user_version`. On open, `DatabaseService` applies each
numbered migration above the stored version in order, each in one transaction together with the
version update, and logs it; on a database that already had tables it is also audited
(`schema_migration`, with the version before and after). Migration 1 is the baseline and brings a
database from any release before versioning (version 0) to the current schema. Changes are added as
new numbered migrations; released migrations are never edited. `SchemaMigrationTests` checks
that old databases upgrade to the same schema as a new one.

## External interfaces

Optional vendor HTTPS clients under `HemoIQ/Services/Vendors`.
