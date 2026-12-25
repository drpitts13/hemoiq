# HemoIQ: 50 candidate major improvements

Drafted 2026-12-24 from a scan of the codebase (about 35k lines of C#, WPF on .NET 8, SQLite),
`ANTIBODY_ID_GAP_ANALYSIS.md`, and `docs/fda-510k/`. Pick items by number.
Effort: S = under a day, M = a few days, L = a week or more.

**Done (2026-12-24):** the quick (S) items — 6, 8, 9, 11, 16, 32, 35, 42, 46, 48, 49.

**Done (2026-12-25):** every other selected item. Partial: 22 (catalog adds to, not replaces, the older pattern rules), 41 (no hands-on screen-reader session yet; see docs/ACCESSIBILITY.md), 45 (lot/expiry only; antigen typing is not in the barcodes). Dropped: 13.

## A. Architecture and code health

| # | Improvement | Why | Effort |
|---|---|---|---|
| 1 | Split `DatabaseService` (4,823 lines, 138 public members) into repositories for specimens, panels, reactions, audit, rules and settings | One class owns all persistence, so it is hard to review and test | L · **Done** |
| 2 | Restructure `AntibodyAnalyzer` (2,066 lines) as a pipeline of stages (rule-out, scoring, dosage, patterns, phenotype) with a trace for each stage | Makes each clinical step testable and explainable on its own | L · **Done** |
| 3 | Versioned schema migrations (`PRAGMA user_version` plus numbered steps) to replace the ad-hoc `ALTER TABLE` checks | Gives a safe, auditable upgrade path for every database | M · **Done** |
| 4 | Dependency injection for services and view models; remove mutable statics such as `AccessControl.CurrentLogin` | Cleaner tests and no hidden global state | M · **Done** |
| 5 | Move database and analysis work off the UI thread (there is no `async` or `Task.Run` today), with busy indicators | Keeps the UI responsive on large databases | M · **Done** |
| 6 | Remove the unused MathNet.Numerics package (UA-01) and the Finder-style `* 2.cs` duplicates (UA-02) | Smaller SOUP list; less confusion | S · **Done** |
| 7 | Break up `ReactionsViewModel` (1,427 lines) and `AnalysisViewModel` (1,254 lines) | Maintainability | M · **Done** |
| 8 | Roslyn analyzers, `.editorconfig`, and nullable warnings treated as errors | Catches defects at build time | S · **Done** |

## B. Build, test and release

| # | Improvement | Why | Effort |
|---|---|---|---|
| 9 | GitHub Actions CI that builds and runs the full test suite on every PR (Windows runner) | There is no CI today | S · **Done** |
| 10 | Installer built in CI, with a signed executable and a SHA-256 release manifest | Reproducible, verifiable releases (510(k) DHF evidence) | M · **Done** |
| 11 | Code coverage (coverlet) with a minimum for `Services/` analysis code | Objective V&V evidence | S · **Done** |
| 12 | Opt-in update check against a signed release manifest | Labs stay on validated versions knowingly | M · **Done** |

## C. Security and compliance

| # | Improvement | Why | Effort |
|---|---|---|---|
| 13 | Encrypt the SQLite database at rest (SQLCipher, key protected by DPAPI) | PHI protection if the disk or a backup leaks | M · **Dropped** (owner decision, 2026-12-24) |
| 14 | Re-authenticate at confirmation and review (Windows credential prompt or PIN) | Moves the initials sign-off toward an electronic signature (UA-03) | M · **Done** |
| 15 | Tamper-evident audit log: a hash chain over `audit_events` plus a Verify Audit Log command | Proves the trail is unaltered | M · **Done** |
| 16 | Lock the session after a configurable period of inactivity | HIPAA workstation safeguard | S · **Done** |
| 17 | Configurable role/permission matrix, and a Medical Director role | The gap matrix notes roles are fixed | M · **Done** |
| 18 | Scheduled automatic backups with retention and a test restore | Disaster recovery | M · **Done** |
| 19 | De-identified case export for teaching and proficiency sharing | Share cases without PHI | M · **Done** |

## D. Clinical analysis

| # | Improvement | Why | Effort |
|---|---|---|---|
| 20 | Likelihood-ratio / Bayesian candidate scoring shown beside Fisher, with explicit 3 + 3 status per candidate | Clearer strength of evidence | L · **Done** |
| 21 | Cross-panel enzyme and DTT pairing (currently out of scope) | Real labs treat cells from a second panel | L · **Done** |
| 22 | Move the ISBT allele catalog to a data file and expand it (more RHD/RHCE/FY/JK/KEL variants) | Gap matrix repeats "more ISBT alleles later" | M · **Partial** (catalog is an embedded, versioned, validated data file with RHD/RHCE/KEL/FY/JK/MNS/DI/DO/CO/LU alleles; the older pattern rules and variant-risk notes still run first in code, and the catalog only adds antigens they do not predict, so existing predictions are unchanged) |
| 23 | Import molecular genotype reports (CSV) into structured patient genotype | Removes free-text typing for genotyped patients | M · **Done** |
| 24 | Antibody titer trending across a patient's specimens, with critical-titer alerts | Prenatal anti-D/anti-K monitoring | M · **Done** |
| 25 | Prenatal / HDFN workflow: gestational age, partner phenotype, critical titer thresholds | A common blood-bank workflow | L · **Done** |
| 26 | Antigen-negative unit calculator: expected compatible-donor frequency for the identified antibodies | Tells the transfusion service how many units to screen | M · **Done** |
| 27 | Visual exclusion matrix (candidates x cells heat map) on the Analysis tab | Faster review | M · **Done** |
| 28 | Selected-cell inventory across all active panels plus rare-cell vial tracking (count, expiry) | Recommendations use what is actually on the shelf | M · **Done** |
| 29 | Configurable reaction grade scale and custom method names (gap item) | Labs with different grading conventions | M · **Done** |
| 30 | Rule sandbox: run a proposed rule set against historical cases and show which results would change before activating | Safe rule governance | M · **Done** |

## E. Workflow and UI

| # | Improvement | Why | Effort |
|---|---|---|---|
| 31 | Dark and high-contrast themes | Bench lighting, accessibility | M · **Done** |
| 32 | Barcode-scanner input for accession, MRN and panel lot | Fewer transcription errors | S · **Done** |
| 33 | Command palette (Ctrl+K) to jump to any specimen, panel, tab or command | Speed | M · **Done** |
| 34 | Home dashboard: open investigations, overdue work, expiring lots, pending reviews | One-glance status | M · **Done** |
| 35 | Expiry notifications for panel lots and reagents (N days ahead) | Prevents using expired reagents | S · **Done** |
| 36 | Compare a patient's investigations side by side over time | Spot new antibodies | M · **Done** |
| 37 | Customizable report templates (lab header, logo, sections) | Labs need their own letterhead | M · **Done** |
| 38 | Pop-out antigram window for a second monitor | Bench ergonomics | M · **Done** |
| 39 | Undo/redo for unsaved reaction-grid edits | Fewer entry mistakes | M · **Done** |
| 40 | Localization infrastructure (resx) for UI strings | International labs | L · **Done** |
| 41 | Accessibility pass: automation properties, focus order, font scaling | Screen readers, Section 508 | M · **Partial** |
| 42 | Saved searches and worklist filters per user | Repeated daily queries | S · **Done** |

## F. Integration and data

| # | Improvement | Why | Effort |
|---|---|---|---|
| 43 | HL7 v2 / FHIR export of the final identification to the LIS | Removes re-keying into the LIS | L · **Done** |
| 44 | Shared multi-workstation database (server backend or locked network database) | Today it is single-workstation | L · **Done** |
| 45 | Decode Ortho Quick Antigram barcode/QR sheets to import panels | The data is in the barcodes; currently manual | M · **Partial** |
| 46 | Multi-sheet XLSX import (gap item) | Some vendors ship one lot per sheet | S · **Done** |
| 47 | Analytics: monthly antibody-prevalence trend charts and an Excel export | Quality management reporting | M · **Done** |
| 48 | Scheduled data-consistency report (today it runs only on Worklist refresh) | Finds problems without anyone opening the Worklist | S · **Done** |
| 49 | Record who received each issued report (gap item) | Amended-report notification trail | S · **Done** |
| 50 | Training / competency mode: known-answer cases, technologist accuracy scoring | CAP competency assessment | L · **Done** |
