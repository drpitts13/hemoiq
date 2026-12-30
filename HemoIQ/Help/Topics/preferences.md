# Preferences

Open **Tools → Preferences** to set laboratory defaults. **Save** writes them to this computer. **Cancel** discards the dialog. **Help** opens this chapter.

On a small screen the settings scroll; **Save**, **Cancel** and the other buttons stay at the bottom of the window.

## Identity and thresholds

- **Lab name** and **Department** identify the laboratory on this workstation.
- **Score threshold** is the minimum combined score for the suspected list. The allowed range is 0.30 to 0.95. Type it with a decimal point or a decimal comma (0.70 or 0,70).
- **ID cell rule** is how many antigen-positive reactive cells and antigen-negative nonreactive cells are required before a row is marked as meeting the identification rule. AABB 3 + 3 is the usual standard. The Suspected Antibodies tab turns those rows green.
- **Multiple-Ab separation** applies when two or more antibodies are called together. It is the number of reactive cells each antibody needs that carry its antigen and are negative for every other called antigen. For anti-e, anti-f, and anti-Lea, that means reactive e+ f- Lea- cells, reactive e- f+ Lea- cells, and reactive e- f- Lea+ cells. The range is 0 to 5; 0 turns the check off, and the default is 1. An antibody known from patient history needs no cells of its own, and a rule on the Rules tab can exempt an antibody. This is a suggested criterion: HemoIQ warns but does not block.
- **ACS rule-outs** is how many times each clinically significant antibody must be ruled out before the application can suggest that all clinically significant antibodies are ruled out. The range is 1 to 5.
- **ACS antigens added** lists the antigens, beyond the fixed core, that the all-ruled-out result also covers:
  - The core, which cannot be removed, is D, C, c, E, e, K, k, Fya, Fyb, Jka, Jkb, S and s.
  - The default additions are Lea, Leb, M and N. Add others your procedure requires, such as P1 or Kpa, or clear the box to use the core only.
  - Names are case-sensitive and must be known antigens; an unknown name is refused when you save.
  - The analysis report lists the antibodies evaluated, the rule trace records the list, and changing it marks open analyses as stale.
- **Default rule-outs** is the minimum number of qualifying antigen-positive nonreactive cells required to rule out an antibody when no custom rule exists. The range is 1 to 5. A rule on the Rules tab overrides this for that antibody.

## Specimens and the database

- **Default specimen type** pre-selects serum, plasma, or eluate on a new specimen.
- **Specimen dating (days)** pre-fills expiration when you add a specimen. 0 leaves the date blank. Three days is a typical antibody workup dating interval.
- **Expiration warning (days)** is how far ahead the Worklist and the lists mark a specimen or panel as expiring.
- **Require supervisor review before an investigation is Completed** adds a sixth status step. After an identification is confirmed, a second person must record **Supervisor Review…** on the Specimens tab before the investigation counts as Completed. Until then it shows *Awaiting supervisor review* and appears on the Worklist.
- **Dating look-back (days)** is 1–365, default 90. A transfusion this recent before collection makes the specimen-dating check apply (collection + Specimen dating days).
- **RhIG passive window (days)** is 1–365, default 84 (12 weeks). Anti-D within this many days after the recorded RhIG date is flagged for review as possibly passive.
- **Critical titers** lists antibody=titer pairs, default `anti-D=16; anti-K=8`. A titer at or above it raises a **Critical titer** Worklist item and a specimen banner. Each value must be a power of two; blank means none. **Prenatal note below critical** and **Prenatal note at critical** (up to 300 characters) are the lab's follow-up notes in the prenatal assessment. Changes are audited (`update_titer_settings`). See Titers and prenatal assessment.
- **Turnaround threshold (days)** is 1–60, default 3. Open investigations older than this are listed as overdue on Analytics, and those still awaiting additional testing appear as **Overdue testing** on the Worklist.
- **Recent transfusion (days)** is 1–365, default 90. If the specimen is Transfused and its last transfusion is this many days or fewer before the specimen date, the serologic phenotype is treated as possible donor cells and is not used against an alloantibody. The value is saved with each analysis snapshot.
- **Max database size (MB)** warns when the database file reaches 80 percent of this size. The allowed range is 50 to 10240 MB. The warning can offer to open Purge Database.
- **Default initials** pre-fills **Initials** on Confirm ID. Confirming an identification updates this value to the initials you used.
- **Show inactive specimens and panels by default** turns on **Show Inactive** when those tabs open.

## Phases and the reaction grid

- **Hide ruled-out antigen columns on the Reactions tab** starts Reactions with **Hide ruled-out** checked.
- **Extra phases** adds optional columns after the classic IS / 37°C / AHG / CC grid. Leave the box blank to keep the classic grid.
- **RT**, **PEG**, **Gel**, and **Solid** are suggested columns. Gel, Solid, and PEG count as IAT-like evidence. You can also type custom names.
- **Titer grid (Dil1–Dil128)** adds serial-dilution columns. The last reactive tube is the titer endpoint. Dilution grades are not IAT, and they do not rule out or identify an antibody.
- **Grade scale** lists the grades offered on the Reactions grid, in order, separated by commas, for example `0, w+, 1+, 2+, 3+, 4+, NT`. Leave it blank for every built-in grade (0, w+, 1+ to 4+, MF, H, NT). Only built-in grades can be listed; 0 and NT must stay. A grade already used in saved reactions cannot be removed.
- **Grade synonyms** are extra words accepted when a grade is typed or pasted, as `word = grade` pairs separated by semicolons, for example `neg = 0; +/- = w+; P = 2+`. A one-character synonym also works as a grid key. A word that already means another grade (such as W, which is w+) or a grid key (N is NT, M is MF) cannot be given a different grade, and a word cannot mean two grades.
- **Method names** are the lab's names for the built-in phases and treatments, as `name = phase` pairs, for example `LISS-IAT = AHG; Enzyme panel = Ficin`. Phases are IS, C37 (37°C), AHG, CC, RT, PEG, Gel, Solid; treatments are Ficin, Papain, DTT, Prewarmed and the adsorptions. The names show on the Reactions grid and in **Add Run**. A name cannot be another phase's name, and each phase has at most one name.

The grade scale, synonyms and method names change entry and labels only. Grades are stored as the built-in values, and the analysis reads them as before, so these settings never make an analysis stale. Saving a change to them is recorded in the audit log.

Changes apply to the next analysis and to new specimens. They do not rewrite identifications you have already confirmed. Saving a new score threshold, ID cell rule, ACS rule-out count, default rule-out count, or extra-phase list marks each unconfirmed analysis stale until you run analysis again. The lab name, department, and specimen defaults do not.

## Users and roles

**Users & roles…** registers people by their Windows login, with initials, name, and a role:

| Role | Can also |
|---|---|
| Read-only | View specimens, panels, analyses, reports, Analytics and the audit log; print and export. Cannot change any laboratory data |
| Technologist | Everything not listed below: specimens, reactions, analysis, confirming an identification, cancelling, reports |
| Supervisor | Record supervisor review, clear a confirmed identification, reinstate a cancelled investigation, add, edit or delete analysis rules |
| Administrator | Everything a Supervisor can, plus change Preferences and manage users |

While **no user is registered**, everyone may do everything, as in earlier versions. Once the first user is saved, the rules apply to every Windows login. An unregistered login can then view but not change anything: it is treated like a Read-only user, so that every change is made by a registered person. To start, select **Use my login**, enter your initials, and save yourself as an **Administrator**. The first user must be an Administrator, the last active Administrator cannot be demoted or deactivated, and initials must be unique among active users.

The right end of the status bar shows who is signed in and their role, for example "Signed in: Tom Tech (TE) (Technologist)". When the session can only view (a Read-only user, or a login that is not registered), the label turns amber, reads "view only", and the buttons that change laboratory data are disabled. These buttons are Add, Edit, Delete, Attach and Cancel on Specimens; Add, Edit, Copy, Import, Activate and the extra-antigen buttons on Panels; Save, Clear, Fill negatives and the run buttons on Reactions; Confirm ID and Clear on Analysis; and Add, Edit, Delete and Import on Rules. Hover over the label for details. The label updates when you close Preferences, so a role change takes effect immediately.

When users are registered, the initials entered for a supervisor review must be the signed-in user's own. Every audit entry records the signed-in Windows login, and user changes are audited.

## Export and import

**Export…** saves the laboratory-wide Preferences, as last saved, to a JSON file. Use it to set up a second workstation the same way, or to keep a copy with your procedure documents. The file covers:
- lab name and department;
- probability threshold;
- identification, ACS, separation and default rule-out counts, and the ACS antigens added;
- default specimen type;
- expiration warning, specimen dating, transfusion window, dating look-back and RhIG window;
- supervisor review and turnaround threshold;
- extra phases;
- grade scale, grade synonyms and method names. An imported grade scale that would drop a grade used in this database's saved reactions is refused.

Personal and workstation settings are not included: default initials, Worklist filters, display toggles and the database size limit.

**Import…** reads such a file and changes nothing until you confirm:
1. HemoIQ lists each setting it would change, as old → new.
2. It also lists values it refuses, such as a count outside its allowed range, the wrong kind of value or a blank lab name, and names it does not transfer. Out-of-range values are refused, never adjusted.
3. When you confirm, the changes are applied and saved, and this window closes. Unsaved edits in the window are discarded.
4. Every import is written to the audit log. If analysis settings changed, open investigations analyzed before the import appear as **Stale analysis** on the Worklist, as after a manual change.
5. Importing needs the Administrator role once users are registered.

Analysis rules are exported and imported separately, on the Rules tab, or together with these Preferences (see below).

## Whole lab configuration

**Tools > Export Lab Configuration…** saves the rules and these Preferences together in one file. Analysis depends on both, so this is the safer way to set up a second workstation or restore one.

**Tools > Import Lab Configuration…** previews both sections, then applies them in one step:
- The preview shows the same rule and Preferences changes as the separate imports. It also lists your stored rules that are not in the file.
- If the file has any refused entry, nothing is applied, because a partial copy would not match the source configuration.
- You choose whether to keep or remove stored rules that are not in the file. Removing them makes your rules match the file exactly; each removal is audited.
- Everything is written together. If any part fails, for example because of a missing role, nothing changes.
- Importing needs the role for rule changes, and the Administrator role when Preferences change.

## Inactivity lock

**Lock after idle (minutes)** hides HemoIQ behind a lock screen after that many minutes without keyboard or mouse input (0 = never, the default; up to 240). The screens are hidden, not just covered, and change shortcuts are blocked until you choose **Unlock**. Unsaved reaction grades are kept. Tick **When the session locks, also lock Windows** so unlocking needs the Windows password. Changing either setting is recorded in the audit log (`update_session_lock`), and both transfer with the Preferences export. With HemoIQ accounts (see *Sign in*), **Unlock** asks for your HemoIQ password.

**Live refresh (seconds)** applies only to a shared SQL Server database: how often HemoIQ checks for changes made at other workstations, refreshes the open lists and shows a banner when the record you have open was changed (5–600 seconds, 0 = off, default 15). It transfers with the Preferences export.

## Windows password and backups

**Require Windows password to confirm and review identifications** makes Confirm ID and the supervisor review ask for the signed-in user's Windows password. Only an Administrator can change it; each change is audited (`update_reauthentication`).

**Back up every (hours)** (0 = off, 24 = daily, the default), **Backups to keep** (default 14) and **Backup folder** (blank = the HemoIQ data folder's backups subfolder) control automatic backups. The line below them shows the last backup and whether it was verified. Changes are audited (`update_backup_settings`). The interval, the number to keep and the password setting transfer with the Preferences export; the folder does not. See **Security, backups and de-identified export**.

**Users & roles…** also offers the Medical Director role. Which role may do what is set in **Tools > Roles and Permissions…**.

## Report template

**Report template: Edit…** sets the layout of the **Clinical Identification** report (the preview, the printed copy and the PDF):

- **Address**, **CLIA / accreditation number** and **Phone** are printed under the lab name and department.
- **Footer text** is printed at the end of the report and, in the PDF, at the bottom of every page with the page number and the layout version.
- **Logo**: choose a PNG or JPEG of up to 512 KB. It is copied into the HemoIQ data folder, so the original file is not needed afterwards, and is drawn at the top right of the first page of the PDF and the printed copy. **Remove** stops printing it.
- **Sections**: tick the sections to print and use **Move up** and **Move down** to set their order: patient identifiers and record, specimen details, comments, panels used, reactions, final identification, analysis, patient history and timeline, and signature lines. **Restore defaults** returns to the standard order with every section printed.

Some content is always printed and cannot be turned off: the patient identifiers (accession and MRN), the final identification with who confirmed and reviewed it, the intended-use and decision-support statement, the software version, and the report version and amendment status (AMENDED REPORT or PREVIOUS IDENTIFICATION WITHDRAWN). The Patient and Final identification sections can be moved but not removed.

The preview on the right shows the header, the footer, the logo and the sections in order with sample text. Changes take effect when you choose **Save** in Preferences. A changed layout is recorded in the audit log (`update_report_template`) with the values before and after. Each layout has a short version such as `T-1A2B3C4D`; it is printed in the report header and recorded with every printed or exported report, so you can tell which layout an issued copy used. The address, accreditation number, phone, footer and sections transfer with the Preferences export; the logo is a file on this workstation and does not.

## Home tab

**Open on the Home tab at startup** (on by default) selects the Home tab when HemoIQ starts. Clear it to start on the Worklist. This setting belongs to this workstation and is not transferred.

## LIS interface (HL7)

- **HL7 outbound folder:** the folder your interface engine watches. When it is set, HemoIQ writes an HL7 v2.5 ORU^R01 message there each time an identification is confirmed or cleared, and when you use **Send to LIS** on the Reports tab. Leave it blank to turn LIS export off. The folder must exist when you save.
- **HL7 sender (app / facility)** and **HL7 receiver (app / facility):** the MSH-3 to MSH-6 names agreed with your LIS interface team. The sending application defaults to HemoIQ. The characters | ^ ~ \ and & are not allowed.
- **HL7 processing / charset:** P (production) or T (training/test), and UTF-8, or ASCII for engines that need plain ASCII (accents are removed).

- **Also write a FHIR R4 bundle (.json) beside each HL7 result:** writes a FHIR R4 Bundle (DiagnosticReport, Observations, Patient, Specimen) beside each HL7 message, with the same control id and the extension .json. Off by default.
- **HL7 inbound folder:** the folder your interface engine drops ADT (A01, A04, A08) and order (ORM^O01, OML^O21) messages into. HemoIQ reads it every 30 seconds while HemoIQ is running and unlocked, and on **Read inbound now** in the LIS message log. Leave it blank to turn inbound off. The folder must exist when you save. See *LIS message log* for what is read.
- **Nightly export (folder / hour):** once the hour (0-23) has passed each day, HemoIQ writes yesterday's identifications, turnaround and prevalence as CSV files (`HemoIQ-identifications-2026-12-27.csv` and so on) to the folder, once a day, while HemoIQ is running. Blank turns it off. Each run is audited (`scheduled_export`). For exports while HemoIQ is closed, use the command line below. The training workspace is never exported.
- **De-identification allow-list:** safe terms the de-identified export never removes (see *Security, backups and de-identified export*).

Changing these settings is recorded in the audit log (`update_interface_settings`), and they transfer with the Preferences export. **Tools → LIS Message Log** lists the messages sent and received.

## Command-line export

QA staff can export data without opening the window:

`HemoIQ.exe --export identifications --from 2026-12-01 --to 2026-12-27 --out C:\QA\ids.xlsx`

- **Kinds:** `identifications` (one row per confirmed identification: accession, specimen type, dates, antibodies, who identified and reviewed it, days from receipt; no MRN or name), `turnaround` (one row per investigation plus a summary), `prevalence` (antibodies by month).
- **Dates:** `yyyy-MM-dd`, `today`, `yesterday`, or `-N` days. Both default to yesterday.
- **Output:** `.csv` (the first table) or `.xlsx` (every table and an About sheet). The file is written whole or not at all.
- HemoIQ opens the configured database **read-only**: nothing is changed, and an older or newer database is refused rather than upgraded. When users are registered, the Windows login must be an active user. The run is written to the HemoIQ log file; it cannot be added to the audit trail because the database is read-only.
- Exit code 0 means the file was written, 1 bad arguments, 2 the export failed, 3 the database could not be opened. Use Windows Task Scheduler to run it on a schedule.

## Updates

**Check for updates at startup** is off by default. When it is on, HemoIQ reads the signed release manifest at most once a day when it starts. If a newer version exists, the status line says so. **Help → Check for Updates…** runs the same check at any time and shows the version, the release notes link and the installer's SHA-256.

HemoIQ checks the manifest's signature with a key built into the program, and ignores a manifest that fails the check. It never downloads or installs anything, and it sends no patient data or identifiers. A failed check is only logged and never delays startup. **Update manifest URL** is the https address of `release-manifest.json`. The default is the project's latest GitHub release. Install a new version only after your laboratory has validated it.

## Likelihood errors

**Likelihood errors (%)** sets the error model of the supporting likelihood ratio on the Suspected Antibodies tab: **FP**, the chance that an antigen-negative cell reacts although the antibody is present (1–20, default 2); **FN**, the chance that a full-expression antigen-positive cell does not react (1–30, default 5); and **Het FN**, the same for a heterozygous cell of a dosage antigen (1–50, default 20). These figures change only the supporting likelihood ratio and posterior, never which antibodies are suspected or ruled out, so changing them does not mark analyses out of date. Changes are written to the audit log (update_likelihood_model) and are included in the Preferences export.

## Evidence settings

- **Identification rule method** is **Cell count (N+N)** (the ID cell rule above, where the lab sets N from 1 to 3, so 1+1, 2+2 or 3+3), **Fisher** (one-sided Fisher exact p ≤ 0.05 with at least 2 reactive antigen-positive cells) or **Either** (whichever is met). The default is **Either**; choose 3+3 for the classic rule only. See Suspected Antibodies. This is the lab-wide rule: staff who may record results can use a different rule (for example 1 + 1) for one specimen's analysis on the Analysis tab, with a reason. That override is audited and never changes these Preferences.
- **Cells for Excluded** (1–5, default 2) is how many good-quality, full-expression nonreactive donor cells a rule-out needs to show as **Excluded** rather than **Probably excluded**. It does not change whether an antibody is ruled out.
- **Weak batch** is **Auto** (default: when every reactive cell is w+ to 1+), **On** or **Off**. In a weak batch heterozygous cells are not counted as rule-outs, and the likelihood uses the **Het FN** figure beside it (1–80, default 50).
- **Antibody priors** replaces the built-in prevalence table for chosen specificities, for example anti-Kpa=0.01; anti-Lua=0.002. Each prior is between 0 and 1. Leave it blank to use the built-in table. The multiple-antibody solver and the likelihood both use it.

These settings change the analysis: a change is written to the audit log (update_settings), marks open analyses out of date, is recorded with each analysis and is included in the Preferences export.

## Interference before scoring

**Interference before scoring** has one switch per adjustment: **Cold autoantibody**, **HTLA**, **Rouleaux**, and **Anti-CD38: score the DTT run**. All are on by default. When a switch is on and the picture is found, the interfering reactions are read as not tested before rule-outs and scores (Special Panels explains each picture). When it is off, the picture is still reported and every reaction is read as entered. The switches are included in the Preferences export.

## Combinations

**Combinations** controls the multiple-antibody solver (see Combinations):

- **Consider probably-excluded antibodies** (on by default) lets an antibody ruled out only on heterozygous or weak cells take part at a penalty. It is reported for review of the rule-out cells, never added back to the suspected list.
- **Look for masked antibodies** (on by default) lists an antibody as possibly masked when cells carrying its antigen react more strongly than the antibody that explains them.
- **Mixture boost (grades)** (0 to 2, default 0) is how many grades stronger a cell with two antibodies' antigens may react than the stronger antibody alone.

The settings are lab-wide, recorded in each result's settings copy and audited, and included in the Preferences export.

## Theme and language

These two settings belong to this workstation. They are not part of the Preferences export, and they apply as soon as you choose **Save**, without restarting.

**Theme:**
- **System (follow Windows)** is the default. It uses Dark when Windows apps are set to dark mode, and Light otherwise.
- **Light**, **Dark** and **High contrast** fix the colours. Dark suits a dim bench. High contrast is black with white, yellow and green text.
- When Windows high contrast is turned on (**Settings > Accessibility > Contrast themes**), HemoIQ always uses the Windows colours, whatever is chosen here.
- Charts follow the theme. In Dark and High contrast, menus, right-click menus, scroll bars and tooltips follow it too.
- Colour never carries meaning alone. Grades, rule-outs, heat-map boxes and worklist categories are also shown in text or symbols.

**Language** sets the language of menus, tabs, buttons, dialogs, messages and the status bar:
- **English** is the default.
- **Español (borrador, sin revisar)** is a draft Spanish translation. A fluent clinical reviewer has not checked it yet. Do not use it for patient work until your laboratory has had it reviewed and validated.
- **Pseudo-localization** is for testing translations. It shows accented, lengthened text in brackets.

Clinical text stays in English in every language, so it matches the validated wording and the printed record. This covers antigen and antibody names (K and k stay different), grades and phase names (IS, 37°C, AHG), analysis and Explain text, reports, exported files (HL7, FHIR, CSV), LIS messages, the audit log and these help topics. The language never changes how dates and numbers are read or stored.

**Touch mode** is for a touch screen at the bench. Buttons, boxes, check boxes, tabs, menu items and grid rows become at least 44 pixels high, scroll bars are wider, and tapping a phase cell on the Reactions tab opens a grade picker. It works with every theme. It belongs to this workstation and is not part of the export.

HemoIQ also follows the Windows **Text size** setting (**Settings > Accessibility > Text size**). See **Keyboard shortcuts** for keyboard and screen-reader use.

## Clinical workflow

- **Require a second technologist to verify the reaction grid before confirmation**: see **Second-technologist grid review**.
- **Untransfused validity (days)**: how long a specimen stays valid when the patient has no transfusion or pregnancy within the dating look-back (0 = no limit, up to 90).
- **Critical-call look-back (days)**: the Worklist lists confirmed identifications from this many days with an uncalled new clinically significant antibody (0 = off, up to 365; default 30).
- **Evanescent antibodies**: antigens highlighted on the antibody history card (default Jka, Jkb, Fya, Fyb, E). Exact case; unknown names are refused.

These settings are part of the Preferences export.

## Log level

**Log level** sets how much this workstation writes to the application log: **Information** (the default), **Debug** (more detail, when support asks for it), **Warning** or **Error**. Like the theme and language it belongs to this workstation, is not part of the Preferences export, and applies when you choose **Save**. The log never names a patient; see Validation report, self-test and diagnostics.
