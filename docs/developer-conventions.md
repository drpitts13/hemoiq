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
- **Guard:** `AuditCoverageGuardTests` scans every `DatabaseService*.cs` part file. A method that runs UPDATE, DELETE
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

- The schema is versioned with `PRAGMA user_version`. `DatabaseService.Migrations`
  (`DatabaseService.Schema.cs`) is a numbered list; on open, every migration above the
  database's version runs in order, each in its own transaction with the version update, and
  is written to the app log (and audited as `schema_migration` on a database that already had
  tables). `SchemaVersion` reports the database's version.
- **Add a new numbered migration for every schema change; never edit a migration that has been
  released.** A database that already ran it will not run it again, so an edit reaches only new
  databases and the two drift apart.
- Migration 1 is the baseline: the idempotent `CREATE TABLE IF NOT EXISTS`, `GetColumnNames`
  plus `ALTER TABLE ... ADD COLUMN`, and table-rebuild steps that ran on every start before
  versioning. It brings a database from any earlier release (version 0) to the current schema.
- **Guard:** `SchemaMigrationTests` checks that migrations are numbered 1..N, that a new database
  is at the highest number, and that hand-built old databases upgrade to exactly the schema of a
  new one. When you add a migration, add an old-shape case there if the change is not a plain
  added column.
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

## Composition root and shared state

- `HemoIQ/AppServices.cs` is the composition root. It registers the settings (`ISettingsProvider`),
  the session (`ISessionContext`), `DatabaseService` (and its repository interfaces, mapped to the
  same object), `AntibodyAnalyzer`, `ReportService`, `MainViewModel` and `MainWindow`.
  `App.OnStartup` builds it and resolves `MainWindow`. Add a new application-wide service there and
  take it as a constructor parameter; do not `new` it up inside another class.
- **No new mutable statics.** State that changes while the app runs lives on an instance that is
  registered in `AppServices` and passed in. A static field must be `readonly` (and its value
  must not be swapped), and a static property must not have a setter.
  **Guard:** `MutableStaticGuardTests` scans `HemoIQ/` and fails on a non-readonly static field or a
  static property with a setter, unless it is on the test's reviewed list with a reason (today: the
  Help window, and the test data-root override).
- The login is per database: `DatabaseService.Session` (an `ISessionContext`). `AccessControl` and
  `SessionAccess` are stateless and read it from the database they are given. Screens disable
  change commands with the injected session's `CanRecord`; the database still checks every write.
- `AppSettings.Current` and `SettingsService` remain as static facades because about 150 call
  sites use them (including the analyzer and view code with no constructor to inject into). They
  delegate to `AppSettings.Instance`, the same object registered as `ISettingsProvider`. New code
  should take an `ISettingsProvider`.
- The settings object is shared and the Preferences dialog changes it in place. An operation that
  reads settings more than once (an analysis run, a report, the Worklist build, the study) takes
  one copy with `LabSettings.Clone()` at its start and reads only that copy; pass the copy down to
  helpers (most take an optional `LabSettings`) instead of letting them read `AppSettings.Current`.

## Background work and threads

- Run slow user-started work off the UI thread: `await` a `Task.Run` (or `RunBusyAsync` in a view
  model, `DialogBusy` in a dialog) from the UI thread and update bound properties and
  `ObservableCollection`s only after the await. The work itself must not touch them.
- Show it: `RunBusyAsync`/`BeginBusy` set `IsBusy` and `BusyText` on the view model and, when
  passed `_main`, the status-bar indicator. Disable commands that must not overlap with
  `IsNotBusy`; use `AsyncRelayCommand` for async commands (it cannot start twice).
- Keep the synchronous method as well when tests call it (`Refresh`, `RunInvestigationSearch`);
  the command uses the `...Async` wrapper.
- `DatabaseService` is safe to call from any thread: each command holds the connection gate until
  it is disposed. Always create commands with `using var cmd = CreateCommand();` on the thread that
  disposes them, never `_conn.CreateCommand()`. Multi-step work that must not interleave with other
  threads goes in `RunInTransaction` or `RunExclusive`.
- `AntibodyAnalyzer` is not thread-safe; call it from screens through `AnalyzerCalls`.
- Do not swallow background exceptions: let them reach the await, where they are shown as before.

## Themes and colours

- Colours live only in `HemoIQ/Themes/Light.xaml`, `Dark.xaml` and `HighContrast.xaml`, which are
  generated from one table in `build/generate_themes.py`. To add or change a colour:
  1. Edit the table: key, role, Light, Dark and High contrast values.
  2. Run `python build/generate_themes.py HemoIQ/Themes`.
  3. Commit the regenerated files.
  The role (`BrushRole`) maps the key to a Windows system colour when Windows high contrast is on.
- In XAML use `{DynamicResource Key}`, never a colour literal. In code use
  `element.SetResourceReference(property, "Key")` or `Themes.ThemeBrush.Ref("Key")`. A view model
  that picks a colour exposes the key and the view binds it with `theme:ThemeBrush.Background`.
  `ThemeTests` fails on a literal in XAML or a fixed brush in view code. `Transparent` and the
  theme files are the only exceptions.
- Name keys by meaning (`Danger`, `RuledOutRowBackground`, `GradeFourBackground`), not by colour.
- Never let colour alone carry meaning. Pair it with text, a symbol or a tool tip.
- Text and background pairs must reach 4.5:1 in every theme. Add new pairs to `ContrastPairs` in
  `ThemeTests`.
- Light must look exactly as before. Dark and High contrast also merge `Themes/ControlStyles.xaml`,
  which re-templates buttons, combo boxes, tabs and grid headers, because the Windows templates fix
  light colours.
- Charts: call `Themes.ChartTheme.Apply(plot, this)` and take series colours from
  `ChartTheme.Series`. Re-render when the theme changes (`ChartTheme.RegisterTrackTheme`).

## Localization

- User interface strings are in `HemoIQ/Resources/Strings.resx` (neutral English). Every view and
  dialog uses them (round 2 #35). Name the key after where the string appears: the view or dialog
  (`Analysis_`, `Specimens_`, `PatientDialog_`, ...), or `Main_`, `Common_`, `Alert_`, `Prefs_`.
  Tool tips use `<Prefix>_Tip_...`; strings built in code use `<Prefix>_Msg_...`.
- In XAML use `{loc:Str Key}`, with `xmlns:loc="clr-namespace:HemoIQ.Localization"`. Inside a
  binding (`StringFormat`, `TargetNullValue`), where a markup binding cannot go, use
  `{x:Static res:Strings.Key}` with `xmlns:res="clr-namespace:HemoIQ.Resources"`.
- In code use `Strings.Key` (`using HemoIQ.Resources;`), or
  `Strings.Format(nameof(Strings.Key), args)` for a string with `{0}` placeholders. This covers
  message boxes, dialog titles, busy captions, status-bar text and control text set in code.
- After editing the resx, run `python build/generate_strings.py` to regenerate
  `Strings.Designer.cs`. `LocalizationTests` fails if the two disagree. The MSBuild resx
  generator does not run in the WPF markup pass, so the accessor is committed.
- Keep the access-key underscore (`_File`) and placeholders in every translation. Write plurals as
  two keys (`..._One`, `..._Many`).
- `LocalizationTests` fails on:
  - a literal `Content=`, `Header=`, `Text=`, `ToolTip=`, `Title=`, automation name or help text,
    style setter, `StringFormat` or `TargetNullValue` with words in any view or dialog;
  - an English literal in a `MessageBox.Show` call in UI code.
  Allowed literals are text without letters (`…`, `×`, `+`, numbers), antigen names, the phase
  column names `IS`, `37°C`, `AHG`, `CC`, `RT`, and the product name.
- Languages: English, **Spanish** (`Strings.es.resx`) and the pseudo-language.
  - The Spanish translation is a **draft machine translation**, shown in Preferences as
    "Español (borrador, sin revisar)". A fluent clinical reviewer must review it before any clinical
    use. Record the review here.
  - `LocalizationTests` checks that `Strings.es.resx` has every key with the same placeholders and
    access-key underscores, that every format string still formats, and that antigen, antibody,
    grade and standard names (anti-K, Fya, NT, AHG, HL7, ...) are left untranslated.
- To add a language:
  1. Copy `Strings.resx` to `Strings.<culture>.resx`, for example `Strings.de.resx`, and translate the values.
  2. Add the culture to `UiLanguages.All`, and to `UiLanguageScope.All` in the tests.
  3. Run the tests.
  The language is chosen in Preferences, per workstation, and applies without a restart. Strings
  built in code (message boxes, status text) follow from the next time they are shown.
- Check layout with the pseudo-language **qps-ploc** (Preferences > Language > Pseudo-localization).
  - It adds accents, brackets and about 30 % length, so untranslated or clipped text shows at once.
  - `LocalizationTests` checks that every key changes under pseudo-localization and keeps its
    placeholders and access key.
- Layout tests run in English, Spanish and pseudo-localization (`UiLanguageScope`):
  `DialogHeightGuardTests`, `ViewBindingTests`, `AccessibilityGuardTests` (accessible names and
  menu access keys) and `AutomationTreeAuditTests`. `TextClippingGuardTests` fails when a one-line
  text is wider than the fixed width it sits in. Give text buttons `MinWidth` (not `Width`), give
  label columns `Width="Auto" MinWidth="..."`, and let long captions wrap.
- **Clinical text stays English**, whatever the UI language:
  - antigen and antibody names;
  - grades and phase names;
  - rule-out reasons;
  - the Explain and Summary text and other analysis output;
  - reports (a clinical record: they stay English for now);
  - HL7, FHIR and CSV files and their headers, which other systems parse;
  - audit entries and audit action names;
  - database values;
  - application log messages;
  - help topics (the help stays English).
  These are regulated, case-sensitive terms (K is not k) that are checked against the validated
  English wording, printed in the patient record and exchanged with the LIS. A translation would need
  its own clinical review and validation. The UI language also never changes how dates and numbers
  are stored or parsed. That is `AppCulture`, which is separate.
- Still English in code, because it is built outside the UI layer: messages from services and the
  database (exception text shown in a message box, Worklist alert titles), analysis and report
  text, and file-dialog filters.

## Accessibility

- Every focusable input, list and grid needs an accessible name. Give each input a label and set
  `AutomationProperties.Name` (or `LabeledBy`) to the label text. Name a grid after what it lists.
  `AccessibilityGuardTests` walks every tab and dialog and fails on an unnamed control. When adding
  a dialog, add it to the list there, as for `DialogHeightGuardTests`.
- Every menu item needs an access key (`_`).
- No action may be mouse-only. A list or grid that opens a row on double-click sets
  `a11y:KeyboardActivation.EnterOpens="True"`
  (`xmlns:a11y="clr-namespace:HemoIQ.Accessibility"`).
- Text that changes to report progress or results is a live region:
  `Text="{Binding X, NotifyOnTargetUpdated=True}" a11y:LiveRegion.Setting="Polite"`.
- Prefer the inherited font size to a fixed `FontSize`, so the Windows text size applies
  (`Accessibility.TextScale`).
- See `docs/ACCESSIBILITY.md` for the keyboard map and the known gaps.

## Tests

- Use `IsolatedDatabase` for anything that touches the database. To act as a user, set the
  database's own session (`iso.As("tech", () => ...)` or `iso.Session.CurrentLogin`); there is no
  process-wide login to change.
- A test class that changes `AppSettings.Current` must be in `[Collection("PersistentDatabase")]`.
  Otherwise it runs in parallel with tests that read the settings.
- Test the intermediate analysis (rule-out evaluations, conflicting cells, suggestions), not
  only the final answer.
- Categories outside the default run: `UiAutomation` (`HemoIQ.UiTests`, FlaUI; set `HEMOIQ_UI_TESTS=1`
  on an interactive desktop), `Performance` (`PerformanceBudgetTests`; set `HEMOIQ_PERF_TESTS=1`; the
  budgets are in `PerformanceBudgets`, change one only with a reason) and `Study` (the full self-test).
  A UI test starts HemoIQ only through `HemoIQSession.Start`, which uses `--ui-test --database <temp>`
  and stops the process it started by its id. Never point a test at `%AppData%\HemoIQ`.

## Logging

- Log through `AppLog.Info/Warn/Error/Debug` or an injected `ILogger<T>` (Microsoft.Extensions.Logging;
  `AppServices` registers the factory). The sink is HemoIQ's own `RollingFileLoggerProvider`.
- Never put a patient field in a log call: no MRN, name, date of birth, accession, phenotype, genotype,
  comments or notes, not even in an interpolation hole. Log ids, counts and outcomes.
  **Guard:** `LogPrivacyGuardTests` scans every log call in `HemoIQ/`.
- The command line (`Services/LaunchOptions`) is parsed first in `App.OnStartup`: `--ui-test` (requires
  `--database` outside the user's data folder and moves the data root beside it), `--self-test`,
  `--validation-report`. Add a new mode there, with a test in `ValidationAndOperationsTests`.

## The build is strict and CI runs every test

- `Directory.Build.props` turns on nullable checking, the .NET analyzers and `TreatWarningsAsErrors` for
  every project. Fix a new warning rather than suppressing it; when a suppression is right, use a discard or
  a local `#pragma` with the reason on the same line. `RepositoryHygieneTests` fails if the setting is removed.
- `.github/workflows/ci.yml` builds in Release and runs the tests with coverage on every pull request and on
  main. Tests that reach public vendor websites carry `[Trait("Category", "Network")]` and run only on the
  weekly schedule or a manual run, so a vendor moving a file cannot fail a pull request.
- Coverage of `HemoIQ.Services` must stay at or above the minimum in the workflow
  (`build/Check-Coverage.ps1`). Run it locally with
  `dotnet test HemoIQ.slnx --filter "Category!=Network" --collect:"XPlat Code Coverage" --settings coverage.runsettings`.

## Releases

- Releases are built only by `.github/workflows/release.yml`, from a `v*` tag or a manual run. The
  version comes from the tag and is set as `Version`, `FileVersion` and `AssemblyVersion` on the
  build command line. `HemoIQ.csproj` keeps a development default. Do not hand-edit version numbers
  for a release.
- The workflow tests, publishes self-contained win-x64, builds the Inno Setup installer
  (`installer/HemoIQ.iss`), signs with `build/Sign-File.ps1` when `SIGNING_CERT_PFX_BASE64` and
  `SIGNING_CERT_PASSWORD` exist, writes and signs `release-manifest.json`
  (`build/Write-ReleaseManifest.ps1`, `MANIFEST_SIGNING_KEY`), checks it with
  `build/Verify-Release.ps1`, and attaches everything to a **draft** release. A person publishes it.
- Secrets reach tools only through environment variables. Never put one on a command line, in a
  file in the repository, or in a log. No private key or certificate is ever committed.
  `UpdateCheckTests.ShippedBuild_EmbedsNoPrivateKeyMaterial` checks `HemoIQ/` and `build/`.
- The update check trusts only manifests signed by the key whose public half is in
  `HemoIQ/Services/Updates/ReleaseSigningKey.cs`. Tests make their own key pair at run time. The
  release fixtures in `HemoIQ.Tests/TestData/SignedManifest` hold only a throwaway public key, and
  `.gitattributes` keeps their bytes unchanged.
- Step by step, including the secrets the owner must add: [RELEASING.md](RELEASING.md).

