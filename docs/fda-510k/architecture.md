# System and software architecture

```mermaid
flowchart LR
  ui[WPF Views and ViewModels] --> svc[Services]
  svc --> db[DatabaseService: SQLite file or shared SQL Server]
  svc --> settings[settings.json]
  svc --> logs[AppLog files]
  analyzer[AntibodyAnalyzer] --> db
  analyzer --> snap[analysis_snapshots]
  db --> audit[audit_events]
```

## Layers

- **Views / ViewModels:** WPF tabs (Worklist through Rules) and dialogs.
- **Services:** `AntibodyAnalyzer`, `ReportService`, `SettingsService`, `SoftwareIdentity`, `AppLog`, seeders, vendor import.
- **Data:** `DatabaseService` — schema, migrations, audit, snapshots, lock checks.
- **Models:** specimens, panels, reactions, analysis DTOs, `RecordLockedException`.

## Safety-related modules

- Identification engine: [AntibodyAnalyzer.cs](../../HemoIQ/Services/AntibodyAnalyzer.cs)
- Confirmation / lock: [DatabaseService.cs](../../HemoIQ/Data/DatabaseService.cs), [AnalysisViewModel.cs](../../HemoIQ/ViewModels/AnalysisViewModel.cs)
- Labeling: [SoftwareIdentity.cs](../../HemoIQ/Services/SoftwareIdentity.cs), [ReportService.cs](../../HemoIQ/Services/ReportService.cs)

## Data stores

SQLite file with foreign keys enabled, or a shared SQL Server database created by `SqlServerSchema` (same tables and columns, checked by `SchemaParityTests`; binary collation so antigen names stay case-sensitive). Audit table is append-only (no delete API). Analysis snapshots cascade-delete with the specimen.

On a shared database, `record_leases` records which workstation holds each investigation and its revision. Every specimen writer calls `GuardSpecimenWrite` first (enforced by `SpecimenWriteGuardTests`), which refuses a change while another workstation holds the investigation or when the change would be based on an out-of-date screen. Panels, patients and rules are held explicitly while a workstation has one open for editing (`TryHoldForEditing`, renewed every minute, lapsing after 3 minutes without renewal); other workstations show the record read-only, and every panel, patient and rule writer calls `GuardRecordWrite` first (enforced by `EditHoldTests`), which refuses the change while another workstation holds the record or when a lapsed hold would overwrite a newer change. Lab-wide Preferences (`lab_settings`) are versioned; a concurrent save is refused rather than merged.

## External interfaces

Optional vendor HTTPS clients under `HemoIQ/Services/Vendors`.
