# HemoIQ developer conventions

Rules that keep analysis correct and records traceable. Each rule has an automated test or a
documented reason.

## Antigen and antibody names are case-sensitive

K and k, C and c, E and e, and S and s are different antigens, and their antibodies are different
antibodies. Iterations 107 and 114 found eleven places that compared or keyed these names
ignoring case. Each one silently merged two antigens: rule-out counts, conflicting cells, lot
comparisons, the import schema check, and Final ID entries.

- **Antibody names:** compare with `RuleoutPolicy.SameAntibody(a, b)`. It accepts "Anti-" or "anti-"
  and compares the antigen exactly. `PatientHistory.AntibodyKey` gives the normalized key
  (`"anti-" + antigen`).
- **Antigen names:** compare, key dictionaries and build sets with `StringComparer.Ordinal`.
- **Case-insensitive is fine** for sorting, the "anti-" prefix, cell numbers, phase names, vendor
  names, file names and SQL column names.
- **Guard:** `AntigenCaseGuardTests` scans the source. A case-insensitive comparison on a line
  that mentions antigens or antibodies fails the build unless it is in the test's reviewed list
  with a reason. Prefer fixing the comparison over adding an entry.

## Dates are stored as Gregorian text

- Dates are stored as `yyyy-MM-dd` and times as `yyyy-MM-dd HH:mm`, and they are compared as
  text.
- `AppCulture.Apply()`, called first in `App.OnStartup`, keeps the user's culture for language
  and numbers but forces the Gregorian calendar and ":" as the time separator. Without it, a
  Thai Buddhist or Um al-Qura workstation stores year 2569 or 1448, and a Finnish one stores
  "10.30".
- Prefer `CultureInfo.InvariantCulture` when formatting a stored date in new code.
  `AppCultureTests` checks the normalization and that startup applies it.

- Numbers written to files (CSV exports, the Preferences export) use `CultureInfo.InvariantCulture`,
  so they have a decimal point under every regional setting. Typed decimals go through
  `LabSettings.TryParseDecimal`, which accepts "0.70" or "0,70". `CommaDecimalCultureTests` runs
  the exports under German settings.

## Clinically important changes are audited, never silent

- Each specimen, patient, rule and settings change goes through a `DatabaseService` method. The
  method validates the value and calls `AppendAudit(action, entity, id, reason, beforeJson,
  afterJson)`.
- A save that changes nothing writes no audit entry.
- **Guard:** `AuditCoverageGuardTests` scans `DatabaseService`. A method that runs UPDATE, DELETE
  or INSERT must call `AppendAudit` or be on the test's reviewed list with a reason, such as
  derived analysis output, a timestamp, or a helper whose callers audit.
- Specimen fields lock after a confirmed identification (`EnsureSpecimenUnlocked`).
- Panel typing behind a confirmed identification changes only through `SavePanelCellEdits`, which
  requires a reason and audits the change. The direct writers (`UpdatePanelCell`,
  `UpdatePanelCellAntigen`, `UpdatePanelCellMetadata`, `DeletePanelCells`, `ReplacePanelCells`,
  `CopyPanelCells`) refuse such a panel. They stay available for new panels, imports and seed data.
- Rules and lab-wide Preferences are audited, and changing them marks open analyses stale
  (`AnalysisCurrency`, `LastAnalysisConfigurationChange`).

## Imports preview before they write

- Panel, rule and Preferences imports follow the same steps: parse, validate, preview, explicit
  confirmation, then one transaction (`RunInTransaction`).
- Invalid values are refused with a reason, never clamped silently.
- Imports never delete records that are missing from the file.

## Schema changes

- Add columns with `GetColumnNames` plus `ALTER TABLE ... ADD COLUMN` in the `Migrate*` methods.
- Add a `CHECK` constraint where the value set or length is fixed.
- New columns go at the end of the table, because the archive copies tables with `SELECT *`.

## Dialog layout

- The Specimen dialog uses fixed-height tabs. `SpecimenDialogSectionsTests.EveryTab_FitsWithoutClipping`
  renders the dialog off-screen and fails if a tab's fields need more height than the tab has.
- The Specimen tab is nearly full: there is room for only about one more 36 px row. Put new
  inputs beside related ones, as was done for encounter and sex, or on another tab.

- The Preferences dialog sizes itself to its content, but is capped at the screen's working area.
  Its settings scroll while the button row stays docked at the bottom.
  `SettingsDialogLayoutTests` checks that Save stays visible at a 420 px limit.

- `DialogHeightGuardTests` shows each dialog off-screen and fails if its natural height exceeds
  728 px, the work area of a 1366×768 screen, unless the dialog scrolls and caps itself. When
  adding a dialog, add it to that test.

## Two database providers

`DatabaseService` runs on a local SQLite file (the default) or a shared SQL Server database
(`DatabaseTarget`, `%ProgramData%\HemoIQ\database.json` or `HEMOIQ_SQLSERVER`).

- **Write SQLite-style SQL once.** Commands come from `NewCommand()`; parameters are added with
  `cmd.AddParam("$name", value)`. On SQL Server, `SqlServerDialect` rewrites `$name`, `LIMIT`,
  `COLLATE NOCASE`, `CAST`, `length()` and `last_insert_rowid()`, and the reader returns SQLite's
  types (whole numbers as `long`).
- **Statements that mean something different** (upserts, `INSERT OR IGNORE/REPLACE`) are written for
  each provider with `Sql(sqlite, sqlServer)`. A SQLite-only statement that reaches SQL Server throws
  `NotSupportedException` instead of being guessed at. Don't use `EXISTS (...)` as a selected value;
  use `CASE WHEN EXISTS (...) THEN 1 ELSE 0 END`.
- **Schema changes go in both places.** Add the SQLite migration as before, add the column to
  `SqlServerSchema`, raise `SqlServerSchema.CurrentVersion` and add the upgrade step.
  `SchemaParityTests` fails until both have it. Text columns on SQL Server use the binary collation
  so K and k stay different (`SqlServerDialectTests`).
- **Every change to an investigation calls `GuardSpecimenWrite`**, directly or through
  `EnsureSpecimenUnlocked`, before it writes. It refuses the write while another workstation holds
  the investigation, or when someone saved a newer revision after this workstation opened it.
  `SpecimenWriteGuardTests` fails on a specimen writer that skips it. Views call
  `NoteSpecimenOpened` when they load an investigation.
- **Every change to a panel, patient or rule calls `GuardPanelWrite` or `GuardRecordWrite`** before
  it writes; `EditHoldTests` fails on a writer that skips it (new records, `AddPanel` and `AddRule`,
  are listed there). A screen that lets the user change one takes the hold first with
  `EditHold.Begin`, reads the record again, shows it read-only (`ReadOnlyDialog.Apply`) when someone
  else holds it, and disposes the hold when the editor closes.
- **Moving a SQLite file to SQL Server** is `SqlServerMigration`: it copies every SQLite table except
  `record_leases`, in foreign-key order, with the same column names. A new table or column therefore
  moves without changes there, as long as `SqlServerSchema` has it too (`SchemaParityTests`).
  `SqlServerMigrationTests` fills a file with every seeder and compares analyses before and after.
- **File maintenance is SQLite only.** Purge, archive, restore and the size limit refuse on SQL Server.

## Tests

- Use `IsolatedDatabase` for anything that touches the database.
- Test classes run one at a time (`TestAssemblySettings.cs` turns off xUnit parallelization).
  `AppSettings.Current`, `AccessControl.CurrentLogin`, `SessionAccess.Current` and
  `AppDataPaths.RootOverride` are process-wide, and the analyzer reads the settings. Putting
  the writers in `[Collection("PersistentDatabase")]` was not enough: a collection only
  serializes its own members, so a reader outside it (for example `WarehouseAntigenTests`)
  still ran while a writer had `DefaultMinRuleoutCount` set to 3, and failed intermittently.
  Keep parallelization off until that state is no longer static.
- A test that changes shared settings restores them in `finally`.
- Set `HEMOIQ_TEST_SQLSERVER` (for example to `(localdb)\MSSQLLocalDB`) to run the whole suite
  against SQL Server: every `IsolatedDatabase` becomes a new, dropped-afterwards database. Tests of
  the SQLite file itself use `[SqliteOnlyFact]`; tests of shared-database behaviour use
  `[SqlServerFact]`. Two workstations in one test: `iso.OpenAnotherWorkstation()`.
- A test that downloads from a vendor website uses `[LiveVendorFact]`, not `[Fact]`. It is
  skipped unless `HEMOIQ_LIVE_TESTS=1`, so the ordinary run needs no internet and does not fail
  when a vendor moves a file. Run the live tests before a release and after changing a vendor
  source or the PDF parser. Don't hard-code a lot's PDF link; read the current one from the
  vendor's catalog page.
- Test the intermediate analysis (rule-out evaluations, conflicting cells, suggestions), not
  only the final answer.
