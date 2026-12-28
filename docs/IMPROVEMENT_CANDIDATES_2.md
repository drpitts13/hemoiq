# HemoIQ: 50 candidate major improvements, round 2

Drafted 2026-12-28 after round 1 (`IMPROVEMENT_CANDIDATES.md`) was merged. None of these repeat round 1.
They come from the antibody study (`docs/antibody-study/report.md`: 267 correct, 111 partial, 28 missed),
the known limits of round 1, the gap matrix and the 510(k) documents. Pick items by number.
Effort: S = under a day, M = a few days, L = a week or more.

**Done (2026-12-28):** all 50 selected. Partial: 7 (Lewis secretor status not modelled), 28 (no public antigen-typing barcode format), 37 (automated UI Automation audit only; a person still has to run the Narrator/NVDA script), 49 (Stryker cannot build the WPF project; the analysis engine needs its own class library). Study after round 2: 309 / 416 correct, 86 partial, 21 missed (304 / 83 / 19 on the original 406).

## A. Identification accuracy (from the antibody study)

| # | Improvement | Why | Effort |
|---|---|---|---|
| 1 | Treat anti-f (and other compound Rh antigens such as Ce, rhi, G) as an explanation only when no single antigen explains the pattern, and never rank it above the antigen it is built from | Anti-f is ranked above the true anti-c/anti-e/anti-E in more than ten study cases · **Done** | M |
| 2 | Multiple-antibody solver: search for the smallest set of antibodies that explains every reactive cell, and stop calling a two-antibody pattern "panreactive" | Multiple-antibody cases (B1-26, B1-30, B2-07) are tagged panreactive and miss an antibody · **Done** | L |
| 3 | Grade-strength discrimination: use reaction strength per cell to separate two antibodies (e.g. strong anti-c vs weak anti-E) | Strength differences are the main way technologists split mixtures · **Done** | M |
| 4 | Selected-cell plan for 3 + 3: when a candidate lacks enough antigen-positive or negative cells, name exactly which shelf cells close the gap and how many | Most partials are "found but does not meet the 3 + 3 rule" · **Done** | M |
| 5 | High-prevalence antibody workup: when every cell reacts with a negative autocontrol, list the high-incidence antigens to test (k, Kpb, Lub, Yta, Vel...) with the rare-cell and patient-typing steps | High-incidence cases (B1-09, B3-10, B3-11) end as a pattern, not an antibody · **Done** | M |
| 6 | Low-incidence antibody handling: recognise a single reactive cell that carries a low-incidence antigen and recommend antigen-positive cells, without demanding 3 + 3 before reporting "probable" | Anti-Kpa, anti-Lua, anti-Cw cases stay partial · **Done** | M |
| 7 | Lewis and other cold antibody discrimination: weigh room-temperature vs AHG phase behaviour and Lewis secretor status | Anti-Lea + anti-Leb (B2-23) ranks anti-Fyb first · **Partial** (cold reactivity removed by prewarming is reported, and the solver weighs IS/RT against AHG grades per phase; Lewis secretor status is not modelled, and anti-Lea + anti-Leb (B2-23) still ranks anti-Fyb first) | M |
| 8 | Probable-vs-confirmed reporting tier, so a candidate that falls short of 3 + 3 is reported as "probable, needs selected cells" rather than unresolved | Matches how labs report interim results · **Done** | S |
| 9 | Study regression gate in CI: fail the build if correct cases drop or any "correct" case becomes partial | Protects accuracy as rules change · **Done** | S |
| 10 | Expand the antibody study with real-world-style difficult cases (warm autoantibody with underlying alloantibody, anti-D after RhIG, HTLA) | The study under-represents the hardest cases · **Done** (Batch 9; expected-partial cases documented in docs/antibody-study/report.md) | M |

## B. Clinical workflow

| # | Improvement | Why | Effort |
|---|---|---|---|
| 11 | Warm autoantibody workup: DAT, autocontrol, auto/allo-adsorption plan and tracking of adsorbed aliquots that can rule out | A common hard workup with no guided path | L · **Done** |
| 12 | RhIG (passive anti-D) assessment: RhIG dose date, expected titer and a "probably passive" flag | Prevents mis-reporting passive anti-D as alloimmune | M · **Done** |
| 13 | Anti-CD38 (daratumumab) interference workflow: flag the medication, suggest DTT-treated cells, document the result | Increasingly common panreactivity cause | M · **Done** |
| 14 | Transfusion recommendation output: required antigen-negative and special products (e.g. K−, E−, irradiated) per patient, carried forward to future specimens | The transfusion service needs the requirement, not just the antibody | M · **Done** |
| 15 | Antibody history card: persistent patient-level list of all antibodies ever identified, with evanescent antibodies (Kidd) highlighted | Kidd antibodies fall below detection and cause delayed reactions | M · **Done** |
| 16 | Second-technologist (dual) review of the reaction grid before analysis, with discrepancy highlighting | Catches transcription errors at the source | M · **Done** |
| 17 | Bench worksheet print: a printable grid with blank cells for manual grading, matching the panel layout | Many labs still read panels on paper first | S · **Done** |
| 18 | Specimen age and storage checks: warn when a sample is older than the lab's crossmatch window | Specimen validity rules | S · **Done** |
| 19 | Critical-result call log: who was notified of a new clinically significant antibody, when, and read-back | CAP requirement for critical values | S · **Done** |
| 20 | Eluate workflow polish: link eluate panels to DAT results and the recent transfusion, and suggest likely alloantibody vs autoantibody | Partial today (linking exists, interpretation does not) | M · **Done** |

## C. Platform, data and integration

| # | Improvement | Why | Effort |
|---|---|---|---|
| 21 | SQL Server live refresh: notify other workstations when a specimen or panel changes (polling the row version) | Round 1 left SQL Server without live refresh | M · **Done** |
| 22 | Optimistic concurrency for every edit, not just specimen confirm and panel typing | Round 1 detected clashes only in two places | M · **Done** |
| 23 | Keyed audit hash (HMAC with a key held by the Administrator, or anchored to an external timestamp) | Round 1's hash chain is unkeyed, so someone with database access could rebuild it | M · **Done** |
| 24 | In-app user accounts and roles independent of Windows logons, for shared bench PCs | UA-04; shared Windows logons hide who did what | L · **Done** |
| 25 | Part 11 electronic signature: signature manifest (name, date, meaning) on confirm and review, linked to the record | UA-03 | M · **Done** |
| 26 | HL7 inbound ADT/ORM: receive patient and order messages to create specimens automatically | Removes re-keying patient demographics | L · **Done** |
| 27 | FHIR R4 export (DiagnosticReport + Observation) alongside HL7 v2 | Newer LIS and EHR integrations prefer FHIR | M · **Done** |
| 28 | Read antigen typing from Ortho barcodes/QR when a format becomes available, and add Bio-Rad and Immucor sheet barcodes | Round 1 item 45 is partial | M · **Partial** |
| 29 | Vendor PDF antigram import (text extraction plus table detection), with the same review step as XLSX | Many vendors publish only PDF antigrams | L · **Done** |
| 30 | SQL Server backups from inside the app (BACKUP DATABASE with copy-only and verify) for labs without a DBA | Round 1 leaves SQL Server backups to the DBA | S · **Done** |
| 31 | Archive and restore for selected cells and competency records | Round 1 archives skip these deliberately; some labs need them | S · **Done** |
| 32 | Free-text de-identification with a reviewed allow-list and a manual redaction step before export | Round 1's de-identification is pattern-based only | M · **Done** |
| 33 | Command-line and scheduled exports (nightly CSV/Excel of the day's identifications) | QA staff want data without opening the app | S · **Done** |
| 34 | Read-only reporting database view (SQL views) for BI tools such as Power BI | Lab managers build their own dashboards | S · **Done** |

## D. User experience

| # | Improvement | Why | Effort |
|---|---|---|---|
| 35 | Finish localization: every view and dialog through `{loc:Str}`, plus a Spanish translation | Round 1 localized only the main window, Worklist, Home and buttons | L · **Done** |
| 36 | Dark-theme menus, context menus and scrollbars | Round 1 left them in the light Windows style | S · **Done** |
| 37 | Hands-on screen-reader session (Narrator and NVDA) and fixes for what it finds | Round 1 item 41 is partial | M · **Partial** |
| 38 | Guided first-run setup: lab name, roles, ACS antigens, report header, backup folder | New installs start with defaults nobody reviewed | M · **Done** |
| 39 | Inline "why" tooltips on every candidate and ruled-out cell, linked to the Explain Analysis text | Less tab switching during review | M · **Done** |
| 40 | Keyboard-only grading mode: type grades cell by cell like a spreadsheet with auto-advance | Faster data entry | S · **Done** |
| 41 | Touch-friendly layout for bench tablets (larger hit targets, grade picker) | Bench workstations are often touchscreens | M · **Done** |
| 42 | Notifications centre: one panel for expiring lots, overdue reviews, update available, backup failures | Alerts are spread across Home and dialogs | M · **Done** |
| 43 | Per-user layout memory: column widths, splitter positions, last tab, grid zoom | Small daily friction | S · **Done** |

## E. Quality, validation and operations

| # | Improvement | Why | Effort |
|---|---|---|---|
| 44 | UI automation tests (FlaUI) for the main paths: create specimen, enter grades, analyse, confirm, review | The gap analysis notes there is no UI automation | L · **Done** |
| 45 | Automated validation report: one command produces the IQ/OQ evidence package (test results, study score, hashes, versions) for a lab's validation file | Each lab must validate the installed version | M · **Done** |
| 46 | Installer smoke test in CI: install silently on the runner, launch with `--self-test`, uninstall | The installer itself is never tested | S · **Done** |
| 47 | Structured logging with rotation and a "send diagnostics" bundle (no PHI) | Support is hard without logs | S · **Done** |
| 48 | Performance budget tests: analysis of a 3-panel case under 1 s, Worklist load of 50k specimens under 2 s | Prevents slowdowns on large databases | S · **Done** |
| 49 | Mutation testing (Stryker.NET) on the analysis pipeline | Shows whether the tests would catch a wrong rule | M · **Partial** |
| 50 | Proficiency-testing (CAP survey) mode: enter the survey case, record the lab's answer, compare with the graded answer, keep the history | Labs report CAP surveys and track results | M · **Done** |
