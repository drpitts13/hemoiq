# HemoIQ

# User Manual

Version 2.0.0

## Intended use

Decision-support software for licensed immunohematology professionals to document antibody-panel reactions and compute rule-out and probability statistics. A qualified professional must confirm identification. This software does not issue or release blood units and is not a substitute for licensed clinical judgment.

This file is the same text as **Help → User Manual**. Chapters follow the topic list. Press **F1** to open the chapter for the screen you are on. **Save manual** writes this manual as PDF, Markdown, or text.

## Contents

- Getting started
- Worklist
- Specimens
    - Specimen record
    - Attach a panel
    - Titers and prenatal assessment
    - Compare investigations
    - Clinical workup and transfusion requirements
    - Second-technologist grid review
- Panels
    - Panel details
    - Download from vendor
    - Review an import
    - Import artifact
    - Compare panels
    - Warehouse antigens
- Reactions
    - Add a run
- Analysis
    - Explain
    - Suspected Antibodies
    - Ruled Out
    - Pattern Matches
    - Combinations
    - Dosage
    - Special Panels
    - Patient Typing
    - Selected Cells
    - Heat map
    - Summary
    - Clear a confirmed ID
- Reports
    - LIS message log
- Analytics
- Search
- Rules
    - Rule editor
    - Rule sandbox
- Home
- Preferences
    - Lab setup wizard
- Purge database
- Open archive
- Audit log
- Security, backups and de-identified export
    - Shared database (SQL Server)
    - Sign in (HemoIQ accounts)
    - Validation report, self-test and diagnostics
- Import a molecular genotype report
- Antigen-negative unit calculator
- Demo data
- Training mode
- Proficiency testing (CAP surveys)
- Keyboard shortcuts

---

# Getting started

HemoIQ helps licensed immunohematology professionals document antibody-panel reactions and compute rule-out and probability statistics. A qualified professional must confirm identification. This software does not issue or release blood units and is not a substitute for licensed clinical judgment.

## How to open help

- Press **F1** to open help for the section you are in. On Analysis, F1 follows the inner tab that is selected.
- Click **Help** on a tab or dialog to open that section.
- Choose **Help → User Manual** to open this manual at the beginning.
- Choose **Help → Topics** to jump to any chapter.
- **Help → Keyboard Shortcuts** opens the shortcut list. **Help → About** shows the product name, version, and intended use.

The manual stays open while you work. Use **Find** to search titles and chapter text. **Print chapter** prints the page you are reading. **Print manual** prints every chapter in order. **Save manual** writes the whole manual, including the intended-use statement and the contents, as a PDF, a Markdown file, or plain text. **Close**, or Escape, dismisses the manual and leaves the screen you were on.

## A typical workup

1. Set **Tools → Preferences** for the lab name, identification cell rule, rule-out counts, and extra phases.
2. On **Panels**, add a lot or import one, review the antigram, and activate it.
3. On **Specimens**, add the accession and clinical context, then attach the panel.
4. On **Reactions**, enter grades and choose **Save & Analyze**.
5. On **Analysis**, review the evidence and **Confirm ID** with your initials.
6. On **Reports**, print or export the clinical identification report.

**Worklist** shows incomplete reactions, stale analyses, and specimens or panels that are expiring or expired. **Analytics** summarizes confirmed identifications. **Search** finds panel cells by antigen profile. **Rules** stores per-antibody rule-out overrides.

## Menus

- **File → Exit** closes the application after you confirm.
- **Edit → Save** (Ctrl+S) saves the antigen grid on Panels or the grades on Reactions.
- **Edit → Refresh All** (Ctrl+R) reloads every tab.
- **Edit → New Item** (Ctrl+N) adds a specimen, panel, or rule, depending on the tab.
- **Tools** opens Preferences, Purge Database, Open Archive, Audit Log, and Load Demo Data. It also has **Notifications**, the **Lab Setup Wizard** (see **Lab setup wizard**), and **Reset Layout**, which forgets your column widths, splitters, zoom, last tab and window position.

## Notifications

The bell at the top right shows how many things need attention: expired or expiring panel lots, an investigation that used an expired reagent, supervisor reviews and additional testing that are overdue, a failed or overdue backup, a data consistency problem, and an available update. Click it (or **Tools > Notifications**) for the list, most urgent first. **Open** goes to the screen for the item; **Dismiss** hides it for you only, on this workstation, until the problem changes (a new backup failure or a newer release shows again). **Show dismissed** brings them back. The list is built from the same items as the Worklist and the status-bar alert.

The first time the application starts, it shows the intended-use statement. The status bar at the bottom reports the result of the last action. Opening a screen replaces that line with a line for the screen you are looking at, so a worklist message does not stay on Search. Returning to Search shows the last search result again, including the homozygous or heterozygous wording.

---

# Worklist

The Worklist is the operational list for specimens that still need work and for specimens or panels that are near or past expiration.

## Count cards

Six cards sit across the top:

- **Incomplete** — reaction grids that are not finished, for specimens that do not yet have a confirmed antibody ID.
- **Stale analysis** — grades were saved after the last analysis, or analysis rules or clinical Preferences changed after it, so the evidence on the Analysis tab is out of date. The detail says which. A specimen that has a panel and has never been analyzed is listed here with the detail "Never analyzed." Only investigations without a confirmed identification are listed.
- **Expiring** — specimens or panel lots inside the expiration warning window from Preferences.
- **Expired** — specimens or panel lots past their expiration date.
- **Review** — every other item: overdue testing, supervisor review, expired reagent use, untyped cells, check typing, duplicate lots, rule problems, data inconsistencies, and inconsistent status. These are described below.
- **Critical titer** — open specimens with an antibody titer at or above the lab's critical titer (Preferences, for example anti-D 16 and anti-K 8), from a recorded titer or the titer grid. The urgency is *Notify*: follow the laboratory's protocol. Opening the row shows the specimen's titer history.

Click a card to show only that category. Click the same card again to show every category that is still checked. A thicker border means that card is the active filter.

## Filters

- **Find** narrows the grid by accession, panel name, kind, urgency, or detail.
- **Show all** clears the card filter.
- The **Show** checkboxes turn Incomplete, Stale analysis, Expiring, Expired, and Review on or off.
- **Open** goes to the selected row. Double-click a row, or press **Enter**, to do the same.
- **Refresh** reloads the counts and the grid.
- **Help** opens this chapter.

## What a row opens

- Incomplete reactions open the Reactions tab for that specimen.
- A stale analysis opens the Analysis tab.
- Specimen rows open Specimens.
- Panel rows open Panels.

Row colors match the category: amber for incomplete, orange for stale, yellow for expiring, and red for expired.

The worklist does not include a confirmed identification as unfinished work. After you confirm an ID, incomplete and stale rows for that specimen drop off.

**Overdue testing** items list investigations whose status is **Awaiting additional testing** and that were received more days ago than the Preferences **Turnaround threshold**. The detail gives the received date, the age, and the testing the last analysis left open, for example clinically significant antibodies not yet ruled out or recommended selected cells. Open goes to Analysis. The item clears when the testing is recorded and analysis no longer leaves anything open, or when the identification is confirmed, cancelled, or the specimen made inactive. Investigations awaiting testing within the threshold are not listed; the status strip already shows them.

**Rule problem** items list lab rules that cannot work as written: a rule whose antibody is not a known antigen in its exact case (it never applies), or two or more rules for the same antibody (only the first by name is used). Such rules can only come from older data, because the Rule dialog now refuses them. Open goes to the Rules tab. Fix or merge the rules and the item clears.

**Data inconsistency** items list stored reactions that disagree with the specimen or panel. Nothing is changed automatically:
- **Reactions on detached panel:** a panel has grades for the specimen but is no longer attached. Analysis still reads those grades although the Specimens tab does not list the panel. Open goes to the specimen; re-attach the panel, then review or clear its reactions with a reason.
- **Grades for cells the panel lacks:** grades are stored for cell numbers the panel no longer has, so they cannot be matched to antigen typing. Open goes to Reactions.
- **Unrecognized grades:** a stored grade is not one of 0, w+, 1+–4+, MF, H or NT, for example from older or imported data. It is read as neither reactive nor nonreactive. Re-enter it on Reactions.

These states can come only from older or imported data: HemoIQ no longer detaches a panel that has grades.

**Supervisor review** items appear only when Preferences requires supervisor review. Each lists a confirmed identification that has not been reviewed yet. Open goes to the specimen, where **Supervisor Review…** records the review.

**Expired reagent** items list open investigations (not yet confirmed, or confirmed but not supervisor-reviewed) with reactions recorded on a panel lot after its expiration date. The recording date is the last day graded results were saved on that run. Open goes to Analysis, where the same finding is a **REVIEW** note at the top of the suggestions. HemoIQ does not exclude the results; the laboratory decides whether they may be used. The item clears once the investigation is confirmed and supervisor-reviewed.

**Untyped cells** items list active panels with cells that have no antigen typed positive. Every real red cell types positive for something: c or C, e or E, and k or K. A new panel's cells start typed negative, so a cell with nothing positive almost certainly has no typing entered yet. Analysis would read it as antigen-negative for every antibody. The item names the cells, or says the whole panel is untyped. Open the panel, enter the typing from the vendor antigram, and the item clears. An investigation that uses such a panel also shows a **REVIEW** note on Analysis.

**Inconsistent status** items list investigations that are cancelled but still hold a confirmed identification. HemoIQ does not let you cancel an investigation with an identification, or confirm one on a cancelled investigation, so this state only comes from older or imported data. Analytics does not count these records. Open the investigation and either **Reinstate** it to keep the identification, or clear the identification with a reason.

**Duplicate lot** items list a lot number stored on two or more panels when at least one of them is active. Lots match ignoring capitals and surrounding spaces. Vendors match ignoring capitals, and a panel with no vendor matches any vendor. The detail lists each copy with its number, name, vendor and active state. Results can end up recorded against the wrong copy, so keep one active and deactivate or correct the others. Adding, editing or copying a panel with a lot number that is already stored asks for confirmation first.

**Check typing** items list extra-antigen columns (for example Doa) that read negative on every cell of a panel with no record that anyone typed or verified them. Older versions filled a newly added extra antigen in as negative automatically, so such a column may be a default rather than real typing, and analysis would read it as antigen-negative. Compare the column with the vendor antigram. If it is correct, select the item and choose **Mark typing verified**; the confirmation is written to the audit log and the item clears (a supervisor is required once users are registered). If it is wrong, **Open** the panel and use **Edit** to correct the values or set them to NT. Nothing is changed automatically.

## Saved views

**View** lists the Worklist views you saved. A view remembers which categories are shown and the **Find** text. Choose one to apply it. **Save view…** names the current categories and Find text; saving with an existing name replaces that view. **Delete** removes the chosen view. Views are kept for your login on this workstation and are not part of the laboratory record.

## Alerts in the status bar

The status bar shows a yellow alert while panel lots are expiring within the Preferences warning period or specimens are expiring, and a red alert when a lot has expired, an open investigation used an expired reagent, or a data inconsistency was found. Hover over it to see the items; click it to open the Worklist. The alert is read from the same items as the Worklist, every hour and when the date changes, so a lot that expires overnight is flagged the next morning.

## Scheduled data consistency check

Once a day HemoIQ checks stored reactions against their specimens and panels, the same check that produces **Data inconsistency** items, and records the run and its finding count in the audit log (action `data_consistency_check`), even when nothing is wrong. **Tools > Data Consistency Report…** runs the check now and shows the report, which you can save as a text file. Nothing is changed automatically.

## Clinical workflow items

- **Critical result**: an identification confirmed within the critical-call look-back has a new clinically significant antibody with no critical-result call recorded.
- **Specimen age**: an open investigation's specimen is past the lab's validity window.
- **Grid review**: the lab requires a second-technologist grid review and the current grid is not verified.

These items count under **Review**. Open the specimen and use **Clinical workup…** or **Second grid review…**.

---

# Specimens

The Specimens tab is where you keep accessions and the clinical context that analysis uses as evidence.

## List

The left pane lists accession number, type, final ID, expiration, created date, and whether the specimen is active. The accession and the expiration stay on screen in full.

- **Find** filters by accession, type, phenotype, previous antibodies, notes, DAT, or final ID.
- **Add** opens a blank specimen record. **Edit** opens the selected record. Double-click a row to edit it.
- **Delete** removes the selected specimen, with its panel links, reactions, and analysis, after you confirm. It is meant for a specimen entered in error. A specimen with a confirmed identification cannot be deleted; use **Cancel** on the investigation instead, or have a supervisor clear the identification first. A specimen named as the source of an eluate cannot be deleted until that link is removed. Each deletion is written to the audit log with the MRN, type, received date, linked panels, and how many reaction rows were removed.
- **Refresh** reloads the list.
- **Show Inactive** includes specimens that were marked inactive.
- **Help** opens this chapter.

Row colors: green when a final ID is confirmed (the tooltip shows the confirmed antibodies), yellow when the specimen is nearing expiration, and red when it is expired.

## Details

The right pane follows the selected specimen. Selecting a specimen updates the status line to name that accession.

- **Enter Reactions** opens Reactions for this accession.
- **Analyze** opens Analysis.
- **Clinical Report** opens Reports on the clinical identification report.
- **Compare…** opens a read-only side-by-side comparison of two to four of the patient's investigations (see Compare investigations).

**Titer history** lists the patient's antibody titers from every specimen with a chart, flags a fourfold rise and titers at or above the lab's critical titer, and shows a red **TITER ALERT** banner when this specimen's titer is flagged. **Prenatal / HDFN assessment** records gestational age, RhIG and the partner's typing for a pregnant patient and shows the decision-support assessment. See Titers and prenatal assessment.

**Clinical Context** shows phenotype, genotype, previous antibodies, DAT, notes, and the confirmed final ID. These fields are edited from the specimen record.

**Visual hemolysis** in the specimen dialog records how the specimen looked when received: Not recorded, None, Slight, Moderate, or Gross.
- A grossly hemolyzed specimen always adds a **REVIEW** note to analysis. Hemolysis in the test tubes cannot be told apart from the specimen's own, and free hemoglobin can hide weak agglutination, so consider a new specimen.
- Slight or moderate hemolysis adds a note only when a hemolysis (H) grade was recorded, naming those cells.
- No grade is changed or excluded.
- Changes are audited and shown on the Timeline. The field is locked once an identification is confirmed. The identification worksheet prints it.

**Linked Panels** are the lots used for this workup. **Attach Panel** picks a lot. **Detach** removes the selected link. A panel with grades for this specimen cannot be detached, because analysis would keep using those grades: clear its reactions on the Reactions tab (with a reason) first. Linking a panel makes it available when you enter reactions.

**Pattern evidence** appears when the latest analysis has a panreactive, autoantibody, or high-prevalence note, including a cold or warm phase sentence and an adsorption comparison when one was run. When that analysis left a panreactive untreated run out of ordinary scores, that exclusion is listed first, and the adsorption comparison follows it. Residual reactivity after autoadsorption is visible with the suspected antibodies, ahead of the warm and pan sentences. A specimen with no suspected specificity and no such note says so. The wording is evidence, not a diagnosis. An ordinary alloantibody score stays in Suspected Antibodies and does not add this block.

**Suspected Antibodies** and **Ruled-out Antibodies** follow the same current analysis as Pattern evidence. An older saved list is not shown in their place. A cell whose partner antigen is NT does not rule an antibody out. When nothing meets the criteria, the ruled-out pane says so. When a counted cell's check cell is 0, the Check cell column names that cell and says the check cell did not react. A counted cell at CC 2+ leaves that column blank. Change them by entering grades and running analysis, not by typing in these grids.

## Specimen dating

**Collection** in Clinical Context shows the collection and receipt times. When the transfusion record shows a transfusion within the Preferences **Dating look-back** (default 90 days), or the patient is pregnant or was pregnant within that look-back, the specimen should not be used after collection date + **Specimen dating** days. A **REVIEW** note appears here, at the top of the analysis suggestions, and on the worksheet when:

- the recorded expiration is later than that date,
- no expiration is recorded, or
- no collection time is recorded, so dating cannot be checked.

The note is a prompt; HemoIQ never changes the expiration itself.

## Patient history

When the specimen has an MRN, the detail pane lists the patient's other specimens, newest first. Each line shows the date and encounter number, the confirmed identification, DAT, transfusion status, and the phenotype and genotype recorded on that specimen. An earlier phenotype can be the pre-transfusion typing to compare with when the current phenotype is unreliable after a transfusion; HemoIQ shows it for review and does not use it in analysis. Specimen Summary and the identification worksheet print the same list. Search and the specimen filter match MRN.

## Patient record

The **Patient (permanent, shared by MRN)** box shows information that belongs to the patient rather than to this specimen: name, date of birth, sex, antigen-negative units, other transfusion requirements, and permanent blood bank comments. Select **Edit Patient** to change it. The button needs an MRN on the specimen. Every change is written to the audit log with the old and new values. A confirmed identification on one specimen does not lock the patient record, because the record spans all of the patient's specimens.

Enter antigen-negative requirements in **Antigen-negative units** as antigen codes, for example `E, K, Fya` or `Fy(a-)`. A trailing `-`, `neg`, or `negative` is accepted. Capital and lower-case letters are different antigens (C is not c, K is not k). HemoIQ stores the list in panel order and prints it as, for example, E−, K−, Fy(a−). A word that is not an antigen, such as `irradiated`, is refused; write other requirements such as irradiated, CMV-safe, or washed in **Transfusion requirements**.

When an antibody is known for the MRN (Previous antibodies, a confirmed call on this specimen, or a confirmed call on another specimen with the same MRN) and its antigen is not in **Antigen-negative units**, analysis lists a **REVIEW** suggestion at the top. If the requirement is written only in the free-text **Transfusion requirements** (for example from before this field existed), the suggestion asks you to add it to **Antigen-negative units** so it is explicit. HemoIQ never copies it for you. It is a prompt to check the record, not a transfusion order.

**Sex** is Not recorded, Female, Male, or Other / X. It is shown after the date of birth wherever the patient is named, including reports.
- If a specimen records **Pregnant** or **Recently pregnant** for a patient recorded as male, saving the specimen asks for confirmation, and analysis lists a **REVIEW** suggestion. The specimen may belong to another patient, or one of the records may be wrong.
- The pregnancy context still applies to specimen dating until someone corrects it. Nothing is changed automatically.

**HPC transplant** records a stem-cell or marrow transplant (None, Autologous, or Allogeneic) and its date.
- **Allogeneic:** for specimens collected on or after the transplant date, analysis treats this patient's serologic phenotype as unreliable, as it does after a recent transfusion. Red cells may come from the donor or be mixed. The genotype is also listed as possibly the donor's: DNA from blood or marrow after an allogeneic transplant is the donor's, so the genotype counts for the patient only if it was done before the transplant or on a non-hematopoietic sample such as a buccal swab. If no date is recorded, every specimen is treated this way.
- **Autologous:** typing is unaffected, because the cells are the patient's own.
- **Where it appears:** the patient box, the Clinical Identification report, and the patient-typing notes on Analysis.
- **What it never does:** add or remove an antibody.

## Investigation status

The grey strip at the top of the detail pane shows where the investigation stands. It is worked out from what has been recorded, so it cannot fall out of date:

- **Steps:** ✓ Received, Panel attached, Reactions complete, Analysis current, ID confirmed. ○ marks a step that is not done. **Analysis current** follows the same rule as the Analysis tab warning and the Worklist: it clears when grades, analysis rules or clinical Preferences change after the last analysis.
- **Status:** Awaiting panel, Testing in progress, Analysis needed, **Awaiting additional testing**, Awaiting identification, Completed, **Amended** (an identification was cleared and confirmed again), **Reopened** (cleared and not yet confirmed again), or Inactive – not completed.
- **Next:** the specific next action, for example `Finish reactions: Panel A (1/2).`

**Receipt** in Clinical Context is a checklist of what to record when the specimen arrives. It reads **Complete (8 of 8)** or lists what is missing, and hovering over it gives each item's reason.
- **Required:** patient MRN, collection date/time, transfusion status, and the last transfusion date when the patient was transfused. These change how the analysis is read: patient history needs the MRN, and the transfusion window and specimen dating count from collection. While one is missing, the line is shaded amber, the **Received** step stays open, and the next action asks you to complete receipt with **Edit** before attaching a panel.
- **Advisory:** received date/time, visual hemolysis, pregnancy status and DAT. These complete the record but do not hold the Received step.
- **Patient history:** when another specimen with the same MRN records a red-cell transfusion within the recent-transfusion window, and this specimen says Not transfused or Unknown, **Transfusion status matches patient history** becomes a required gap. The same conflict appears as a REVIEW note on the analysis. A Transfused record whose date is older than the one on file adds an advisory item.
- The checklist never blocks testing. The Clinical Identification worksheet prints the same line.

**Awaiting additional testing** means the analysis is current but left questions that more testing could settle. Each analysis saves the open items, and **Next** lists them:
- clinically significant antibodies the panels type that are not yet ruled out;
- suspected antibodies that have not met the identification rule;
- multiple-antibody separation shortfalls;
- up to three recommended selected cells.

An antibody the patient's own reliable typing or genotype argues against is not listed.

Some reaction patterns change what is listed:
- **Panreactive or autoantibody-like:** **Next** points to autocontrol, DAT and adsorption instead of a list of antibodies and cells, because selected cells cannot separate specificities when every cell reacts.
- **High-prevalence or HTLA:** **Next** points to rare antigen-negative cells, titration or neutralization, with the recommended cells. This is a suggestion, not a block: you can still record the identification. Analyses saved before this version show **Awaiting identification** until analysis is run again.

The identification worksheet prints the same status line.

### Cancel and reinstate

Use **Cancel Investigation…** to stop an investigation without deleting it, for example for a mislabeled or hemolyzed specimen or a cancelled order. A reason is required. A confirmed identification must be cleared first. A cancelled investigation:

- shows status **Cancelled** with the date and reason,
- is locked: reactions, panels, analysis saves, and confirming an identification are refused,
- is removed from every Worklist queue.

**Reinstate…** reopens it and also requires a reason. Both actions are written to the audit log and appear on the Timeline.

### Supervisor review

When Preferences requires supervisor review, a sixth step, **Supervisor reviewed**, appears. Select **Supervisor Review…** and enter your initials. Rules:

- There must be a confirmed identification.
- The reviewer cannot be the person who confirmed it (initials are compared without regard to case).
- A specimen can be reviewed once. Clearing or re-confirming the identification removes the review, so the new call must be reviewed again.

Each review is written to the audit log with the confirmed antibodies and who confirmed them. The worksheet prints *Supervisor reviewed by …* or *Supervisor review: PENDING*.

## Timeline

Expand **Timeline** to see the investigation in time order, with who did each step where it is known:

- Specimen received, panel attached or removed, panel run started, and additional testing (ficin, papain, DTT, adsorption runs) started.
- Reactions entered. Saves on the same run less than 15 minutes apart are combined, for example *3 save(s), 2 cell(s) on Panel A, Untreated*.
- Each analysis run, with the rule-engine version.
- Identification confirmed, cleared (with the reason), and supervisor review.
- Changes to MRN, transfusion record, DAT, visual hemolysis, and the patient record.
- Lab configuration changes made while the investigation was open: analysis rules added, changed or deleted, and changed clinical Preferences. Each entry names what changed, for example *Analysis rule changed: Jka dosage; minimum rule-out cells 3 → 2*. "Open" means after receipt, before an identification is confirmed or the investigation is cancelled, and again after one is cleared or reinstated. An analysis run before such an entry used the previous setting. The Worklist lists the investigation as **Stale analysis** until it is analyzed again.

Receipt and run starts record only a date, so they show first on their day. The identification worksheet prints the same timeline. Panels attached before this version were not audited, so only their run start dates appear.

## Eluate evidence

Enter an eluate as its own specimen with Type **eluate**, set **Eluate of** to the source accession, attach a panel, and grade it like any panel. **Eluate link** in Clinical Context shows *Eluate of X* on the eluate and *Eluates: …* on the source.

When the source specimen is analyzed, each linked eluate adds a note:

- **No reactions entered yet** — the eluate is linked but not tested.
- **Specificity** — the eluate's confirmed identification, or its suspected antibodies from its own analysis, with reactive and evaluated cell counts. After a recent transfusion, the note says this supports alloantibody coating transfused donor cells (possible delayed hemolytic or serologic transfusion reaction). An antibody in the eluate but not suspected in the source is named, because it may be bound to the red cells.
- **Panreactive** — four or more evaluated cells, at least 80% reactive. This supports IgG autoantibody; adsorption is suggested before ruling out an alloantibody after transfusion.
- **Nonreactive** — three or more evaluated cells, none reactive. With a positive DAT, the note lists drug-related antibodies, antibodies to antigens not on the panel, and complement-only coating. With a C3-only DAT, a nonreactive eluate is expected.

These notes never add, remove, or rule out an antibody.

## Clinical workup and transfusion requirements

Below the status box, a red banner warns when the specimen is past the lab's validity window. The **Clinical workup and transfusion requirements** section shows the patient's transfusion requirements, the antibody history card (evanescent antibodies highlighted) and a summary of the workup records. **Clinical workup…** records adsorbed aliquots, RhIG doses, anti-CD38 therapy, special products and critical-result calls; **Second grid review…** lets a second technologist verify the grid; **Bench worksheet** opens a printable blank grid. See **Clinical workup and transfusion requirements** and **Second-technologist grid review**.

---

# Specimen record

Use this dialog to add or edit an accession. Open it with **Add** or **Edit** on the Specimens tab, or with Ctrl+N while Specimens is selected.

## Sections

The fields are on four tabs. Press Ctrl+Tab and Ctrl+Shift+Tab to move between them.

- **Specimen**: accession, MRN and encounter, type, eluate source, collection and receipt, origin, expiration, and Active.
- **Clinical context**: transfusion status and date, pregnancy, and RhIG.
- **Serology**: DAT results, phenotype, genotype, and previous antibodies.
- **Notes**: free text.

The **Context** line under the tabs always lists what is recorded on Clinical context and Serology, for example *Context: Transfused (last 2026-10-30) · DAT IgG 2+ · previous anti-K*, so a value on a tab you have not opened is never hidden. Unknown, Not transfused, Not pregnant, and NT are left out. When **Save** finds a problem, it opens the tab that holds the field and puts the cursor there.

## Fields

- **Accession Number** identifies the specimen. Use the accession your laboratory already uses.
- **MRN** is the patient's medical record number. It is stored in capitals. Specimens with the same MRN share history: an antibody confirmed on an earlier specimen appears on this specimen's Patient Typing tab as historical evidence, with the accession it came from. Suspected antibodies that were never confirmed are not carried forward. MRN changes are audited and locked after an identification is confirmed.
- **Collected** and **Received** are date and time (HH:mm, 24-hour). Received defaults to now on a new specimen. Neither may be in the future, and Received cannot be before Collected. On a new specimen, choosing a collection date sets Expiration to collection + the Preferences specimen-dating days. Changes are audited and locked after an identification is confirmed.
- **Encounter** (beside MRN) is the encounter or account number the specimen was drawn under. It is optional, up to 64 characters, and spaces are removed. It is searchable on Search, prints on the worksheet's Origin line, and appears on the Timeline. Changes are audited and locked after an identification is confirmed.
  - If the same encounter number is already on a specimen with a different MRN, you are warned before saving, because one of the specimens may be mislabeled or the number mistyped. You can save anyway or go back. If you save anyway, the warning is recorded in the audit log, shown on the Timeline ("Saved past a warning"), and counted under **Warnings overridden** on Analytics.
- **Collected by / at** is who collected the specimen and where (unit, clinic, or draw site). **Ordered by / from** is the ordering provider and ordering location. Each is optional free text of up to 128 characters. They print on the worksheet, are searchable on Search, and the ordering location feeds **By ordering location** on Analytics. Changes are audited and locked after an identification is confirmed.
- **Type** is serum, plasma, or eluate.
- **Eluate of** is available when Type is eluate. Enter the accession of the serum or plasma specimen whose red cells were eluted. The eluate's results then appear in that specimen's analysis as reviewable notes (see *Eluate evidence* in the Specimens chapter). The link is audited and cannot point to the eluate itself or to another eluate. The default comes from Preferences.
- **Expiration Date** is the specimen dating date. Preferences can pre-fill it from the specimen-dating setting. Clear the date if this specimen should not expire.
- **DAT polyspecific**, **DAT IgG**, and **DAT C3** are the direct antiglobulin test results: NT, Negative, W+, 1+–4+, or MF (mixed field). Any reactive result makes the DAT positive for the pattern notes. The DAT is negative only when every recorded result is negative. C3 reactive with IgG negative is noted as more typical of cold or complement-mediated reactivity. A mixed-field DAT is read against the transfusion record in the same way as a mixed-field autocontrol. IgG and C3 changes are audited and locked after an identification is confirmed.
- **Transfusion status** is Unknown, Not transfused, or Transfused. Analysis reads this field before it reads Notes.
- **Last transfusion** is the date of the most recent red-cell transfusion. It is available only when the status is Transfused. A date in the future is refused.
- **Products / units** records what was given, if known: Red cells, Whole blood, Granulocytes, Platelets, Plasma, or Cryoprecipitate, and the number of units (1–999).
  - If the products are recorded and none carry red cells (only platelets, plasma or cryoprecipitate), a recent transfusion does not make the phenotype unreliable, and the analysis note says why.
  - Plasma-containing products (whole blood, platelets, plasma) add a note that antibodies can be passively transferred.
  - Leave them unticked when not known; the phenotype is then treated as after a red-cell transfusion.
  - Changes are audited and shown on the Timeline.
- **Pregnancy** is Unknown, Not pregnant, Pregnant, or Recently pregnant. Recently pregnant requires the date the pregnancy ended. Pregnant, or a pregnancy that ended within the Preferences dating look-back, applies the specimen-dating check in the same way as a recent transfusion.
- **RhIG given** is the date Rh immune globulin was last given. If anti-D is suspected or confirmed within the Preferences RhIG window after that date, analysis notes that passive anti-D is possible.
- **Phenotype** is the serologic type, for example R1r, K−, Fy(a−b+). Analysis does not use the phenotype to exclude alloantibodies when the last transfusion falls within the Preferences recent-transfusion window, or when the status is Transfused with no date, unless the recorded products carry no red cells.
- **Genotype** is the predicted type from molecular results, for example RHCE*ce/ce. It stays available for review after transfusion. It is evidence for the reader, not a diagnosis.
- **Previous antibodies** records antibodies already known for this patient, for example anti-E.
- **Active** hides the specimen from the default lists when it is unchecked. Turn on **Show Inactive** to see it again.
- **Notes** holds free text such as medications or why the workup was ordered. When Transfusion status is Unknown, analysis still checks Notes and Phenotype for wording such as "transfused". Analysis names that keyword check in Patient Typing, so record the status instead. When the status is Not transfused, the status decides and any transfusion wording in Notes is named for review.

Every field is audited. Creating a specimen writes an audit entry. Changing type, expiration, Active, notes, phenotype, genotype, previous antibodies, or DAT polyspecific writes one entry listing only the fields that changed, with their old and new values, and the timeline shows *Specimen details changed* with the field names. Saving without changing anything writes nothing. Each change to the transfusion status or date is written to the audit log with the old and new values. The fields cannot be changed after an identification is confirmed.

**Save** writes the record. The whole record is saved together: if any value is refused (for example an eluate source that does not exist, or a record locked by a confirmed identification), nothing from that save is kept, no audit entries are written for it, and the message says so. **Cancel** discards the changes. **Help** opens this chapter.

---

# Attach a panel

This dialog links a panel lot to the specimen you have selected.

1. Open **Specimens** and select the accession.
2. Click **Attach Panel**.
3. Use **Find** to narrow the list by name, lot, vendor, or expiration.
4. Select the lot. Each row shows the panel name, lot number, and expiration date.
5. Click **Attach**, or double-click the row.

The panel then appears under **Linked Panels** and can be chosen on the Reactions tab. **Detach** on the Specimens tab removes the link. Detaching does not delete the panel lot or any grades already stored.

**Cancel** closes the dialog without linking. **Help** opens this chapter.

---

# Titers and prenatal assessment

## Titer history

The **Titer history** section on the Specimens tab lists every antibody titer from all of the patient's specimens (same MRN), sorted by antibody and then by collection date. Each row shows the collection date, specimen, antibody, method, titer and titration score. The small chart plots each antibody and method as a line (1:1, 1:4, 1:16 … on a doubling scale), with the critical titer as a dashed red line.

Titers come from two places:

- **Recorded titers.** Choose **Record titer…** and enter the antibody (for example anti-D; anti-K and anti-k are different antibodies), the method, the endpoint titer (1:1 to 1:4096), an optional score (0–300) and the test date. Each save is written to the audit log (`add_titer`). **Delete titer…** removes a recorded titer after you give a reason (`delete_titer`). A titer can be recorded after the identification is confirmed, but not on a cancelled investigation.
- **Titer grid.** When a specimen's confirmed identification is a single antibody, the Dil1–Dil128 columns of each run give that run's endpoint (the highest dilution graded positive) and score (4+ = 12, 3+ = 10, 2+ = 8, 1+ = 5, w+ = 2). With no or several confirmed antibodies the grid cannot be attributed to an antibody, so record the titer instead.

A row is highlighted when:

- **FOURFOLD RISE**: the titer is two or more doubling dilutions above the previous specimen titrated by the **same method** (for example 1:16 → 1:64). Titers done by different methods are never compared; the method name is compared ignoring capitals.
- **AT/ABOVE CRITICAL TITER**: the titer is at or above the lab's critical titer for that antibody.

When the selected specimen's own titer is flagged, a red **TITER ALERT** banner shows at the top of the details. An open specimen (not confirmed-and-closed, not cancelled) whose own titer is at or above the critical titer is listed on the Worklist under **Critical titer**, with the urgency *Notify*. These flags are decision support: follow the laboratory's protocol, for example notifying the provider.

## Critical titers (Preferences)

**Critical titers** is a list such as `anti-D=16; anti-K=8` (the default). Each value must be a power of two; `anti-D: 1:32` is also accepted. An antibody that is not listed has no critical titer. Leave the box blank for none. Changes are written to the audit log (`update_titer_settings`) and transfer with the Preferences export.

## Prenatal / HDFN assessment

For a pregnant patient the **Prenatal / HDFN assessment** section opens by itself. **Edit prenatal details…** records:

- Gestational age at collection as weeks + days, or the estimated delivery date (EDD). Without weeks, the gestational age is computed from the EDD (280 days).
- Whether Rh immune globulin (RhIG) was given in this pregnancy and when. A RhIG date sets RhIG given to Yes; a date with No is refused.
- The father of baby's typing for the antigens he was tested for: negative, or positive homozygous, heterozygous, or zygosity unknown.
- Notes.

Each save is audited (`add_prenatal`, `update_prenatal`) with the before and after values. The assessment is rebuilt from the record, the identification and the titer history each time the specimen is shown. For each antibody (confirmed on this specimen, else suspected by the analysis and labelled *not confirmed*, plus antibodies titered on this specimen and antibodies confirmed earlier for the MRN) it gives:

- The HDFN risk from the table in HemoIQ (severe for anti-D, anti-c and anti-K; mild to severe for many others; not associated for anti-Lea, anti-Leb, anti-P1 and anti-Xga). The table cites the AABB Technical Manual (20th ed., 2020) and Mollison's Blood Transfusion in Clinical Medicine (12th ed., 2014).
- The predicted fetal antigen probability from the father's typing: negative 0%, homozygous 100%, heterozygous 50%, zygosity unknown 50–100%. This assumes the named partner is the biological father.
- The latest titer and whether it is below, or at or above, the critical titer, and a fourfold rise.
- **Possible passive anti-D** when anti-D is assessed and RhIG was given within the **RhIG passive window** (Preferences) before collection. A low titer (1:4 or less) is pointed out. Passive and immune anti-D cannot be told apart serologically.
- The lab's follow-up note: **Prenatal note at critical** when any titer is at or above the critical titer, otherwise **Prenatal note below critical** when a clinically significant antibody is present. Both notes are set in Preferences.

The assessment is printed in the Clinical Identification and Specimen Summary reports. It is decision support and does not replace the judgement of the laboratory and the obstetric provider.

---

# Compare investigations

**Compare…** on the Specimens tab, or on the Investigations search of the Search tab, opens a read-only window with the patient's investigations (every specimen with the same MRN), newest first. Tick two to four of them. The comparison shows one column per investigation, oldest on the left, and one row each for the collection date, status, panels and lots, final identification, suspected antibodies with their scores, ruled-out antibodies, phenotype, DAT, autocontrol, titers and comments. Rows whose values differ are highlighted.

**Differences** lists, between each investigation and the ones before it:

- **New antibody**: an antibody found (confirmed, or suspected when nothing is confirmed) that no earlier investigation found.
- **No longer detected**: an antibody found on the previous investigation but not on this one. Antibodies can fall below detection; keep providing antigen-negative units.
- **Phenotype change**: an antigen typed + on one investigation and − on the next. Check for a sample from the wrong patient (wrong blood in tube), recent transfusion or transplant before reporting. Antigen names are compared with their case (K and k are different antigens).
- **DAT change**: negative on one, positive on the next, or the reverse.

Nothing in this window changes data, and a difference is decision support for the technologist to review.

---

# Clinical workup and transfusion requirements

The **Clinical workup and transfusion requirements** section on the Specimens tab, and the **Clinical workup…** window it opens, gather the records a difficult workup needs. Everything here is decision support for trained staff: it never confirms, adds or removes an identification, and the requirements are a review list, not an order. Every entry is checked against your permissions and written to the audit log.

The section opens by itself when something needs attention: the specimen is past its validity window, an evanescent antibody is in the history, a warm-autoantibody picture is present, a critical result has not been called, or the lab requires a grid review that is not done.

## Antibody history card

The card lists every antibody confirmed on any of the patient's specimens (same MRN), with the first and last confirmation dates and how many specimens confirmed it. Antibodies in the lab's **Evanescent antibodies** list (Preferences; by default Jka, Jkb, Fya, Fyb, E) are highlighted and labeled **EVANESCENT**: these antibodies can fall below detection and cause a delayed hemolytic reaction, so antigen-negative units are still required. Analysis adds a note when an evanescent antibody in the history is not suspected on the current specimen. The card is printed on the Specimen Summary and Clinical Identification reports.

## Transfusion requirements

The requirements are collected from:

- every antibody confirmed for the patient (anti-K gives K−, anti-Jka gives Jk(a−)). Anti-M, anti-N, anti-P1, anti-Lea, anti-Leb and anti-Lua are marked "per lab policy", because they are often not clinically significant;
- the patient record's structured **Antigen-negative units** list;
- anti-CD38 therapy, which adds K− (see below);
- **special products** you add on the **Transfusion requirements** tab: irradiated, CMV-safe, washed, HbS-negative, IgA-deficient donor plasma, volume-reduced, or other (with a description). **Remove…** needs a reason.

Because they belong to the MRN, the requirements carry forward to every new specimen of the patient. They appear on the Specimens tab and in the reports.

## Warm autoantibody workup

The **Warm autoantibody** tab shows the DAT (polyspecific, IgG and C3, from the specimen record) and the autocontrol of each run (the AC row of the grid). When the IgG (or polyspecific) DAT is positive and the autocontrol reacts or the untreated panel is panreactive, HemoIQ suggests an adsorption plan:

- **Alloadsorption** when the patient was transfused within the recent-transfusion window (Preferences), when the date is not recorded, or when the transfusion status is unknown: transfused donor cells in the sample would adsorb alloantibody. Use R1R1, R2R2 and rr cells (at least one K−, Jk(a−) and Jk(b−)) or phenotype-matched cells.
- **Autoadsorption** with the patient's own treated cells otherwise.

Record each adsorbed aliquot: the method, the adsorbing cells, the antigens on them, the number of adsorptions, and the panel run tested with it (add the run with the matching serum treatment on the Reactions tab first). For each aliquot HemoIQ lists the antibodies ruled out on that aliquot's panel (nonreactive antigen-positive cells, with the lab's dosage rules) and, for an alloadsorption, the antibodies the aliquot **cannot** exclude because the adsorbing cells carry the antigen. Record the antigens on the adsorbing cells; without them the aliquot's rule-outs cannot be interpreted. The analysis adds the plan and the aliquot results as WORKUP notes.

## RhIG and passive anti-D

Record each Rh immune globulin dose (date and, if known, the dose in µg) on the **RhIG and medications** tab. Doses belong to the patient. When anti-D is suspected or confirmed within the lab's **RhIG passive window** (Preferences, default 84 days) after a dose, or after the RhIG date on the specimen, analysis flags **Possibly passive anti-D** and explains the timing. When an anti-D titer is recorded, the note says whether it is in the range usually seen with passive RhIG (4 or less) or above it.

Within that window the reactions are also read. When the D+ cells react 1+ or weaker (apart from cells explained by other suspected antibodies) and no D− cell reacts (again apart from cells another suspected antibody, or the best antibody set, explains: a K+ D− cell reacting because of anti-K does not count), the finding is **Probably passive anti-D**; otherwise it stays **Possibly passive anti-D**. The note gives the days since the dose and recommends an anti-D titer (passive anti-D is usually 4 or less) and a repeat sample after the window. Other reactivity is worked up as usual: the finding rules nothing out and identifies nothing.

## Anti-CD38 therapy (daratumumab)

Tick **Patient receives anti-CD38 therapy** and save (the drug defaults to daratumumab). When the untreated panel is then panreactive, analysis recommends testing DTT-treated cells and explains that DTT destroys Kell antigens, so anti-K cannot be excluded on them: K− units are added to the transfusion requirements.

When no anti-CD38 therapy is recorded but an untreated run reacts uniformly at the antiglobulin phase with a nonreactive autocontrol, a negative or weak DAT and no DTT run on file, the workup notes say the picture fits an antibody to a high-prevalence antigen and also anti-CD38 interference: ask whether the patient receives an anti-CD38 antibody, and test DTT-treated cells (or use anti-CD38 neutralization) if so or if the history is unknown. HemoIQ does not report anti-CD38 interference in that case.

## Critical-result calls

When an identification is confirmed, each antibody in the lab's clinically significant (ACS) list that was not confirmed on an earlier specimen of the patient is a **new clinically significant antibody**. Record the call on the **Critical-result calls** tab: the antibodies, who was notified, when (blank means now), whether the result was read back, and notes. The caller is your login. Until every new antibody has a call, the Worklist lists the specimen under **Critical result** (for identifications confirmed within the **Critical-call look-back**, Preferences, default 30 days; 0 turns it off). The calls print on the reports.

## Eluate interpretation

For an eluate, or a specimen with linked eluates, HemoIQ combines the source specimen's DAT, the recent transfusion and the eluate panel into a suggested interpretation:

- **alloantibody**: a specificity in the eluate. After a recent transfusion this suggests alloantibody coating donor cells (possible delayed serologic or hemolytic transfusion reaction); without a transfusion, consider autoantibody with apparent specificity or passive antibody.
- **warm autoantibody**: the eluate is panreactive.
- **nonreactive eluate**: with a positive DAT, consider drug-related or ABO antibody, an antigen not on the panel, or complement-only coating.

## Specimen age

When the patient was transfused or pregnant within the **Dating look-back**, a specimen is valid for **Specimen dating days** after collection (default 3). Otherwise it is valid for **Untransfused validity** days (Preferences; 0, the default, means no limit). An older specimen shows a red warning on the Specimens tab, is listed on the Worklist under **Specimen age** while the investigation is open, and analysis adds a note. Collect a new specimen.

## Bench worksheet

**Bench worksheet** opens the Reports tab on a printable blank grid for the specimen: each linked panel with its antigen typing, blank IS, 37, AHG and CC cells (and the lab's extra phases), an autocontrol row and signature lines. Print it or save it as PDF, grade on paper, then enter the grades in HemoIQ.

---

# Second-technologist grid review

A second technologist can verify the reaction grid before the identification is confirmed, to catch transcription errors at the source. Turn it on for the whole lab with **Require a second technologist to verify the reaction grid before confirmation** in Preferences. When it is off, the review is optional.

## Reviewing

Select the specimen on the Specimens tab, open **Clinical workup and transfusion requirements** and choose **Second grid review…**. The window lists every graded tube (run, cell, phase and the grade entered).

- Read each tube yourself. Leave **Second reading** blank when you agree.
- Type your own grade when you read it differently. The row turns red and shows the discrepancy.
- Rows changed since the last review are highlighted in yellow.
- Choose **Record review**. With no discrepancy the grid is **verified**; with discrepancies the review is recorded as **discrepant** and the grid is not verified. Correct the grid on the Reactions tab and ask for the review again.

The reviewer must be a different login from everyone who entered or cleared grades on the specimen (taken from the audit log). Each review is written to the audit log (`grid_review`) with the outcome, the discrepancies and a fingerprint of the grid.

## What a verification covers

A verification covers exactly the grid that was reviewed. Any later change to a grade makes it out of date: the status says how many grades changed, and the next review highlights them.

When the lab requires the review, **Confirm** on the Analysis tab is refused until the current grid is verified, and the Worklist lists the specimen under **Grid review**. The review never changes a grade or the analysis.

---

# Panels

The Panels tab stores panel lots and the antigen profile of each cell. Analysis uses this grid together with the grades you enter.

## List

- **Typing** shows how completely each lot is typed, counting the cells but not the autocontrol. For example, *24 antigens · Fya partial · cell 3 untyped*:
  - the number is how many antigens are typed on every cell;
  - **partial** antigens are typed on some cells but NT on others;
  - **untyped** cells have nothing typed positive.

  Partial and untyped usually mean the antigram entry is unfinished, and the column turns amber. Antigens that are NT on every cell are simply not on the antigram. A new lot shows **Not typed**. The column updates when you save typing.
- **Find** filters by name, lot, vendor, or expiration date. Find is unavailable while you are editing antigens. The name and lot stay on screen in full. If the list is narrowed, a long name is shortened and the full name shows when you point at it.
- Selecting a lot updates the status line to name that panel and its lot. Opening a cell from Search brings that lot fully into view in the list, including when it is the last lot, names that cell, highlights it on the antigen grid, and brings the antigen from the search into view. When several antigens are set, those columns are shown first and stay on screen with the cell when that panel is scrolled, so the earlier one stays beside the later one. Choosing another lot restores the panel's own column order.
- **Add** creates a lot. **Details** edits the name, lot, vendor, cell count, and expiration. **Copy** duplicates a lot so you can start a new lot from an existing antigram.
- **Edit** turns on antigen editing for the selected panel. **Save** writes only the cells you changed and records each change (for example *Cell 3 Jka: + → -*) in the audit log. If the lot holds test history (recorded reactions or a confirmed identification), Save lists the changes and asks for a reason, such as the vendor's corrected antigram; without one nothing is saved. The edit then appears on the timeline of every specimen tested with the lot. **Delete** removes the lot after you confirm. A lot that holds test history cannot be deleted: if any reactions were recorded on it, or it is linked to a specimen with a confirmed identification, HemoIQ refuses and says why. Deactivate it instead so it is no longer offered for new testing. Deleting a lot that is only linked (no reactions, no confirmed identification) removes the links too, and the audit entry lists the specimens. Importing a lot that is already stored never replaces one that holds test history, and an import or copy that fails part-way leaves the stored panels exactly as they were.
- **Show Inactive** includes lots that are not active. Imported lots stay inactive until you review them.
- Yellow rows are nearing expiration. Red rows are expired.

## Bring a lot in

- **Import** creates a panel from a lot sheet: CSV, JSON, XML, Excel (.xlsx) or a PDF antigram with a text table. The sheet uses a header row such as Cell, D, C, c, and the rest of the antigens.
- **Excel workbooks with several sheets:** cover, instruction and legend sheets are skipped; HemoIQ reads the first sheet that has a Cell column and antigen columns. When more than one sheet reads as an antigram (one lot per sheet), you choose which sheet to import; import the file again for each other lot. A vendor workbook imported from **Download…** uses the first antigram sheet, and the panel notes name the sheet and how many antigram sheets the workbook had.
- **PDF antigrams:** HemoIQ reads the table from the PDF's text, page by page. A page without its own header row continues the columns of the page before. Rows that start with a number but hold too little typing, such as footnotes, are skipped. A blank under an antigen is stored as NT, never negative. The panel details are pre-filled with the lot and expiry found in the PDF, and the import review lists what could not be read. A scanned (image-only) PDF cannot be read this way.
- **Download…** opens the vendor catalog, or lets you import a vendor PDF or CSV you already have.
- After an import, the review dialog lets you **Activate now** or **Keep inactive**. You can also select an inactive lot later and click **Activate**.
- **Antigen coverage at activation:** activating a lot compares it with the previous lot from the same vendor and product line. The prompt lists antigens the previous lot typed on every cell but this lot types on fewer cells, or none, for example "Fya (2 of 3 cells)". Antigens on the ACS list are named, because fewer cells will be available to rule them out. Untyped cells stay NT and are never used as antigen-negative. If you activate anyway, from the Panels tab or **Activate now** after an import, the audit log records the gaps and the previous lot.
- **Artifact** opens the retained import file and its SHA-256 hash.
- **Export** saves the selected antigen grid as CSV. **Antigram** saves a bench-copy PDF that leaves out an antigen column that is NT on every cell. A cell that is NT in a shown column prints NT. A typed minus stays a minus.

## Antigen grid

The grid on the right is the antigram. Press **Edit** before changing it.

Each antigen value is one of **+**, **-**, **++** (homozygous) or **NT** (not tested). HemoIQ stores nothing else: a value such as 0 or w is refused with the cell and antigen named, and an import lists such values in its review instead of storing them.

- Click a cell, or press Space or Enter, to cycle **NT → + → ++ → −**. Antigens without an antithetical pair skip ++.
- Press **+**, **−** or **N** to set the current cell to +, − or NT directly.
- **Fill NT with −** types every NT cell in the selected antigen column as negative, skipping the autocontrol. For a new lot, enter the positives from the vendor antigram, then fill each column the antigram lists. Leave antigens the antigram does not list as NT. Nothing is stored until **Save**, which audits each change.
- A new cell starts as NT. Green is + or ++. Light gray is a typed −. NT means the antigen was not typed, which is not the same as negative.
- An antigen column that is NT on every cell is hidden. Press **Edit** to show those columns and type them. Save or Cancel hides them again if they are still NT.
- Drag column headers to reorder while editing.
- **Save** writes the grid (Ctrl+S does the same on this tab). **Cancel** leaves edit mode without saving.

**Add antigen…** adds a non-standard antigen from the warehouse catalog to this panel only. Every cell starts as NT (not tested), so analysis treats the antigen as unknown until you type each cell with **Edit**; a new column is never assumed negative. **Remove antigen…** drops one of those extra columns. If any cell is typed for that antigen and the lot holds test history, removal is refused because the typing is evidence behind past results; mark wrong values NT with **Edit** instead. Adding, removing, and reordering antigen columns are recorded in the audit log. **Compare…** diffs this antigram against another stored lot.

Antigen typing on the grid is the profile analysis uses. A blank or NT antigen is not treated as negative.

## Selected cell inventory

**Selected cell inventory**, below the panel list, keeps single cells and rare-cell vials that are not part of a full panel, for example a Jk(a-b-), Lu(b-), K+k- or Vel- cell from a reference lab. Expand it to see each cell's label, antigen profile, vials on hand, status, expiry and storage location. The header counts the cells in stock and any that are expired or expiring.

- **Add cell…** and **Edit…** open a form: cell label, antigen profile typed as text (`Jk(a-b-) K+ k- Fy(a+b-)`; names are case-sensitive, so K and k differ), special types, source, lot, expiry (yyyy-MM-dd), vials, location and notes. The form shows how the profile was read.
- **Use 1 vial** records one vial taken for testing. At zero the cell is marked **Used up**. An expired, used-up or inactive cell cannot be used.
- **Mark used up**, **Mark expired** and **Reactivate** set the status.
- **Find** takes a profile (`Jk(a-b-)`, `K+ k-`) or words in the label, source, lot, location or notes. **In stock only** hides cells that are used up, expired or out of vials.

Every add, edit, vial use and status change needs a role that can record results and is written to the audit log with the values before and after.

Active cells that are expired or expire within the expiration warning are listed on the Worklist as **Expired selected cell** or **Expiring selected cell**.

On the Analysis tab, **Selected Cells** also lists the in-stock inventory cells that would help separate the remaining candidates, scored the same way as panel cells. They are testing suggestions, not identifications.

---

# Panel details

This dialog creates a lot, edits its details, or copies an existing lot. Antigen typing for each cell is entered on the Panels grid after you save the details. The cells of a new lot start as NT (not tested), never as negative, so a lot whose antigram has not been entered cannot be read as antigen-negative. The Worklist lists it as **Untyped cells** until the typing is in.

Editing the details keeps every cell's typing. Changing **Number of Cells**, **Starting Cell #** or **Include AC** adds the new cells as NT and removes only the cells that fall outside the new range. Removing a cell with recorded grades is refused, because its typing is the evidence behind those results. Keep the range, or copy the panel to a new lot. A lot number that another stored panel already uses asks for confirmation before saving.

## Fields

- **Panel Name** is the name shown in lists.
- **Lot Number** and **Vendor** identify the manufacturer lot.
- **Number of Cells** is how many donor cells the panel contains. The usual screen-and-panel size is 16, but enter the count printed on the lot sheet.
- **Starting Cell #** is the first cell number. Enter 12 if this panel begins at cell 12.
- **Expiration Date** drives the expiring and expired warnings on the Worklist and Panels list.
- **Include AC** adds an autocontrol row.
- **Active** makes the lot available for new work. Leave it unchecked until an imported antigram has been reviewed.
- **Catalog #** and **Product line** describe the vendor product.
- **Enzyme treated** marks a lot that was manufactured as an enzyme-treated panel.

Imported lots may show a short note about the retained source file. Open **Artifact** on the Panels tab to see the hash and preview.

**Save** stores the details. **Cancel** closes without saving. **Help** opens this chapter.

## Read barcode

**Read barcode…** reads the barcodes, QR codes and DataMatrix codes on a scanned antigram sheet or panel box. It accepts a PNG, JPEG, TIFF, BMP or GIF image, or a scanned PDF. It understands GS1 data (GTIN, lot, expiry and serial) and plain text such as "LOT 12345 EXP 2027-03-31".

- A blank **Lot Number** or **Expiration Date** is filled in from the barcode. Check it against the box.
- A lot or expiry that differs from what is already in the dialog is flagged in red as a **BARCODE MISMATCH**. Your entry is kept. Decide which is right before saving.
- A PDF whose pages have no embedded image (for example a vendor PDF drawn as text) has nothing to decode, and the dialog says so.

---

# Download from vendor

Open this dialog with **Download…** on the Panels tab. It can refresh a public vendor lot catalog or import a PDF or CSV you already downloaded.

## Catalog download

1. Choose a **Vendor**.
2. Click **Refresh lots**. The application contacts that vendor’s published catalog. It does not accept an address you type in.
3. Select a row. Columns are product, lot, expiration, catalog number, and whether the lot is enzyme-treated.
4. Click **Import selected**.

The status line under the vendor list tells you whether the catalog loaded. If a vendor has no live catalog, use **Import vendor file…** instead.

## File you already have

**Import vendor file…** asks for a vendor PDF or CSV. The same review step follows either path: the new lot stays inactive until you activate it, and the source file is kept so you can open it from **Artifact**.

**Close** leaves the dialog. **Help** opens this chapter.

A downloaded antigram is still source material. Compare it with the lot sheet before you activate the panel and use it for a workup.

## Barcode check

When you import a vendor PDF with **Import file…**, HemoIQ also reads any barcodes or QR/DataMatrix codes in the PDF's images. It compares their lot and expiry with the ones read from the sheet's text. If the text has no lot or expiry, the barcode's value is used. If they disagree, a **Barcode mismatch** warning lists both values and asks whether to import anyway, and the import review repeats the warning. HemoIQ never replaces the text's value with the barcode's. A PDF with no embedded image says that no barcode could be read.

HemoIQ reads lot and expiry from GS1 barcodes (AI 10 lot, 17 expiry) and from ISBT 128 data structures (022 or 018 lot, 004 or 005 expiry, 021 or 017 manufacturer and catalog number). An ISBT 128 lot padded with leading zeros is read without them, with a note to check it against the box.

Antigen typing is **not** read from barcodes. No reagent vendor publishes a barcode format for antigram typing, and the ISBT 128 red cell antigen structures describe donor units, not reagent cells. Enter or import the typing from the antigram.

Scanning a panel box's GS1 or ISBT 128 barcode into **Go to** (or anywhere outside a text box) finds the panel by the lot in the barcode.

---

# Review an import

Imported panels stay inactive until a qualified user reviews them. This dialog opens after **Import**, **Download…**, or **Activate** on a lot that still needs review.

The text box summarizes what was read: panel name, lot, vendor, cell count, and any parse notes. Read it against the manufacturer antigram.

It also covers:
- **Prior lot:** when an earlier lot of the same vendor and product line is stored, the summary says which antigen columns were added or removed.
- **Typing:** how completely the new lot is typed, in the same format as the Panels list Typing column.
- **Reading the source file:** notes from the reader, such as a PDF antigram that spans pages, rows that were skipped, or values that were blank on the sheet and stored as NT.
- **Partly typed antigens:** any antigen the prior lot typed on every cell but the new lot types on only some, for example *Fya (1 of 3 cells)*. That usually means a blank column on the vendor sheet or a parsing gap. The cells left blank are stored as NT, never as negative. Check those columns before activating.

- **Activate now** marks the lot active so it can be attached to specimens and used for reaction entry.
- **Keep inactive** saves the lot without activating it. It remains on the Panels list when **Show Inactive** is checked. You can activate it later with **Activate**.

Scores and rule-outs elsewhere in the application are analytical evidence, not a diagnosis. Activate a lot only after you confirm the antigram and the lot metadata.

**Help** opens this chapter.

---

# Import artifact

**Artifact** on the Panels tab opens the file that was kept when the selected lot was imported.

- The status text says whether the stored file is still present.
- **SHA-256** is the hash recorded at import. **Copy hash** puts it on the clipboard so you can compare it with a hash you compute yourself.
- **Path** is where the file was stored on this computer.
- **Preview** shows the contents when the file is text, such as CSV. PDF lots do not show a text preview; use **Open file** for those.
- **Open file** launches the file in the application Windows associates with it. **Open folder** opens the directory that contains it.

This view is the evidence of what was imported. It does not change the antigen grid. If the file is missing, the hash and path are still shown so you can see what was recorded.

**Close** returns to Panels. **Help** opens this chapter.

---

# Compare panels

**Compare…** on the Panels tab diffs the selected lot with another lot stored in the database.

1. The dialog titles the lot you started from.
2. Choose the other lot under **Compare with**.
3. **Typing** shows how completely each lot is typed, as in the Panels list Typing column: antigens typed on every cell, partially typed antigens, and untyped cells.
4. The explanation summarizes how the two antigrams differ. It names any antigen typed on every cell of the selected lot but not of the other, for example *Fya (9 of 11 cells)*. It also names cells on the other lot with nothing typed positive. Different donors explain different + and − values, but an antigen the earlier lot typed fully and the new lot types only partly usually means the new antigram entry is unfinished.
5. The grid lists each cell and antigen that does not match. **Selected** is the lot you started from. **Other** is the lot you picked. **Note** describes the difference.

Untyped antigens stay NT. An NT cell is not treated as negative, so a difference between NT and + is called out rather than hidden.

Use this when a new lot arrives and you want to see what changed from the previous lot, or when two imports of the same sheet should be identical. The comparison is a review aid. It does not change either panel and it is not an antibody identification.

**Close** returns to Panels. **Help** opens this chapter.

---

# Warehouse antigens

Some panels type antigens that are not part of the standard column set. **Add antigen…** on the Panels tab opens this list.

The prompt explains that the antigens you add become extra columns on this panel only. Antibody identification considers them only on panels that type them.

1. Select one or more antigens. The list shows the warehouse name for each antigen.
2. Click **Add**, or double-click a single antigen.
3. The new columns appear on the antigen grid. Press **Edit** and type each cell +, ++, −, or NT to match the lot sheet.

**Remove antigen…** opens the same style of list for columns that were added to this panel. Removing a column deletes that typing from this lot. It does not remove the antigen from the warehouse, and it does not change other panels.

**Cancel** closes the list without changing the panel. **Help** opens this chapter.

---

# Reactions

The Reactions tab is where you record IS, 37°C, AHG, and CC grades for each cell, plus any extra phases configured in Preferences.

## Choose the work

- **Find** filters the specimen list by accession, type, phenotype, previous antibodies, notes, or final ID.
- **Specimen** and **Panel** pick the accession and the lot. Grades load when you change specimen, panel, or run.
- **Run** selects which set of grades you are editing. The first run is the untreated panel. **+ Run** adds a treated or adsorbed run. **Delete Run** removes the run you are viewing. Changing the run updates the status line to name that run.

## While you enter grades

- **Compare** shows another run beside this one. Pick that run in the second list. Grade columns are named for the two runs. Rows that differ are highlighted, the Changed box is checked, and extra phases are included. The Changed box is display only.
- **Hide ruled-out** hides antigen columns already ruled out for this specimen. The setting can also be turned on by default in Preferences.
- **Show dosage** groups columns by blood-group system and marks homozygous ++, heterozygous +, or +/? when the antithetical antigen was not typed. This is display only. It does not change rule-out.
- **Load Reactions** reloads grades from the database.
- **Ctrl+V** on a phase cell (IS, 37°C, AHG, CC or an extra phase) pastes grades copied from a spreadsheet, starting at the selected cell.
  - One line fills one cell, going down.
  - A single column fills the selected phase. Several columns fill the selected phase and the phases to its right, in the order they appear on screen. For example, IS, 37°C and AHG copied together, with the IS cell selected.
  - Values are read like keyed grades: 0, w or w+, 1–4 or 1+–4+, MF, H, NT, plus the lab's grade synonyms from Preferences (for example neg = 0). A grade the lab's scale leaves out is refused. A blank value is NT, and a line with fewer columns is padded with NT.
  - A whole paste is one step for **Undo**.
  - Any other value cancels the whole paste and lists the line and column to fix, because an unrecognized grade would otherwise count as reactive.
  - The paste is also refused if it has more lines than there are cells below the selection, or more columns than phases to the right.
  - If any cell already has a different grade, HemoIQ lists the changes and asks before replacing them.
  - Pasted grades are unsaved until **Save**, and the unsaved-grade warnings apply to them.
- **Undo** (Ctrl+Z) and **Redo** (Ctrl+Y or Ctrl+Shift+Z) step back and forward through unsaved grid edits: a typed grade, a whole paste, **Fill 0s**, or a clear. Undoing every edit returns the grid to the saved grades, so nothing is left unsaved. The history starts again on **Save**, **Load Reactions**, or when you change the specimen, panel or run. Undo works only on the grid, never on saved grades.
- **Right-click** a cell for Undo, Redo, **Clear this cell's grades** (every phase on that row to NT) and **Clear all grades on the grid**. Both clears are unsaved, one undo step each, and change nothing stored until **Save**.
- **Pop out antigram** opens the antigram and grades in a separate window you can move to a second monitor. It is read-only, follows the specimen, run and grades on the Reactions tab, remembers its size and position, and closes with HemoIQ.
- **Save** writes grades without running analysis. Ctrl+S does the same.
- **Save & Analyze** writes grades, runs analysis, and shows a green or red banner with the result.
- **Unsaved grades** are protected in three places:
  - Changing the specimen, panel or run asks whether to discard them.
  - **Run Analysis** on the Analysis tab, for the same specimen, explains that analysis uses saved grades only. **Yes** saves them first, with the usual expired-lot and change-reason checks. **No** analyzes without them. **Cancel** does nothing.
  - Quitting HemoIQ lists the unsaved grades, and an unfinished antigram edit on Panels, and asks before quitting. **No** is the default.
- **Recovery after a crash:** while grades are unsaved, HemoIQ keeps a recovery copy on this computer, in `%LocalAppData%\HemoIQ\drafts`.
- **View only:** when the status bar says "view only" (a Read-only user, or a login that is not registered once users exist), the grid shows grades but cannot be edited. Grade keys and paste do nothing, Save and Fill negatives are disabled, no recovery copy is written, and the progress line starts with "View only".
- **Checked on save:** every grade must be 0, w+, 1+ to 4+, MF, H or NT. Common spellings such as "W", "2" or "mixed field" are stored in that standard form; anything else, such as "pos", is refused with the cell and phase named. Grades can only be saved for cells the panel has (and the autocontrol). If any row is refused, none of the grid is saved, so fix the value and save again.
  - **Save**, discarding the grades, or quitting normally removes it.
  - If HemoIQ closed unexpectedly (a crash, power loss, or the process ended), the next start says which specimen, panel and run, how many cells, and when they were last edited.
  - **Yes** puts the grades back on the Reactions tab, still unsaved, for you to review and **Save**. **No** discards them.
  - Recovered values are checked as grades, so an unrecognized value is not restored. Cells matching what is already saved are left out.
  - If the identification was confirmed in the meantime, the grades are listed but not restored.
- Saving graded results on a panel lot that has expired asks for confirmation first. If you record them anyway, analysis shows a REVIEW note and the Worklist lists the investigation as **Expired reagent**.
- The grid is saved as one unit: if any cell cannot be saved, none is. Cells you did not change are not rewritten and add nothing to the audit log.
- After the specimen has been analyzed, changing a recorded result (anything other than NT) asks for a reason. The prompt lists each change, for example *Cell 3 AHG: 2+ → 0*. Without a reason nothing is saved. The reason and the original value go into the audit log, and the timeline shows the reason on that entry. Entering a result in an empty or NT cell never needs a reason.
- **Fill 0s** sets remaining NT phases to 0. Check cells become 2+ when AHG is 0. Grades you already entered are left alone.
- **Clear** removes the grades on this run.
- **Clear** and **Delete Run** keep a copy of every deleted grade in the audit log and appear on the investigation timeline. After the specimen has been analyzed, deleting graded cells asks for a reason instead of Yes/No; without one nothing is deleted. Neither is possible once an identification is confirmed.
- **Help** opens this chapter.

A blue banner names the cell or serum treatment when the run is not an ordinary untreated panel.

## The grid

Phase column headers use the lab's method names from Preferences (for example LISS-IAT for AHG); the grades are still stored under the built-in phase. The grade list on each cell is the lab's grade scale, in its order.

Antigen columns come from the panel. A column that is NT on every cell is hidden. A typed minus stays. Red header text means that antibody is ruled out for this specimen. A strikethrough header means the antigen is destroyed by the cell treatment, so that column cannot support a rule-out on this run.

Row colors: blue when no grades have been entered, green when the row contributed to a rule-out. Phase cells use yellow for w+ or 1+, orange for 2+, red for 3+, 4+, or hemolysis, and purple for mixed field. A pink CC cell is invalid when AHG is 0.

Mixed field on the autocontrol (AC) row is read against the specimen's transfusion record. After a recent transfusion, analysis notes that alloantibody may be coating surviving donor cells and suggests a DAT and an eluate. If the status is Not transfused, the note asks you to review transfusion history, transplant, and the specimen. If the status is Unknown, it asks you to record the status. Mixed field on a panel cell is still treated as reactive evidence. None of these notes changes the suspected or ruled-out lists.

## Keyboard

Click a phase cell, then type:

- **0–4** writes 0, 1+, 2+, 3+, or 4+.
- **W** writes w+. **M** writes MF. **H** writes hemolysis. **N** or **Delete** writes NT.
- A one-letter grade synonym from Preferences (for example P = 2+) also works as a key. A key for a grade the lab's scale leaves out does nothing.
- **Ctrl+Z** undoes and **Ctrl+Y** redoes the last unsaved edit.
- **Enter** moves to the next phase, then to the next cell.

**Keyboard grading** (the check box beside Undo and Redo) lets you type grades as you would in a spreadsheet. In a phase cell, type `0`, `w` or `w+`, `1+` to `4+` (the `+` is optional), `MF`, `H` or `NT`, or one of the lab's grade synonyms. The grade is written as soon as what you typed can only mean one grade, and the cursor moves to the next phase, then to the first phase of the next cell. When a synonym starts like another grade (for example *neg* and *NT*), keep typing or press **Enter**. **Backspace** goes back one cell without changing its grade; retype to replace it. Each grade is one step for **Ctrl+Z**. A character that is not a grade on the lab's scale is refused and the status bar lists the grades.

**Touch mode** (Preferences) makes the rows taller. Tapping a phase cell opens a grade picker with a large button for each grade on the lab's scale. Choosing one writes it, as one undo step, and moves to the next cell. **Cancel**, **Esc** or a tap outside closes the picker.

A ruled-out antigen cell (slashed) explains itself: hover over it to read why, taken from Explain Analysis for this cell and that antibody. The text comes from the specimen's last saved analysis; before the first Save & Analyze the tooltip says so.

## Limit the rows you see

**Filter** shows only cells positive for one antigen. The autocontrol stays visible. Hidden cells are still saved and still analyzed.

When an antigen is selected, the zygosity list can limit the rows to homozygous or heterozygous expression. The sort list reorders the visible rows and does not change stored cell numbers. The text beside the lists explains the filter that is in effect.

w+, MF, and hemolysis count as reactive. They cannot be used to rule an antibody out. Extra-phase reactivity is recorded and shown, and it does not by itself rule out an antibody.

---

# Add a run

**+ Run** on the Reactions tab opens this dialog. A run is a second set of grades for the same specimen and panel, after a cell treatment or a serum treatment.

## Cell treatment

- **Untreated (None)** is an ordinary panel.
- **Ficin-treated** or **Papain-treated** is an enzyme-treated cell panel. Antigens destroyed by the enzyme are marked on the grid and are not used to rule antibodies out.
- **DTT-treated** is a dithiothreitol-treated cell panel. Kell-system antigens destroyed by DTT are handled the same way.

## Serum treatment

- **None** tests untreated serum.
- **Prewarmed serum** records a prewarmed test.
- **Absorbed: R1R1 (DCe/DCe)**, **Absorbed: R2R2 (DcE/DcE)**, and **Absorbed: rr (ce/ce)** are allogeneic adsorptions.
- **Autoadsorption** is an autoadsorbed aliquot.
- **Absorbed: phenotyped allogeneic cells** is an allogeneic adsorption whose cells you describe in **Adsorbing cells' phenotype**.

## Adsorbing cells' phenotype and completeness

For an adsorbed aliquot, **Adsorbing cells' phenotype** records the antigens of the adsorbing cells, for example `R1R1 K- Jk(a-) Fy(a+b-)`. Antibodies to antigens typed + on those cells count as removed from the aliquot, so they are not ruled out or scored on it. Antibodies to antigens typed − are expected to remain. Untyped antigens are unknown. On an R1R1, R2R2 or rr run the phenotype adds to the fixed profile: it can add antigens (K+) or correct one. **Adsorption completeness** records whether the adsorption was shown to be complete. Both are blank unless the serum treatment is an adsorption. They are stored on the run and written to the audit log, and the Special Panels tab shows the adsorption assessment.

The italic note under the lists explains what the selected combination will mean when you analyze.

## Label and grades

**Label** is optional. Leave it blank and the application names the run from the treatments you picked.

**Copy grades from the current run** starts the new run with the IS, 37°C, AHG, and CC grades already entered on the run you were viewing. Uncheck it to start from a blank grid. You can edit every grade after the run is created.

**Add Run** creates the run and selects it. **Cancel** leaves the runs unchanged. **Help** opens this chapter.

Compare the new run with the original from the Reactions tab by turning on **Compare**. Treatment inferences and adsorption findings appear on the Analysis tab under **Special Panels**.

---

# Analysis

Analysis computes rule-outs, scores, and pattern statistics from the grades and the antigram. The results are analytical evidence for a qualified professional. They are not a diagnosis, and the application does not release blood.

## Top of the tab

- **Find** filters specimens by accession, type, phenotype, previous antibodies, notes, or final ID.
- **Specimen** selects the accession to review. Selecting a specimen updates the status line to name that accession.
- An orange **Analysis is stale** warning says why the results shown are out of date. Either grades were saved after the last run, or analysis rules or clinical Preferences changed after it, or the identification rule for this analysis was set or cleared after it (for investigations without a confirmed identification). Click **Run Analysis** again before you rely on the tabs. The status strip on Specimens, the Worklist and the Pending Work report all use this same rule.
- **Enter Reactions** jumps to the Reactions tab for this specimen.
- **Clinical Report** opens the clinical identification report.
- **Run Analysis** recalculates every inner tab.
- **Help** opens help for the inner tab you are viewing, or this overview if no inner topic is available.

## Identification rule for this analysis

The line under the toolbar states the identification rule the shown analysis used, for example **Identification rule: 3 + 3 or Fisher p ≤ 0.05 (lab default)**. The lab-wide rule (N + N, the method, or both) is set in Preferences and is the default for every analysis.

For one specimen you can use a different rule, for example **1 + 1** when only one antigen-negative cell of a rare type can be tested:

1. Open **Change the identification rule for this analysis**.
2. Choose **Cells (N + N)** (1 + 1, 2 + 2 or 3 + 3), the **Method** (Cell count, Fisher or Either), or both. **Lab default** keeps the lab's value for that part.
3. Enter a **Reason** and click **Use for this analysis**. Then click **Run Analysis**.

The rule is saved with the specimen and used every time it is reopened or analysed again, by the report too. It never changes Preferences. While an override is saved the line turns orange and reads, for example, **Identification rule for this analysis: 1 + 1, overridden by tech on 2026-12-30 10:15: reason. Lab default: 3 + 3 or Fisher p ≤ 0.05.** The same line is printed on the clinical report, the rule appears in the Summary's rule configuration, and the stored analysis records it with who set it, when and why. Results say which rule was met ("Meets 1 + 1").

Setting, changing or clearing the rule needs permission to record results and a reason. Each is written to the audit log (set_identification_rule_override, clear_identification_rule_override) and marks the analysis out of date until **Run Analysis** runs again. **Return to lab default** removes the override. A confirmed identification (or a cancelled investigation) is locked: clear the confirmation with a reason first, as for any other change, and confirm again after re-analysis.

When the engine has testing suggestions, they appear in the yellow **Suggestions** box under the toolbar. Read them as next steps, such as cells still worth testing. The box is ordered by priority. Warnings and REVIEW items come first, then important next steps, then informational notes.

The box shows the first three suggestions and stays short, so the tabs below remain visible. It scrolls if those three run long. **Show all N (+M more)** at its top right expands it to the full list, still in a scrolling box of limited height. **Show fewer** collapses it again. Each new analysis starts collapsed. The Analysis Results report and the clinical report print every suggestion.

## Inner tabs

- **Explain** lists every candidate with the evidence behind it.
- **Suspected Antibodies** shows scores and is where you enter and confirm the final ID.
- **Ruled Out** shows which antibodies met the rule-out count and which cells counted.
- **Pattern Matches**, **Combinations**, and **Dosage** are additional views of the same run.
- **Special Panels** covers enzyme and DTT rule-out gates, treatment inferences, and adsorption comparison.
- **Patient Typing** lines the candidates up against phenotype, genotype, and history.
- **Selected Cells** suggests unused panel cells that would separate the remaining candidates, and in-stock cells from the selected-cell inventory.
- **Heat map** shows every cell in every run against every typed antigen, marking the cells used to rule out (✕), consistent with (✓) or conflicting with (!) a suspected antibody, and those that cannot be evaluated (–).
- **Summary** is a single text review of the run.

Press **F1** on this tab to open the chapter for the inner tab that is selected. Confirm an identification only from **Suspected Antibodies**, and only after you have reviewed the evidence.

---

# Explain

The Explain tab lists every antibody candidate that has reviewable evidence. Scores and rule-outs are analytical, not a diagnosis.

## Candidate grid

- **Antibody** is the specificity.
- **Status** summarizes where that candidate stands, such as suspected or ruled out.
- **Reasoning** is one plain-language line built from the evidence: how the antibody was ruled out (the number of homozygous and heterozygous cells, and any cell of reduced quality), the dosage pattern or trend, the grade-aware likelihood ratio, its part in the multiple-antibody solver's set (member, possibly masked, explained by another antibody, or not separately demonstrated), the cells still needed for the lab's N+N rule, and the next test. For example: "anti-Jka: ruled out on 1 heterozygous cell (probably excluded); dosage pattern present; evidence favours anti-Jka 14.0:1; next: retest with a homozygous Jka+ Jkb- cell." The line names the rule this analysis used (the lab's, or this analysis's override). It is evidence for review, not a diagnosis. The same line opens the detail below the grid, the "why" tooltip on the Suspected Antibodies and Ruled Out rows, and the printed clinical report ("Reasoning per antibody").
- **Support** counts antigen-positive cells that reacted. Those cells support the candidate.
- **Blocks rule-out** counts antigen-positive cells that reacted, so they cannot be used to rule this antibody out. That column is not the same thing as **Conflicting cells (Ag− but reactive)** on the Suspected Antibodies tab. Conflicting cells are antigen-negative cells that still reacted.

Select a row to read the detail under the grid. The detail names the cells, the run, and the phases that produced the status, so you can check the arithmetic against the reaction grid. On a specimen with an untreated run and an autoadsorbed run, a supporting cell is cited on the run that supplied it. The citation includes the check-cell grade with the strongest phase, so a cell recorded as CC NT is not read as though a check cell was performed. A cell used for rule-out names the run, the zygosity, the nonreactive phase grades, and the check cell, so a nonreactive cell on a ficin run is not read as an untreated-run rule-out and a controlled AHG is not read as an unchecked negative. When that check cell is 0, the sentence says the check cell did not react. A check cell of 2+ does not. A cell that blocks rule-out names that run, the strongest phase, and the check cell, so a reactive cell is not cited as a bare cell number.

An antigen that is NT on every cell of the linked panel is described that way. It is not described as an antigen that was never imported. A typed antigen, including a typed minus, stays available for rule-out and support.

Use Explain when you need to see why a candidate is present before you look at the score table. To record a final identification, go to **Suspected Antibodies** and use **Confirm ID**.

---

# Suspected Antibodies

This tab lists antibodies whose combined score meets the threshold from Preferences, and it is where a qualified professional records the final identification.

## The score grid

- **Antibody**, **Score**, **Fisher p-value**, and **Pattern Score** describe the statistical support.
- **Ag+ reactive** is the number of antigen-positive cells that reacted.
- **Ag- nonreactive** is the number of antigen-negative cells that did not react.
- **ID rule** shows whether the row meets the identification cell rule from Preferences. The usual standard is 3 antigen-positive reactive cells and 3 antigen-negative nonreactive cells.
- **Tier** says how far the evidence goes. Nothing on this tab is ever marked confirmed: only **Confirm ID** confirms.
  - **Meets rule, not confirmed**: the row meets the ID rule.
  - **Probable, needs selected cells**: the evidence points to this antibody but the rule is not met yet. Examples: one reactive cell carrying a low-incidence antigen (Kpa, Jsa, Lua, Cw, V, Wra and others) with no nonreactive antigen-positive cell, or a high-incidence antigen the patient types negative for while every cell reacts.
  - **Possible, not excluded**: the antibody is not ruled out but the evidence is weaker.
  The tooltip gives the reason, and why the row is ranked where it is (for example ranked below the antibodies the multiple-antibody solver chose).

- **Separation** appears when two or more rows meet the ID rule. It counts reactive cells that carry this antigen and are negative for every other called antigen, against the number set in Preferences (**Multiple-Ab separation**), for example **2 / 1**. A cell with an untested (NT) partner antigen does not count. **Exempt (history)** means the antibody is known from this patient's history, either in the specimen's previous antibodies or from a confirmed identification on another specimen with the same MRN. **Exempt (rule)** means a rule on the Rules tab exempts it. A count that falls short is shown in bold amber, and Suggestions says which phenotype to test next.

Green rows meet that rule. Yellow rows do not. Double-click a row to add it to **Final ID**. A green row is a candidate that meets the cell rule. A yellow row can still be added, and the tooltip says that it does not yet meet the rule. Below that, the tooltip shows **Why**: the same text as the antibody's entry on **Explain**, so you can review the evidence without changing tabs. It is evidence for review, not a diagnosis.

## Supporting and conflicting cells

**Supporting cells** are antigen-positive cells that reacted, with the panel, run, cell number, phase grades, and the check cell.

**Conflicting cells (Ag− but reactive)** are cells that lack the antigen and still reacted. The same grades are shown, including the check cell. Conflicts mean another antibody, a typing discrepancy, or a reaction that the single specificity does not explain. Resolve them before you confirm.

## Final ID

- **Final ID** is the confirmed text, for example anti-E; anti-K. Separate specificities with a semicolon. Green rows are pre-filled when they meet the ID rule.
- **Add selected** appends the highlighted row.
- **Comment** is an optional note stored with the confirmation.
- **Initials** identifies who confirmed the ID. Preferences can pre-fill this, and a successful confirmation updates the default initials.
- **Confirm ID** locks the identification onto the specimen. If the specimen was never analyzed, or the analysis is out of date (the orange warning), HemoIQ says why and asks whether to confirm anyway, with **No** as the default. If the latest analysis left testing open (for example clinically significant antibodies not yet ruled out, an ID-rule shortfall or recommended selected cells), HemoIQ lists the open items and asks whether to confirm anyway, with **No** as the default. When Final ID lists two or more antibodies and one falls short of the separation criterion, HemoIQ lists the shortfall and asks whether to confirm anyway. It does not block confirmation.
  - Each warning you confirm past is recorded with the confirmation in the audit log. It is shown on the Timeline ("WARNINGS OVERRIDDEN"), on the identification worksheet ("Warning overridden at confirmation"), and in the Worklist's supervisor-review item, so the reviewer sees exactly what was overridden.
  - Clearing the identification removes the overrides from the current record. The audit log keeps them. Reports, Analytics, and the Worklist then treat the specimen as confirmed.
- **Clear** removes a confirmed ID. You must enter a reason. The reason is written to the audit log.

Confirm only after you agree with the evidence. The software does not confirm an identification for you.

## Supporting likelihood ratio and rule status

Three more columns sit beside the Fisher score. They are supporting evidence and change nothing that is suspected or ruled out.

- **LR (supporting)** is a likelihood ratio: how much more likely the reactions are if the antibody is present than if they are unrelated to the antigen. With the antibody present, an antigen-positive cell is expected to react except for a small false-negative rate (higher for a heterozygous cell of a dosage antigen) and an antigen-negative cell is expected not to react except for a small false-positive rate. Without it, every cell reacts at the panel's overall reactive rate. The rates are set in Preferences (**Likelihood errors**). The same donor cell tested in several runs counts once. In a weak batch (see Ruled Out) the heterozygous false-negative rate is raised to the weak-batch figure in Preferences.
- **Posterior (model)** combines the likelihood ratio with a prior: the approximate share of that specificity among identified alloantibodies, from the embedded table antibody-priors.json, which names its sources, or from **Antibody priors** in Preferences when the lab has set one. Specificities not in the table get a small default prior. The multiple-antibody solver uses the same priors (common, less common, rare). The tooltip shows the counts, the error rates and the prior.
- **Rule status** states the identification rule in words: **Meets 3 + 3**; **Meets the 2 + 2 rule with 2 + 3 cells; 3 + 3 not met (…)** when the rule in force (Preferences, or this analysis's override) is smaller; or **Not met (3 + 3): needs 1 more antigen-negative nonreactive cell**, including antigen-positive cells that should have reacted and did not. It always agrees with the green or yellow row colour.

The same sentences appear in the candidate's explanation on the Explain tab. A model-based probability is not a diagnosis.

## How the score is built

- **Fisher term.** The one-sided Fisher exact p of the antigen against the reactions is turned into a term: 1 − p below p = 0.5, then falling in a straight line from 0.5 to 0 at p = 0.6. There is no jump at p = 0.5.
- **Pattern term.** The share of reactive cells that carry the antigen. Reactive antigen-negative cells that carry the antigen of another suspected antibody are left out: they are that antibody's reactions, not evidence against this one. This applies only when the antibody has at least one reactive antigen-positive cell that no other suspect explains. The score is the mean of the two terms.
- **Same donor once.** A donor cell tested in several runs or panels counts once in the 2 × 2 table and in the likelihood.
- **Patient phenotype.** When the patient's own typing is usable (the transfusion and transplant checks do not set it aside), a patient negative for the antigen adds a little support ("Consistent with the patient phenotype"). A patient positive for the antigen marks the score down by up to 0.25, never below the threshold, and the tooltip says what that suggests: an autoantibody (especially with a reactive autocontrol), a variant (partial D; partial C, c or e; Fy GATA) or a typing error. The antibody is not excluded. A variant typing (for example weak D) changes nothing. This also separates high-incidence antibodies that tie on the cells (anti-k, Kpb, Lub, Jsb) when the patient is typed.
- When the antibody is also scored on the cells the leading antibody leaves unexplained (the second pass), the higher of the two scores is used and the tooltip says so.

## Identification rule method

**Identification rule method** in Preferences chooses how **ID rule** is decided (the Analysis tab can override N, the method or both for one analysis; see Analysis):

- **Cell count (N+N)** (stored as 3+3): the cell counts from **ID cell rule**, where the lab sets N from 1 to 3.
- **Fisher**: one-sided Fisher exact p ≤ 0.05 on distinct donor cells, with at least 2 reactive antigen-positive cells and 1 nonreactive antigen-negative cell (AABB; Kanter). For example, 2 reactive K+ cells with 9 nonreactive K− cells give p ≈ 0.018. **Rule status** then reads "Meets Fisher p ≤ 0.05 (p = 0.018)".
- **Either** (default): whichever is met. On the validation study it made 10 more of 416 cases meet the rule correctly than 3+3 and none worse, mostly anti-K, anti-Cw and others with only two antigen-positive cells on the panel. Two antigen-positive cells then suffice where the p-value allows it, so choose it as a laboratory policy.

A conflicting cell stops the rule in every method. The rule actually used (the lab's, or this analysis's override) is recorded with the analysis and in the rule trace.

## Multiple antibodies, compound Rh antigens and workups

- **Multiple-antibody solver.** HemoIQ searches for the smallest set of antibodies (up to four) that explains every reactive cell without reacting with a nonreactive cell that carries the antigen on both chromosomes. It also uses the strength of each reaction and the phase it appears in: a cell that reacts more strongly than one antibody alone predicts points to a second antibody (for example R2R2 cells reacting 3+ with anti-c 2+ show an anti-E). An antibody the set needs is added to the list, and antibodies the set does not need are ranked below it. Nothing is ruled out by the solver. Suggestions gives the set, the cells it explains, the strength evidence and up to three alternative sets of similar cost. With a reactive autocontrol it reads the runs whose autocontrol is nonreactive (adsorbed or DTT-treated) or only the reactions above the autocontrol's grade. A possibly masked antibody, an antibody explained by a set member (with the haplotype when the antigens travel together, for example "anti-f explained by anti-c") and a ruled-out antibody the set would need are described under Combinations. When such a set explains a panel in which every cell reacts, the case is no longer called panreactive or high-prevalence (Special reactions says so).
- **Compound Rh antigens** (f, Ce, rhi, cE, CE, G) are ranked below the single antigen they are built from (for example anti-f below anti-c or anti-e) whenever that antigen explains every reactive cell. They are not excluded: a reactive cell positive for the compound antigen and negative for the single antigen would show the compound antibody is real.
- **Cells still needed for the identification rule.** For each candidate short of the ID rule, Suggestions says how many more antigen-positive and antigen-negative cells are needed and names untested cells from the active panels and in-stock vials from the selected-cell inventory, preferring cells that are negative for the other candidates and homozygous for dosage antigens. When the solver's set has more than one antibody, antigen-negative cells that react because of another member are not counted against the lab's N + N or Fisher rule; the tooltip gives the cells still needed, which also lack the other members' antigens.
- **Not separately demonstrated.** An antibody whose every reactive antigen-positive cell is explained by other antibodies, and whose own antigen-positive cells (without their antigens) were tested and did not react, shows **ID rule: Not separately demonstrated** and does not meet the rule, even when the cell counts would. It is not ruled out; the tooltip names the explaining antibodies and the cells still needed. See Combinations.
- **High-prevalence workup.** When every cell reacts in a uniform way and the autocontrol is negative, Suggestions lists the high-incidence antigens on the panels to consider and the next steps: phenotype the patient's cells, test rare antigen-negative cells, DTT, enzyme and neutralization studies, ask about daratumumab (anti-CD38) therapy, and refer to a reference laboratory. If the patient types negative for one of these antigens, that antibody is named as probable.
- **Low-incidence antigens.** A single reactive cell carrying a low-incidence antigen is reported as probable, with a recommendation to test more cells positive for that antigen.
- **Cold reactivity removed by prewarming.** When a prewarmed run removes the room-temperature reactivity of the untreated run, the Cold pattern is reported.

These are evidence for review, not a diagnosis.

## Preponderance of evidence

**Evidence (grades)** is a second likelihood ratio, computed for every candidate antibody, ruled-out ones included. It is the "preponderance of evidence" figure: how much more likely all the reactions are with the antibody than without it. Hover it for the counts and the rates used. Unlike **LR (supporting)** it reads grades:

- A reaction is **strong** when its grade is at least the median grade of the reactive cells, otherwise **weak**. For an antigen with dosage, a homozygous cell is a little more likely to react strongly and a heterozygous cell a little more likely to react weakly, so a w+ on a heterozygous cell fits a dosage antibody better than a 3+ does. For other antigens the grades are neutral.
- **Dosage.** When this panel's dosage evidence gives the antibody its own heterozygous false-negative rate (see Dosage), that rate is used. Where the dosage signature holds, heterozygous nonreactive cells do not count against the antibody.
- **Enzymes.** A cell nonreactive untreated but reactive after ficin or papain (the same cell or the same donor) is read as reactive, for antigens the enzyme enhances (Rh, Kidd, Lewis, P1, I). An enzyme-treated cell of such an antigen is read at full weight, with half the usual false-negative rate.
- **Same donor once**, as everywhere else.
- **Weak batch.** When the panel's reactions are weak overall, every antigen-positive cell, homozygous ones included, is read with the weak-batch false-negative rate (**Weak batch het. false-negative** in Preferences), because a double-dose cell can also read just negative.
- **Reading errors.** A heterozygous cell is never read as less likely to miss than a full-expression cell: the lab's false-negative rate also covers a reading or clerical error.
- **Method mismatch.** When an antibody reacts only by PEG, gel or solid phase in this specimen, its antigen-positive cells read only by tube AHG count as low-sensitivity evidence (50 percent false-negative): a nonreactive tube cell is weak evidence against it, not firm evidence.

**How it may change the list.** The figure ranks nothing on its own. It is used by rule-out reconsideration (see Ruled Out): a ruled-out antibody the evidence strongly favours comes back to this list, marked **Ruled out; evidence suggests false-negative rule-out**, never meeting the ID rule on this alone. It is ranked by its evidence: above suspects that have conflicting cells, that the solver explains by other antibodies, or whose own evidence is weaker (they move just below it, and their rank note says why), and below every other suspect, always below one that meets the ID rule with no conflicting cell. **LR (supporting)** for suspected antibodies also uses the panel's dosage rate for the antibody when there is one. Evidence for review, not a diagnosis.

**The dosage signature in the score.** When every reactive antigen-positive cell is homozygous and every nonreactive one heterozygous (for example anti-Jka reacting only with Jk(a+b−) cells), the heterozygous nonreactive cells are left out of the Fisher table, so they no longer count against the antibody. The ID rule cell counts are unchanged.

---

# Ruled Out

This tab shows the rule-out count for each antibody and the cells that produced it.

## The count grid

- **Antibody** is the specificity.
- **Count** is how many qualifying cells ruled it out.
- **Needed** is the minimum required. That number comes from a rule on the Rules tab when one exists for the antibody, and otherwise from **Default rule-outs** in Preferences.
- **Status** says whether the needed count was met.
- **Explanation** states why the row passed or failed, including zygosity limits. When a counted cell's check cell is 0, the sentence names that cell and says the check cell did not react. A counted cell at CC 2+ is listed without that phrase.

Green rows met the required count. Yellow rows did not. Hover a row to read the same explanation, followed by **Why**: the antibody's text from **Explain**.

## Cells that counted

Select a row. The lower grid lists the cells that counted toward that rule-out, with the panel, the run, and the grades. The check-cell grade sits beside AHG, so a rule-out cell shows whether the antiglobulin phase was controlled. When AHG is 0 and the check cell did not react, that CC cell is pink and the tooltip says check cells should react when AHG is 0. A reacting check cell, such as 2+, stays ordinary text. A cell counts when it is antigen-positive, nonreactive in the phases that count, and allowed by the zygosity rule. Homozygous cells are the usual standard. **Heterozygous OK** on a custom rule allows a heterozygous cell to count for that antibody.

**Cells not counted for dosage.** For antigens with an antithetical partner (for example Jka/Jkb), a nonreactive cell counts only when it is homozygous, unless heterozygous cells are allowed. A cell is treated as heterozygous when the partner is typed +, and as of **unknown zygosity** when the partner is not typed. It never counts as homozygous. These cells are now named rather than silently skipped:
- When no cell counts, the antibody still gets a row. Its explanation reads, for example, "Anti-Jka cannot currently be ruled out because the only nonreactive Jka-positive cells are heterozygous (cells 1, 2), and heterozygous cells are not allowed for this antibody (dosage)", and says what to test next.
- When some cells count but not enough, the explanation adds "Not counted for dosage:" with the heterozygous and unknown-zygosity cells.
- The same sentences appear in the analysis suggestions.
- On the grid, a row with no counted cell has the status **Blocked by dosage**. Selecting any row lists all its nonreactive antigen-positive cells: first the counted ones (**Counted: Yes**), then those left out (**No (dosage)**). The Zygosity column says Homozygous, Heterozygous, or Unknown (for example "Unknown (Jkb not typed)").
- **Explain** lists the same cells, each marked "not counted: heterozygous" or "not counted: zygosity unknown", and gives such an antibody the status **Not ruled out (dosage)**.
- **Selected Cells** recommends untested inventory cells that are homozygous for that antigen, for example "It is homozygous Jka+ Jkb- and, if nonreactive, would count toward ruling out anti-Jka (0 of 1 so far)". Cells carrying the antigen of a suspected antibody are skipped, because they are expected to react.

Antigen-positive cells that reacted do not rule the antibody out. w+, mixed field, and hemolysis are reactive, so they do not count as rule-outs. Cells whose antigen was destroyed by ficin, papain, or DTT are listed on **Special Panels** as gated rule-outs instead of counting here.

The specimen detail pane on the Specimens tab repeats the ruled-out list as a summary. This tab is the one that shows the cells behind each count.

## Rule-out strength and cell quality

**Strength** grades each row: **Excluded**, **Probably excluded** or **Not excluded**. It never changes whether the antibody is ruled out; it says how much the rule-out rests on.

- **Excluded**: at least **Cells for Excluded** (Preferences, default 2, never fewer than the rule-out count) good-quality donor cells with full expression ruled it out. Full expression means homozygous for a dosage antigen, or any positive cell for an antigen without dosage.
- **Probably excluded**: the rule-out count is met, but only on heterozygous cells, on cells of a variable-expression antigen (P1, Xga, Lea, Leb), on reduced-quality cells, or on too few good cells. The explanation adds "Probably excluded only: …" with the reason, and Suggestions lists clinically significant antibodies excluded only this way.
- **Not excluded**: the rule-out count is not met.

Each rule-out cell also has a **quality**:

- **Reduced**: AHG 0 with a check cell of 0 (the negative is not controlled; repeat the test); the panel lot had expired on the day of the run; the antibody reacts only by an enhanced method (PEG, gel or solid phase) and this cell was read only by tube AHG; or the antibody reacts only cold and this cell was not tested at IS or RT. A reduced cell still counts toward the rule-out count, but not toward **Excluded**. The lower grid shows it as **Counted: Yes (reduced: …)** with the reason.
- **Good**: none of the above.

**The same donor counts once.** A cell tested in several runs (untreated and enzyme, for example), or the same donor in two panels of the same lot or with the same donor id, is one rule-out cell. The Count column, the homozygous and heterozygous counts and the scores count donors, not reactions; the lower grid still lists every reaction.

**Zygosity from the Rh phenotype.** When a cell's partner antigen is not typed, the cell's Rh phenotype (for example R1R1 or R2r) settles the zygosity of C, c, E and e. A value of ++ is homozygous when the partner is not typed. A typed partner always wins.

**Weak batch.** When every reactive cell is w+ to 1+ (at least 3 reactive cells; or always, with **Weak batch** set to On), heterozygous cells of dosage antigens are not counted as rule-outs even where a rule allows them, because a weak antibody may miss them. The explanation and the report say so. **Weak batch: Off** turns the check off.

## Ruled out, but evidence suggests a false-negative rule-out

After the multiple-antibody solver, HemoIQ looks again at every ruled-out antibody. It sets aside the cells an explaining set explains (cells carrying one of its antigens) and computes the grade-aware likelihood ratio of the antibody on the cells that remain (see **Preponderance of evidence** on Suspected). The ratio uses this panel's dosage evidence, enzyme enhancement and each donor once, and reads a reduced-quality rule-out cell as a weaker rule-out.

So that a wrong best set cannot hide a false-negative rule-out, several explaining sets are read: the solver's best set, each of its alternatives, and each of those without an **implausible member**, a usually cold antibody (anti-M, -N, -P1, -Lea, -Leb) none of whose reactive cells reacts at IS or RT, so that it would be explaining warm-only reactions. The strongest of these is used, and the explanation names the set and any member left out.

When the evidence strongly favours the antibody, its row reads **Ruled out, reconsider** and the explanation starts with "Ruled out, but evidence suggests a false-negative rule-out". The threshold is **Reconsider rule-outs at** in Preferences (a likelihood ratio, default 100, that is 100 : 1). A rule-out that rests on **one cell only** needs less, **Single-cell rule-outs at** (default 10 : 1, "strong" evidence on the scale on which 100 : 1 is "decisive"), when that cell's result is of reduced quality, or when it is the only nonreactive antigen-positive cell among at least 5 reactive antigen-positive cells (a possible reading or clerical error); 0 uses the main threshold for every rule-out. An **Excluded** rule-out needs ten times as much. 0 turns reconsideration off. It also needs at least two reactive antigen-positive cells among the remaining cells, and it never applies when an enzyme-treated homozygous cell of an antigen the enzyme enhances (Rh, Kidd, P1) is nonreactive, because that is a stronger rule-out.

A reconsidered antibody:

- **stays ruled out** under the lab's rule. The count, the strength and the cells are unchanged;
- **returns to Suspected**, ranked by its evidence: above suspects with conflicting cells, explained by other antibodies, or with weaker evidence, and below the others (always below an antibody that meets the ID rule with no conflicting cell), with the reason in the Tier column and its tooltip;
- **is never identified on this alone**: it does not meet the ID rule, whatever the lab's N + N rule or method;
- comes with a **retest recommendation**: which rule-out cell to retest first (a reduced-quality cell, then a heterozygous or variable-expression cell) and how (a homozygous cell, ficin- or papain-treated cells, or the most sensitive method the lab uses);
- is treated as a candidate by pattern matching and Selected Cells, and does not count towards "All clinically significant antibodies ruled out" until it is retested.

Suggestions and the report list each one under "Ruled out, but evidence suggests a false-negative rule-out (not identified; retest)". This replaces the single fixed rule used before (combined score above 0.95, no reactive antigen-negative cell, at most 2 rule-outs, at least 3 reactive cells), which never took the antibody off the ruled-out list either.

---

# Pattern Matches

Pattern Matches lists specificities that have at least one antigen-positive cell that reacted. It is a view of positive reactions, not a count of every cell on the panel.

The grid is empty when every panel cell is nonreactive, because there is no positive reaction to match. Antibodies that are already ruled out are left off this list. They stay on **Ruled Out**.

## Columns

- **Antibody** is the specificity.
- **Matches** counts antigen-positive cells that reacted.
- **Mismatches** counts antigen-negative cells that reacted.
- **Confidence** is matches divided by matches plus mismatches.

Nonreactive cells are not counted in either column. A cell whose antigen is NT is skipped. The autocontrol is skipped. A treated run skips an antigen that the treatment destroys.

## How to read a row

A high match count with few mismatches means the positive reactions line up with that antigen. Mismatches are antigen-negative cells that still reacted. Read those cells on **Suspected Antibodies** under conflicting reactions before you treat one specificity as the explanation.

This tab does not rule an antibody out and it does not confirm an identification. Confirm an identification only on **Suspected Antibodies**, after you have reviewed the evidence.

---

# Combinations

Combinations lists antibody pairs whose combination score is above 50 percent. That score suggests both antibodies may be present together when a single specificity leaves reactions unexplained.

The grid is empty when fewer than two antibodies are suspected. A pair is taken from the top five suspected antibodies, plus any member of the multiple-antibody solver's set. It is listed when at least one reactive cell carries both antigens and the combination score exceeds 50 percent. The score is the share of those reactive cells that carry one or both antigens. A workup with nothing suspected, including a nonreactive panel used for rule-out, has no pairs.

The note at the top of the tab states that threshold. The grid columns are:

- **Antibody Pair** — the two specificities.
- **Individual Scores** — each antibody’s own score.
- **Combination Score** — the score for the pair.
- **Both +** — cells that carry both antigens.
- **Ab1 Only** and **Ab2 Only** — cells that carry only one of the two.
- **Neither** — cells that carry neither antigen.
- **Separation** — for a common combination (below), whether its usual pattern fits and the cells that would tell the two apart. Point at the cell to read the whole note. It is empty for other pairs.

Read the pair against the reaction grid. A strong combination score is a prompt to look for two antibodies, not a confirmed identification. Confirm each specificity that you accept on **Suspected Antibodies**, and record both in **Final ID** separated by a semicolon, for example anti-E; anti-K.

## Common combinations

Some pairs are seen together often: anti-D + anti-C, anti-D + anti-E, anti-c + anti-E, anti-e + anti-C, anti-Fya + anti-Fyb, anti-Jka + anti-Jkb, anti-M + anti-N and anti-Lea + anti-Leb. For these pairs the analysis checks the expected pattern: every reactive cell carries one of the two antigens, and every nonreactive cell lacks both. A note then says whether the reactions fit and how to tell the pair apart, for example with r'r and R0r cells for anti-D + anti-C (and the anti-G caution), or with enzyme-treated cells for anti-Fya + anti-Fyb. The solver also counts the common Rh pairs as slightly more likely than two unrelated antibodies.

## The multiple-antibody solver

The solver searches every set of up to four antibodies for the one that best explains the panel. The analysis explanation (**Explain**) lists its findings:

- **Best set and alternatives.** Up to three other sets of similar cost are listed as "about as good". The second-pass residual search only proposes antibodies; a proposal is added to the suspected list when it is in the best set or in one of these alternatives.
- **Masked antibodies.** When cells carrying a second antigen are all explained by the leading antibody but react more strongly than it alone, the evidence suggests the second antibody may be masked. It is listed just below the set with the cells to test (for example E+ c− cells beside anti-c). A masked antibody never meets the identification rule until those cells are tested.
- **Ruled-out antibodies.** An antibody ruled out only on heterozygous or weak cells may take part at a penalty. If the best set needs it, the explanation says so and asks you to review the rule-out cells. It is not added back to the suspected list. A firmly excluded antibody never takes part.
- **Linked antigens.** An antibody whose reactions are explained by a set member is ranked below the set. When the two antigens travel together on a common haplotype (C with D and e on R1, E with D and c on R2, f with c and e, S with M), the note names the haplotype, for example "anti-f explained by anti-c".
- **Compound antigens.** f is made by c and e on the same haplotype, so every f+ cell is c+ and e+. When a set with anti-f explains the panel no better than the same set with anti-c or anti-e instead, the solver chooses the component (for example anti-C + anti-e rather than anti-C + anti-f) and says so. A true anti-f, with nonreactive c+ f− or e+ f− cells, keeps anti-f.
- **Phase of reactivity.** Each antibody is expected to react in its usual phases. Anti-N, anti-P1, Lewis antibodies and anti-Lua are usually cold-reacting, so a cell that reacts at 37 °C or AHG with IS (or RT) read negative is a poor fit for them. Rh, Kell, Kidd, Duffy and Ss antibodies are usually IgG, so a cell that reacts only at IS with AHG read negative is a poor fit for them. Anti-M is often IgG and is expected in either phase. A set that explains cells only in this way costs more, and the explanation lists those cells under **Phase**. It is a ranking judgement, not an exclusion: an IgG anti-N or a cold anti-E can occur, so confirm the phase when the set still includes such an antibody.
- **Conflicting cells.** The explanation counts every nonreactive cell carrying a set member's antigen that argues against it, including cells of variable-expression antigens (P1, Xga, Lea, Leb), which are marked "variable expression". A few such cells are expected with weak expression and cost little; when an antibody's nonreactive antigen-positive cells outnumber its reactive ones, each further cell costs as much as a homozygous conflict.
- **Reactive autocontrol.** The solver reads the runs whose autocontrol is nonreactive, such as an adsorbed or DTT-treated run. Without one, it models only the reactions above the autocontrol's grade. An autoantibody can still hide an alloantibody, so test an adsorbed aliquot.

**Preferences > Combinations** turns the ruled-out penalty and the masked-antibody search on or off. It also sets the mixture boost: how many grades stronger a cell with both antigens may react than the stronger antibody alone (0 by default).

## The identification rule with more than one antibody

When the solver's set has more than one antibody, an antigen-negative cell that reacts because of another member's antigen is counted as unavailable, not as a failure of the lab's N + N rule (or of the Fisher table). **Suspected Antibodies** then shows the cells still needed for each antibody. These are antigen-positive or antigen-negative cells that also lack the other antibodies' antigens, for example K− c− cells for anti-K beside anti-c. The selected-cell recommender ranks the cells that fit first.

## Not separately demonstrated

An antibody can reach the cell counts of the rule only because its antigen sits on cells that another antibody explains, for example anti-K when every reactive K+ cell is also E+ beside anti-E. When every reactive cell carrying its antigen is explained by the other antibodies, and the cells carrying its antigen without theirs were tested and did not react, the antibody is shown as **Not separately demonstrated** and does not meet the identification rule. It is not ruled out. The tooltip names the explaining antibodies, and the cells still needed are its antigen-positive cells without their antigens (K+ E- in the example); the selected-cell recommender ranks such cells. When no such cell has been tested at all, the antibody keeps its rule status and is described as explained by the set or possibly masked, as above, with two exceptions for antibodies outside the solver's set:

- a compound antigen whose component explains it, such as anti-f beside anti-c or anti-e (an f+ c− cell does not exist);
- an antibody to a variable-expression antigen (Lewis, P1, Xga) that reacts only where a set member explains the reaction.

These are shown as **Not separately demonstrated** with no own cell tested. A ruled-out member of the solver's best set also counts as an explaining antibody here. Anti-E beside anti-c, or anti-C beside anti-e, with no E+ c− or C+ e− cell tested, looks the same on the panel whether it is present or not. It keeps the rule status that the lab's rule gives it, and the cells still needed name the cells that would separate the two.

---

# Dosage

Dosage compares reaction strength on homozygous cells with reaction strength on heterozygous cells for suspected antibodies.

A row appears for a suspected antibody to an antigen with an antithetical partner when either of these holds:

- **Grade trend.** In some phase (IS/RT, 37 °C or AHG), homozygous cells react more strongly than heterozygous ones by a one-sided Mann–Whitney test at p ≤ 0.05, nonreactive cells counted as 0, with at least two cells of each kind.
- **Dosage signature.** Every reactive antigen-positive cell is homozygous and every nonreactive one heterozygous, with at least two reactive homozygous cells: "Pattern consistent with a dosage-dependent anti-Jka. Heterozygous cells are nonreactive, as expected."

Neither is read when another antigen explains the same split: one antigen carried by every reactive antigen-positive cell and by none of the nonreactive ones (for example M on the reactive Jk(b+) cells of an anti-M), or antigens of antibodies not ruled out that together cover the reactive cells.

Untreated runs and ficin or papain runs are compared apart (enzymes enhance Rh and Kidd antigens, so heterozygous cells may react there and not untreated); the untreated reading is shown when both qualify. Each donor counts once. The grid is empty when no suspected antibody shows either. A workup where nothing is suspected, including a nonreactive panel used for rule-out, has no dosage rows.

**What the dosage evidence changes.** It is read for every dosage antigen before scoring:

- Where the signature holds, heterozygous nonreactive cells stop counting against the antibody in the score, the multiple-antibody solver and the likelihood.
- When at least two homozygous cells react and none is nonreactive, the antibody gets its own heterozygous false-negative rate from this panel: (nonreactive heterozygous + 4 × the lab's rate) / (heterozygous + 4). It can rise above the lab's rate only with the trend or the signature, and never above 80 percent. The likelihood columns, the solver and rule-out reconsideration use it; the suggestion text gives it.

The note at the top of the tab describes the comparison. The grid columns are:

- **Antibody** and **Antigen**.
- **Homo avg** and **Het avg** — average reaction strength on homozygous and heterozygous cells.
- **Homo n** and **Het n** — how many cells of each kind were included.
- **Severity** — how large the difference is.

A higher average on homozygous cells is the pattern expected when an antibody shows dosage. Small counts mean the average is based on very few cells, so read **Homo n** and **Het n** before you lean on the averages.

Dosage on this tab is evidence about reaction strength. The **Show dosage** checkbox on Reactions only changes how the antigram is drawn. Neither one changes the rule-out count. Zygosity still follows the Rules tab and the default rule-out setting.

---

# Special Panels

Special Panels collects the evidence that comes from treated cells and adsorbed serum. Create those runs with **+ Run** on the Reactions tab.

When the workup has only an untreated run, the comparison note is blank and the grids below are empty. There is no enzyme, DTT, or adsorption run to compare. That empty screen is the expected result, not a missing analysis.

## Treatment comparison

Enzyme and DTT runs are compared only with an untreated run on the same panel. The note under the heading names a run that was not compared, a comparison with fewer than three paired cells, or a comparison that fit no pattern. Scores in that note are evidence, not a diagnosis.

## Interference before scoring

Before rule-outs and scores, HemoIQ looks on each untreated, non-adsorbed run for reactivity that is not an alloantibody to a panel antigen. The pictures are also listed under **Special reactions** on the Suspected Antibodies tab.

- **Cold autoantibody.** The autocontrol and at least 80% of the cells (with at least 4 cells read) react at IS, RT or 4°C. Cells that react only in those phases, and the autocontrol, are set aside.
- **HTLA.** The autocontrol is nonreactive, the DAT is not positive, every cell reacts, and at least 3 cells react weakly (1+ or less) only at the antiglobulin phase. The weak reactions must be at least half the cells, or every weak cell must lack an antigen that all the stronger cells carry (HTLA plus one underlying antibody); otherwise several alloantibodies with weaker heterozygous cells are the likelier reading and nothing is set aside. Those weak cells are set aside, so a stronger antibody can still be scored.
- **Rouleaux.** Read on the readings taken before washing, whatever the antiglobulin result: the autocontrol reacts at 37°C and is nonreactive at the antiglobulin phase, at least 80% of the cells react at 37°C, and only part of the panel (fewer than 80% of the cells) reacts at the antiglobulin phase, so an IgG alloantibody such as anti-Fya can sit under it. Two pictures are told apart: a **cold autoantibody** is strongest at IS, RT or 4°C and weaker at 37°C (rouleaux is at least as strong at 37°C as at IS, so the cold rule applies instead), and a **warm autoantibody** makes the autocontrol react at the antiglobulin phase or the DAT positive (neither is rouleaux). Only the IS, RT and 37°C readings of the cells that react before the antiglobulin phase are set aside; the antiglobulin reading after washing is kept, so IgG antibodies are still found and ruled out on it. Saline replacement is recommended; antibodies that react only at IS or 37°C (anti-M, anti-N, anti-P1, Lewis) cannot be assessed on these readings.
- **Anti-CD38 (daratumumab, isatuximab).** The autocontrol is nonreactive, the DAT is at most 1+, at least 80% of the cells react at the antiglobulin phase with similar strength. It is reported when anti-CD38 therapy is recorded for the patient (RhIG and medications tab, or the specimen notes) or a DTT run on the same panel is not panreactive. When that DTT run exists, the untreated run is left out of rule-outs and scores, so only the DTT run is scored for non-Kell antibodies. DTT destroys Kell antigens, so anti-K is neither ruled out nor found that way: give K-negative units unless the patient is K+, and when the K+ cells reacted more strongly than every K− cell on the untreated run, the note says anti-K is not excluded.
  - *A stronger subset.* With anti-CD38 therapy recorded, the reactions at the antiglobulin phase only and the autocontrol tested and nonreactive, the grades need not be uniform: more than half the cells must react within one grade of the most common grade (the drug's baseline), and the other cells must react more strongly (none weaker). The stronger cells are reported as a possible underlying alloantibody (for example anti-K 3+ over a 1+ baseline). Without a DTT run, the baseline reactions are set aside so that antibody is scored on the stronger cells (Preferences: **Anti-CD38: set aside the drug baseline**).
  - *HTLA.* With the therapy recorded, the HTLA picture is not looked for on that run, and the anti-CD38 note replaces the HTLA note under **Special reactions**: weak panreactivity at the antiglobulin phase is then more likely the drug.
  - *No therapy recorded.* Uniform panreactivity at the antiglobulin phase with a nonreactive autocontrol, a negative or weak DAT and no DTT run is not called anti-CD38, because an antibody to a high-prevalence antigen looks the same. The clinical workup notes ask whether the patient receives an anti-CD38 antibody and recommend DTT-treated cells.

**Set aside** means the reaction is read as not tested: it neither conflicts with an antibody nor rules one out, and in the probability score the cell counts as a nonreactive cell. The reactions you entered are not changed, and the treatment, absorption and pattern comparisons still use them. Each adjustment is listed with its reason in the score-exclusion notes and on the Explain tab. Preferences (**Interference before scoring**) can switch each adjustment off; the picture is then still reported and every reaction is read as entered.

**Possible random false positive.** When the suspected antibodies explain at least 3 reactive cells and exactly one reactive cell carries none of their antigens, that cell is flagged as a possible random false positive. Repeat that cell, or test another cell of the same phenotype, before you accept a second antibody. The flag changes no rule-out or score.

## Adsorption assessment

For each adsorbed aliquot, HemoIQ records the adsorbing cells' phenotype and its source (the phenotype entered on the run, the fixed R1R1, R2R2 or rr profile, or autologous cells), the antibodies the adsorption is expected to remove (antigens on the adsorbing cells), the antibodies expected to remain (antigens the cells type negative for), and the completeness entered on the run. When the aliquot still reacts with most of the cells it was tested with, the note says the adsorption may be incomplete. The assessment is evidence for review, not a diagnosis.

## Gated rule-outs

These rule-outs were suppressed because the antigen is destroyed by the cell treatment on that run. A ficin-treated or papain-treated panel cannot rule out an antibody to an enzyme-destroyed antigen. A DTT-treated panel cannot rule out an antibody to a DTT-destroyed antigen, including Kell-system antigens that DTT denatures.

**Antibody**, **Treatment**, and **Reason** name what was withheld and why. Those cells still appear on the reaction grid with a strikethrough antigen header. They do not add to the rule-out count on the Ruled Out tab.

## Treatment inferences

This grid interprets treated runs next to the untreated run. **Run**, **Antibody**, and **Observation** describe what changed, such as reactivity that disappeared after enzyme treatment. The observations are clinical interpretations for you to review.

## Absorption comparison

When a run used an adsorbed aliquot, this grid compares untreated serum with that aliquot on the same panel.

- **Adsorption** names the aliquot, such as R1R1, R2R2, rr, or autoadsorption.
- **Finding** and **Explanation** describe the analytical result.
- **Supporting cells** and **Conflicting cells** are the cell lists behind it.
- **Score** is an evidence score for review.
- One paired cell that loses reactivity while other paired cells remain reactive is still residual reactivity. That may be an underlying alloantibody or incomplete adsorption. It is not an identification.

The text above the grid states an important limit: ordinary probability and pattern scores omit specificities that the aliquot is expected to remove. The comparison is analytical evidence. It is not an identification. Confirm any specificity you accept on **Suspected Antibodies**.

## Cross-panel treatment comparison

When a treated run (ficin, papain or DTT) has no untreated run on its own panel, for example an untreated panel of one lot or vendor and a treated panel of another, HemoIQ pairs it with an untreated run on another panel. Cells are matched by antigen profile, not by cell number: each treated cell is paired with the untreated cell whose typed antigens agree best, when at least 8 antigens are typed on both and at most 1 differs. The comparison above then runs on those pairs, and its notes say the cells were paired across panels.

- The section lists each comparison, then the effect on each antigen counted over pairs whose cells both carry it: **abolished** (reactivity lost), **enhanced** (reactivity gained), **unchanged**, **mixed**, or **too few cells**, beside the treatment's known effect on that antigen.
- The grid shows every matched pair with its match quality (for example **14/15 antigens agree**) and the antigens that differ.

Matched cells are from different donors. Antigens that were not typed may differ, so a cross-panel comparison is weaker evidence than a same-panel one. A run with an untreated run on its own panel is always compared with that run. Not a diagnosis.

---

# Patient Typing

Patient Typing lines each candidate up against the phenotype, genotype, and antibody history stored on the specimen.

The note on the tab states the rule: patient phenotype and historical antibodies are evidence for or against a candidate. Recent transfusion makes the phenotype uninterpretable. Record the transfusion status and last-transfusion date on the specimen. A **[Transfusion]** line in Summary states which record decided this: the structured date and its day count against the Preferences window, or the Notes keyword check when the status is Unknown. This tab is not a diagnosis.

Columns:

- **Antibody** — the candidate.
- **Kind** — which piece of patient information was used, such as phenotype or previous antibody.
- **Patient** — the value on the specimen, such as antigen-negative or a historical antibody name.
- **Explanation** — how that value supports or argues against the candidate.

Historical rows also come from other specimens with the same MRN. Each antibody confirmed there is listed once, citing the earliest accession that confirmed it. An antibody already typed into Previous antibodies is not listed twice.

**Earlier (pre-transfusion) phenotype.** When this specimen's phenotype cannot be used, or none was entered, HemoIQ looks at the patient's other specimens (same MRN) for the most recent phenotype that still reflects the patient's own cells:
- The earlier specimen must have been collected before this specimen's last transfusion, or before this specimen when it is not transfused.
- Its own typing must have been usable when it was collected, judged by the same transfusion rules.
- It is not used when this specimen is marked Transfused with no date, because the earlier typing cannot be shown to predate the transfusion.
- It is not used for a patient with an allogeneic HPC transplant.

When used, each line names its source, for example "Earlier phenotype from 2026-001 (2026-03-02, before the current transfusion context): Patient types E+…". The **[Transfusion]** note says the earlier phenotype is used instead. It counts as patient-typing evidence like a current phenotype: an antigen-positive typing argues against the alloantibody and is flagged if that antibody is suspected. Review it as you would any historical record.

**Transfusions recorded on the patient's other specimens** are also checked. If another specimen with the same MRN records a red-cell transfusion within the Preferences **Recent transfusion** window before this collection:
- **Not transfused** on this specimen is contradicted. The suggestions start with a **REVIEW** note naming that specimen and date, and patient typing is treated as unreliable until you correct or confirm the status.
- **Unknown** on this specimen: patient typing is treated as unreliable, and the note gives the date to record.
- **Transfused** with an older last-transfusion date: a note asks you to update the date so the window is counted correctly. Reliability is otherwise decided as usual.

Transfusions recorded only as platelets, plasma or cryo, transfusions after this collection, and specimens without an MRN are not used.

Genotype remains available for review after transfusion because it is a molecular prediction, not a fresh serologic type. It is still evidence for you to accept or set aside.

Edit phenotype, genotype, previous antibodies, and notes on the specimen record. Then run analysis again so this tab uses the updated context.

---

# Selected Cells

Selected Cells lists unused panel cells ranked by how well they separate the antibodies that are still candidates.

The note on the tab says these are testing suggestions, not identifications. The grid columns are:

- **Panel**, **Lot**, and **Cell** — where to find the cell.
- **Profile** — the antigen pattern that makes the cell useful.
- **Score** — how much the cell would discriminate among the remaining candidates.
- **Why this cell** — the short reason, such as which antibody it could rule out or support.

When two or more antibodies are called together and one falls short of the multiple-antibody separation criterion (see **Separation** on Suspected Antibodies), cells with the missing phenotype rank first. For anti-E with anti-K, a K+ E- cell would rank first if anti-K falls short. **Why this cell** says the cell would count toward the criterion if the serum reacts with it, and Suggestions names these cells. A rule on the Rules tab that exempts a partner antigen removes that antigen from the phenotype needed.

Two more kinds of cell are ranked (round 3):

- **A doubtful rule-out.** When an antibody is ruled out only as *probably excluded* (on heterozygous or variable-expression cells, on a cell of reduced quality, or with a check cell that did not react), or the analysis says evidence suggests a false-negative rule-out, a cell with full expression of the antigen (homozygous, for example Jka+ Jkb-) that lacks the suspected antibodies' antigens ranks high. **Why this cell** says that nonreactive it would confirm the rule-out and reactive it would overturn it, and why the rule-out is doubtful. For an antigen that enzymes enhance (Rh, Kidd, P1) it adds that the cell tested enzyme-treated would also enhance the antibody.
- **A masked or not separately demonstrated antibody.** A cell that carries the antibody's antigen and none of the antigens hiding it, for example E+ c- for an anti-E beside anti-c, ranks high: reactive, it would show the antibody apart from the other; nonreactive, it argues against it.

Use the list to choose the next cells to test. Enter the new grades on **Reactions**, then **Run Analysis** again. The suggestions box at the top of Analysis repeats the highest-priority next steps when the engine has them.

**In stock: selected-cell inventory**, below the grid, lists cells from the Panels tab's selected-cell inventory that are active, in date and have vials left, and that would help the same way. They are scored exactly like panel cells, and the row shows the vials on hand, the storage location and the expiry. Used-up and expired cells are never listed. Record a vial taken on the Panels tab with **Use 1 vial**.

A suggestion does not add a grade and does not change the final ID. If you test the cell, the new grades become part of the evidence on the next analysis.

---

# Heat map

The Heat map shows the analysis on screen as one grid: a row for each panel cell in each run, a column for each typed antigen. It is a picture of the evidence the analysis already used. It does not run the analysis again and it does not change any result.

The first columns are the **Run**, the **Cell**, and its **Reactivity**: the strongest grade in a phase the run can interpret, such as `2+ AHG`, `0` for nonreactive, or `NT` when the cell was not graded.

Each antigen box shows the cell's typing and a symbol:

- **++** homozygous (the box is darker), **+** heterozygous, **+?** positive but the partner antigen was not typed, **0** antigen-negative. A blank box means the cell is not typed for that antigen.
- **✕** green, struck through: the cell is antigen-positive, nonreactive, and was counted to rule that antibody out.
- **✓** blue: consistent with a suspected antibody (antigen-positive and reactive, or antigen-negative and nonreactive).
- **!** orange: conflicts with a suspected antibody (antigen-positive but nonreactive), or the cell reacted while negative for every suspect, so the suspects do not explain it. The Reactivity box also shows **!** then.
- **–** grey: not evaluable for that antigen. The cell was not graded, the cell treatment destroys the antigen (for example Fya on ficin-treated cells), the serum was prewarmed and the antibody is a cold reactor, or the cell was left out of the rule-out for dosage because the rule needs homozygous cells.

Hover over any box for the reason in words. Below it, **Why** lists the lines of the antibody's **Explain** text that cite this cell (rule-out, supporting or conflicting) and the rule-out criterion. The symbols and the typing text carry the meaning, so the grid reads without colour.

Rule-out boxes come from the same rule-out evaluation that fills **Ruled Out**, and suspects from **Suspected Antibodies**. A cell that is antigen-positive and nonreactive but shows no symbol was not needed for, or not counted toward, a rule-out; see **Ruled Out** for the cells each rule-out used.

The Heat map is evidence for review, not a diagnosis.

---

# Summary

Summary is a single read-only text review of the current analysis. It gathers the specimen, the panels and runs, the suspected antibodies, the rule-outs, and the final ID when one has been confirmed.

Use it when you want the whole workup on one page before you open **Reports**. The clinical identification report is the formatted report for the record. Summary is the on-screen digest and is not a separate saved document.

The text updates when you click **Run Analysis**. If the orange stale warning is showing, the summary still describes the previous analysis. Run analysis again so the summary matches the grades.

When the analysis has a panreactive, autoantibody, or high-prevalence pattern, Summary does not say that no antibodies are suspected. Those pattern sentences are the evidence. An ordinary workup with no such pattern still says no antibodies are suspected when the suspected list is empty.

You cannot type into the summary. Change grades on Reactions, change the final ID on **Suspected Antibodies**, and change clinical context on the specimen record.

---

# Clear a confirmed ID

**Clear** on the Suspected Antibodies tab asks for a reason before it removes a confirmed identification.

The prompt states what will be cleared. Type the reason in the box. A blank reason is not accepted. The reason is stored in the audit log with the operator initials, the specimen, and the time in UTC.

**OK** clears the confirmation and writes the audit event. The specimen returns to an unconfirmed state. Incomplete work can appear on the Worklist again, and Analytics no longer counts that confirmation.

**Cancel** leaves the confirmed ID in place.

Clearing an identification does not delete the reaction grades or the analysis. You can confirm again after you review the evidence. **Help** opens this chapter.

---

# Reports

The Reports tab previews a text report and can copy, print, or export it. Every report begins with the product name, version, and intended-use statement. That statement stays on the preview.

## Choose a report

The **Report** list has eight types:

1. **Specimen Summary** — one accession, its clinical context, linked panels, and final ID. Suspected and ruled-out rows follow the current analysis, not an older saved list. When a counted cell's check cell is 0, that ruled-out line names the cell and says the check cell did not react. A counted cell at CC 2+ keeps the count only. Requires a specimen.
2. **Panel Summary** — one lot’s identity, typing completeness and antigen grid. Requires a panel. If the lot has untyped cells, partially typed antigens, or a lot number stored on another panel, a **Data quality (review before use)** section lists them. These are the same checks the Worklist uses.
3. **Analysis Results** — the current analysis for one specimen, including pattern evidence when a panreactive or autoantibody pattern is present. When autoadsorption leaves cells reactive, that residual comparison is included. Suspected and ruled-out rows follow that analysis. An older saved list is not printed. When a counted cell's check cell is 0, that ruled-out line names the cell and says the check cell did not react. A counted cell at CC 2+ keeps the count only. Requires a specimen.
4. **All Specimens** — every specimen in the database.
5. **All Panels** — every panel lot, with its typing completeness. The name, lot, vendor, cell count, and expiration stay in their own columns, including when the name is long.
6. **Clinical Identification** — the identification report for one specimen, including the confirmed ID when you have confirmed one. A panreactive or autoantibody workup also lists the pattern evidence. Explain citations name the run, so a supporting cell on an autoadsorbed aliquot is not read as the untreated reaction. That wording is evidence, not a diagnosis. An ordinary alloantibody report does not add that block. Requires a specimen. When two or more antibodies are called, the interpretation includes a **Multiple-antibody separation** section. It shows each antibody's isolated reactive cells against the required number, marked **SHORT** when they fall short, or the exemption. After confirmation it checks the confirmed antibodies; before confirmation it checks the suspected antibodies that meet the ID rule.

Panel Summary, Panel Antigram, and the antigen grid on Clinical Identification leave out an antigen that is NT on every cell. A cell that is NT in a column typed on another cell prints NT. A typed minus stays a minus. The stored panel order is unchanged, and Edit on the Panels tab still shows the full order.
7. **Panel Antigram** — the bench antigram for one lot. Requires a panel.

8. **Pending Work** — specimens and panels that still need attention. It does not ask for a specimen or a panel.

**Find** filters the specimen list by accession, type, phenotype, notes, or final ID. **Specimen** or **Panel** appears only for the report types that need one.

## Send it out

- **Copy** puts the full preview on the clipboard.
- **Print** prints the preview. Ctrl+P does the same while this tab is open.
- **Export CSV** saves a spreadsheet. Availability depends on the report type. Specimen and panel lists, and the single-specimen and single-panel summaries, export as CSV. Specimen Summary CSV uses the same current ruled-out list as the preview. When a counted cell's check cell is 0, the CheckCell column names that cell. A counted cell at CC 2+ leaves that column blank.
- **Export PDF** saves a PDF. Clinical Identification and Panel Antigram use a landscape page.

The preview is read-only. To change what it says, update the specimen, the panel, the grades, or the confirmed ID, then return to this tab. The preview refreshes when you change the report type or the selected specimen or panel. Changing the report updates the status line to name that report.

**Help** opens this chapter.

## Report record

Every **Print**, **Export PDF**, and **Export CSV** is written to the audit log. The record holds the report type, the output, the file name, the software version, and a SHA-256 fingerprint of exactly what was issued. Specimen reports also record the confirmed identification and supervisor review at that moment, and appear on the specimen's Timeline, for example *Report exported to PDF: Clinical Identification (A123.pdf); ID at issue: anti-E; fingerprint 3F2A…*. Panel reports appear in the panel's audit history. An export that fails writes no record.

The record also holds the report layout version (for example `T-1A2B3C4D`) from **Preferences > Report template**, which is printed in the Clinical Identification header too.

If a Clinical Identification report was issued and the identification was later cleared and confirmed again, the specimen's status says **Reissue the Clinical Identification report** until a new one is printed or exported.

A Clinical Identification report for a specimen whose identification was ever cleared is marked in its header:
- **AMENDED REPORT** when an identification is confirmed again. Under the final identification, an **Amendment history** lists each earlier identification in order: what it was, who confirmed it and when, who cleared it and when, and the reason given.
- **PREVIOUS IDENTIFICATION WITHDRAWN** when no identification is confirmed now. The same history appears in the interpretation.

Below the history, **Superseded reports** lists each Clinical Identification report printed or exported before the identification was last cleared. Each entry shows when it was issued, how (print, PDF or CSV) and the file name, who issued it, the identification it carried, and the start of its fingerprint, so those copies can be found and recalled or marked superseded. Reports issued after the clear are not listed.

The history comes from the audit log, so the report and the log always agree.

## Recording who received a report

**Sent to** next to the Print and Export buttons is optional. Type who receives this copy, for example "Dr. Lee, 4 West, fax". It is recorded with the print or export in the audit log (up to 200 characters), shown on the investigation timeline, and listed with each superseded report, so everyone who received an identification that was later cleared can be notified. Leave it blank when the report is not being sent anywhere; the superseded list then says "recipient not recorded".

## Send to LIS

When an HL7 outbound folder is set in **Tools → Preferences**, HemoIQ sends the final identification to the laboratory information system (LIS) as an HL7 v2.5 ORU^R01 message. It writes one file per message to that folder, and the interface engine picks it up from there. Each file is named by its message control id, for example `HIQ26122409301512301.hl7`. HemoIQ writes it under a temporary name and renames it when it is complete, so the engine never reads a half-written file.

- **Automatically:** a message is sent when you confirm an identification on the Analysis tab, and again when a confirmed identification is cleared. A first confirmation has result status **F** (final). A confirmation that replaces a cleared one has status **C** (corrected). A clear also sends status **C**: the earlier antibody results are marked deleted, with the reason, and the message says that no identification is currently confirmed.
- **On demand:** **Send to LIS** appears next to **Copy** for the specimen reports. It sends the specimen's current result again, or its withdrawal if the identification was cleared. It needs the Record results permission.

The message carries the MRN, the patient's name, date of birth and sex as recorded, and the accession as the filler order number. It also carries the collection and received times, one antibody result for each identified antibody (local codes that keep the antigen's case, such as `ANTI-K` and `ANTI-k`), the interpretation comment, and the antigen-negative blood requirement from the patient record. It names who confirmed the identification. A message sent after the supervisor review (with **Send to LIS**) also names the reviewer; recording the review does not send a message by itself. A note states that HemoIQ is decision support and that its analysis is evidence, not a diagnosis.

A failed send (for example, an unreachable network folder) never undoes the confirmation. The status line says what happened, and the failure is listed in **Tools → LIS Message Log**. Fix the folder, then use **Send to LIS** to send the result again. Each message written or failed is recorded in the audit log (`lis_message_sent`, `lis_message_failed`) by control id and file name. The message content itself is not stored in HemoIQ.

## Bench worksheet and clinical workup

**Bench Worksheet** prints a blank grid for manual grading: the specimen header, each linked panel (or the selected one) with its antigen typing, blank IS / 37 / AHG / CC cells and the lab's extra phases, an autocontrol row and signature lines. It is not a result.

The Specimen Summary and Clinical Identification reports include a **Clinical workup and transfusion requirements** block: the antibody history card, the transfusion requirements, anti-CD38 therapy and RhIG doses, the specimen age, the warm-autoantibody plan and aliquots, the eluate interpretation, the critical-result calls and the grid review status.

---

# LIS message log

**Tools → LIS Message Log** has two tabs. **Outbound** lists the HL7 result messages HemoIQ wrote to the LIS outbound folder, newest first, and any that failed. **Inbound** lists the patient and order messages HemoIQ read from the inbound folder.

## Outbound

Columns:

- **When**: when the message was written, or when writing it failed.
- **Outcome**: Sent or Failed.
- **Accession**: the specimen.
- **Trigger**: confirmed, cleared, or manual (**Send to LIS** on the Reports tab).
- **Status**: the result status in the message. F is final. C is corrected (an amended identification, or a withdrawal).
- **Control id** and **File**: the message control id (MSH-10) and the file name, which is the control id followed by .hl7.
- **Operator**: the Windows login.
- **Error**: why a failed message was not written.

The log comes from the audit trail. It records the control id and file name, not the message content. To send a failed result again, fix the folder in **Tools → Preferences** if needed, then open the specimen on the Reports tab and choose **Send to LIS**. **Refresh** reads the log again. **Help** opens this chapter.

When **Also write a FHIR R4 bundle (.json) beside each HL7 result** is on in Preferences, each result is also written as a FHIR R4 Bundle file with the same control id and the extension .json: a DiagnosticReport (final, corrected, or entered-in-error for a withdrawal), one Observation per antibody (the case of the name is kept, so anti-K and anti-k stay different), Observations for the antigen-negative requirement, confirmed-by and reviewed-by, and the Patient and Specimen. If the HL7 file cannot be written, the FHIR file is removed too. Nothing is written from the training workspace. The report states that the results are evidence for trained staff, not a diagnosis.

## Inbound

Set **HL7 inbound folder** in Preferences. HemoIQ reads `.hl7`, `.txt` and `.msg` files there every 30 seconds while it is unlocked, or at once with **Read inbound now**. There is no network listener: your interface engine drops files into the folder. Each file holds one HL7 v2 message, with any delimiters and escape sequences the message declares.

- **ADT^A01, A04, A08** add or update the patient: name, date of birth and sex from PID, with the MRN taken from the PID-3 identifier of type MR (or the first one). Blank fields keep what HemoIQ already has, and blood bank fields (antibody history, antigen-negative requirements, comments) are never changed.
- **ORM^O01** and **OML^O21** add the specimen (accession from SPM-2, OBR-3 or ORC-3) with its MRN, specimen type, collection and receipt times, ordering provider, location and encounter. ORC-1 CA, OC or DC cancels an open investigation.
- A message that would change a specimen with a confirmed identification, or a locked specimen, is refused: HemoIQ never overwrites a confirmed specimen. So is an order whose MRN differs from the specimen's.
- Every change goes through the same checks, permission (record results) and audit entries as typing it in. A message is applied whole or not at all.

HemoIQ writes an acknowledgement for each file to the `ack` subfolder (MSA AA accepted, AE refused, AR not understood or not supported, with an ERR segment that says why) and moves the file to `processed` or `error`.

The **Inbound** tab shows when each message was read, the outcome, the message type, accession, control id, file, operator, and the changes made or the error. Orders create specimens for the lab to work up; they never record results or confirm anything.

---

# Analytics

Analytics counts confirmed antibody identifications over a date range. It uses only identifications a user confirmed with **Confirm ID**. Suspected rows that were never confirmed are not included. Cancelled investigations are left out of every figure on this tab: antibody counts, turnaround and workload.

## Date range

- **From** includes confirmations on or after that date.
- **To** includes confirmations on or before that date.
- **30 days**, **90 days**, and **12 months** set the range through today.
- **All time** includes every confirmed identification, including any that have no confirmation date.
- **Refresh** reloads the cards, charts, and grid.
- **Export CSV** saves the detail rows.
- **Help** opens this chapter.

The line under the toolbar names the range that is actually in use. Changing the range updates the status line to name that range and the confirmed-specimen count.

## What the numbers mean

- **Confirmed specimens** is how many specimens had a confirmation in the range.
- **Distinct IDs** is how many different specificities appear.
- **Total occurrences** counts each specificity once per specimen. A call of anti-E; anti-K adds one to anti-E and one to anti-K. Antigen names are case-sensitive, so anti-E and anti-e are counted separately; only the "anti-" prefix ignores capitals.
- **Most common** is the specificity with the highest occurrence count.

The two charts show counts by specificity and the trend over time. When the range has no confirmed identification, each chart shows that title and does not draw a negative count scale. The grid under the charts lists the same breakdown. Use the grid when you need the exact counts behind a bar.

## Drill-down

Select a row to list the investigations behind its count in the panel beside the antibody grid. Then choose **Open**, or double-click, to go to the investigation on the Specimens tab. You can select a row in:
- the antibody grid: the confirmed investigations with that specificity in the range, newest first, with who confirmed each;
- **Workload by technologist**: that person's confirmations and supervisor reviews in the range;
- **By ordering location**: the investigations received from that location in the range, marked Confirmed, Open, or Inactive.

Each list uses the same rules as the count it came from, so the number of rows matches the count. Changing the date range or choosing **Refresh** clears the list, because the old list may no longer match the new counts.

Analytics describes work this laboratory confirmed in the application. It is not a population frequency and it does not change any specimen.

## Antibody prevalence by month

The **Antibody prevalence by month** tab beside the monthly specimen chart follows how often each antibody is confirmed over time, for quality-management reporting. It uses the same date range as the rest of the tab.

- Only confirmed, not cancelled, final identifications with a confirmation date are counted. Each is placed in the calendar month it was confirmed.
- **Counting rule:** within one month each patient counts **once per antibody**, however many specimens named it. The patient is the MRN; a specimen without an MRN counts as its own patient. A patient confirmed with the same antibody in two different months counts in both months.
- **Patients** charts how many patients had the antibody that month. **% of patients investigated** divides that by the number of different patients with any confirmed investigation that month.
- Only "anti-" specificities are charted, with antigen case kept (anti-E and anti-e are separate lines). A result that names no specificity, such as All Clinically Significant Antibodies Ruled Out, counts only in the number of patients investigated.
- The list on the left has every antibody in the range with its number of patient-months. The five most frequent are checked at first; check or clear any of them, or choose **Top 5** to go back. Your choice is kept when the range changes, as long as one of the checked antibodies is still present.
- The **Monthly prevalence** tab at the bottom lists the checked antibodies by month: patients, patients investigated, and the percentage.
- **Export Excel** saves an .xlsx workbook with five sheets: the monthly counts and the monthly percentages for the checked antibodies (all antibodies when none is checked), the same series in long form, the de-duplicated per-patient counts behind them (month, MRN, antibody, the specimens that named it), and a sheet with the range, the counting rule and the software version. The workbook contains patient MRNs: store and share it as protected health information.

These are counts of this laboratory's own confirmed work, not population frequencies, and they do not change any record.

## Turnaround

The purple and red cards measure workflow time for investigations **received** in the selected date range. Cancelled investigations are not counted.

- **Received → confirmed** is the median time from the received date to the confirmed identification, in days, with the 90th percentile and the number of investigations. When a received time is recorded on the specimen it is used exactly; otherwise the received date is counted from midnight and the figure is an upper bound.
- **Confirmed → reviewed** is the median time from confirmation to supervisor review, in hours, for investigations that have a review.
- **Overdue open investigations** counts active investigations with no confirmed identification that are older than the Preferences **Turnaround threshold (days)**, default 3.
- **Warnings overridden** counts warnings a user chose to continue past in the range:
  - an identification confirmed with the analysis missing or out of date, testing still open, or the multiple-antibody separation criterion not met;
  - a specimen saved with an encounter number already on another patient's specimen, or a pregnancy recorded for a patient recorded as male.
  - **Show cases** lists them in the investigations list below, newest first, with the warnings that were overridden and who confirmed. Select one and choose **Open**.
  - Overrides are listed newest first, with the warnings and who continued past them.
  - A confirmation that was later cleared still counts, because the override happened; its detail starts "No longer the current identification."
  - **Export CSV** adds the list at the end.

The overdue list at the bottom shows each case, oldest first, with its current status. Select one and choose **Open** to go to it. **Export CSV** adds the turnaround figures and the overdue list after the antibody counts. The 90th percentile uses the nearest-rank method.

## Workload by technologist

The table beside the overdue list shows work done in the selected date range by each set of initials.

- **Confirmed** counts identifications whose **Identified by** is these initials and whose confirmation date is in the range.
- **Multiple Ab** counts the confirmations that name more than one antibody, such as anti-E; anti-K.
- **Reviews** counts supervisor reviews recorded under these initials with a review date in the range.
- **Median TAT** is the median time from receipt to confirmation, in days, for this person's confirmations.

Initials are matched regardless of case. When the initials belong to a user in **Preferences > Users & roles**, the name is shown too. Cancelled investigations are not counted. **Export CSV** adds this table after the turnaround figures.

## By ordering location

The **By ordering location** tab beside **Workload by technologist** groups investigations **received** in the date range by the ordering location recorded on the specimen. Locations match regardless of case and surrounding spaces. Specimens with no ordering location are listed last as **(not recorded)**.

- **Received** is how many investigations came from that location.
- **Confirmed** is how many of them have a confirmed identification.
- **Open** is how many are active with no confirmed identification.
- **Median TAT** is the median time from receipt to confirmation, in days.

Cancelled investigations are not counted. **Export CSV** adds this table at the end.

## Activity by user

The **Activity by user** tab counts work recorded in the audit log, by Windows login and by the local date of each event in the range. It covers reaction entry and amendments, which initials-based workload cannot.

- **Entered** is reaction cells saved for the first time, or saved where every phase was still NT.
- **Changed** is reaction cells whose recorded result was replaced. The audit entry keeps the original value.
- **Specimens** is how many different specimens the user saved reactions on, confirmed, cleared, or reviewed.
- **Confirmed**, **Cleared**, and **Reviews** count identifications confirmed, identifications cleared (amendments), and supervisor reviews.
- **Overrides** counts the warnings this login continued past: identifications confirmed past a Confirm ID warning, and specimens saved past a warning. It is the per-person view of the **Warnings overridden** card, and is not added to the activity total. Select a user's row to list those cases in the investigations list below, with the warnings that were overridden; select a case and choose **Open** to go to it.

When the login belongs to a user in **Preferences > Users & roles**, the name and initials are shown with it. Saving a reaction grid without changing a cell writes nothing to the audit log, so it is not counted. **Export CSV** adds this table at the end.

---

# Search

The Search tab has two sections: **Investigations** and **Reagent cells by antigen**.

## Investigations

Type into the search box and press Enter or select **Search**. It matches accession, MRN, patient name, date of birth, final antibody, previous antibodies, final comment, the initials of whoever confirmed the identification, collector, locations, ordering provider, encounter number, and the name, manufacturer or lot number of any panel the specimen was tested on. To find every investigation tested on a lot (for example after a reagent recall or a lot problem), search for the lot number. Matching ignores case and finds partial text, so `mrn-12` finds MRN-1234. Every word must match, so `doe jka` finds Doe's anti-Jka investigation and nothing else.

**From** and **To** limit results to specimens received in that range, including both end dates. A date range can be used without search text. An empty search is refused.

Results are newest first and show the encounter, the derived investigation status, and the panels tested (name, manufacturer and lot). Double-click a row or select **Open** to go to that specimen on the Specimens tab. **Compare…** opens a read-only side-by-side comparison of the selected patient's investigations (see Compare investigations).

## Reagent cells by antigen


Search finds panel cells whose antigen profile matches a pattern you build. Use it to locate cells for selected-cell testing or to see which lots carry a profile.

## Build the pattern

Each antigen is a button. Click it to cycle **Any → + → −**.

- **Any** ignores that antigen.
- **+** (green) means the cell must have the antigen.
- **−** (gray) means the cell must lack the antigen.

For antigens you marked +, **Positive cells** chooses zygosity:

- **Both** accepts any antigen-positive cell.
- **Homozygous** accepts an explicit ++ or an antigen-positive cell whose antithetical antigen is negative.
- **Heterozygous** accepts cells where both of the antithetical antigens are positive.

An untyped partner is not treated as negative. Antigens without an antithetical pair, such as D, stay a simple antigen-positive match.

## Run it

**Search** fills the results grid. **Clear** sets every antigen back to Any and sets Positive cells back to Both. The **Results** count is the number of matching cells. The status line names homozygous or heterozygous when that choice is in effect, so a smaller count is not read as an ordinary antigen-positive match. An E+ cell whose e is NT is left out of a homozygous search. Opening Search replaces a status line left by another screen. Leaving Search and coming back keeps the last search result on the status line. Selecting a result updates the status line to name that panel, lot, and cell. Double-click a result, or select it and press Enter or **Open**, to show that panel with that cell selected. The panel list brings that lot fully into view, including when it is the last lot. The status line names the cell. The antigen used in the search is brought into view on that grid, and the cell number stays on screen. When several antigens are set, those columns are shown first and stay on screen with the cell when that panel is scrolled, so the earlier one stays beside the later one. Choosing another lot restores the panel's own column order.

Each row is a panel, lot, and cell, followed by the stored antigen typing. A finished search brings the antigen used in the search into view on the result row. The panel, lot, and cell stay on screen. When several antigens are set, those columns are shown first and stay on screen with the panel, lot, and cell when the row is scrolled, so the earlier one stays beside the later one. A warehouse antigen that is blank on every matching cell is left off the row. Clearing the search, or searching on one antigen, restores the usual column order, including a warehouse column the matches left blank. The column headings stay visible while you scroll down the rows. The panel name and the lot are shown in full. A typed minus stays −. An antigen that was not tested shows NT, which is not the same as antigen-negative. A warehouse column that stays, because some matching cell types it, shows NT on a cell that was not typed for that antigen. An explicit ++ stays ++. Matching looks across the lots stored in the database, including extra warehouse antigens when a panel types them.

A − criterion matches only a typed minus. Cells stored as NT are left out of that search.

Search does not change grades or confirm an identification. To test a cell you found, enter the grades on the Reactions tab for the specimen you are working up.

## Saved searches

On the Investigations search, **Saved** lists the searches you saved. Choose one to fill in the text and dates and run it. **Save…** stores the current text and dates under a name; a date range that ends today is saved as "last N days", so it keeps moving forward, and any other range is saved as fixed dates. **Delete** removes the chosen search. Saved searches are kept for your login on this workstation.

---

# Rules

Rules are optional, per-antibody overrides of the default rule-out settings. When a rule exists for an antibody, analysis uses that rule. When it does not, analysis uses **Default rule-outs** from Preferences.

## The list

- **Name** is the label you gave the rule. Selecting a rule updates the status line to name that rule.
- **Antibody** is the specificity it applies to. Capitals in "Anti-" do not matter, but the antigen is case-sensitive: a rule for anti-K does not apply to anti-k, and the same holds for C and c, E and e, and S and s.
- **Het OK** means a heterozygous antigen-positive cell may count toward the rule-out.
- **Add** creates a rule. Ctrl+N does the same while this tab is selected. **Edit** opens the selected rule. **Delete** removes it after you confirm. **Refresh** reloads the list.
- Rules change which antibodies are ruled out. Once users are registered, adding, editing and deleting rules needs the Supervisor or Administrator role; other users see the reason and nothing changes.
- Every add, edit and delete is written to the audit log with all the rule's settings: name, antibody, exception antigen, heterozygous cells, minimum count and separation exemption. An edit keeps the old and new values, and a delete keeps the deleted rule. Saving an edit that changes nothing writes no entry.
- After a rule changes, open investigations analyzed before the change appear on the Worklist as **Stale analysis** until they are analyzed again. A changed clinical Preference has the same effect. Confirmed identifications are not reopened.
- **Help** opens this chapter.

## Export and import

**Export…** saves every rule to a JSON file, for example to copy a validated rule set to another HemoIQ installation or keep it with your procedure documents.

**Import…** reads such a file and changes nothing until you confirm:
1. HemoIQ checks the file and lists what it would do: rules to **add**, rules to **update** (with each changed setting, such as "rule-out cells 2 → 3"), rules that are **unchanged**, and entries it **refuses**, with the reason.
2. Rules are matched by antibody, so a file rule for anti-K updates your anti-K rule whatever it is named.
3. Entries are refused when the antibody is not a known antigen in its exact case, the name is missing, the count is outside 1–5, the exception antigen is unknown, or the file has two rules for one antibody.
4. When you confirm, the adds and updates are written together. Each is audited like a manual add or edit. If any write fails, none are kept.
5. Rules that are not in the file are kept; this import never deletes a rule. To copy rules and Preferences together, and optionally remove rules the file lacks, use **Tools > Import Lab Configuration…** (see Preferences help).
6. Importing needs the same role as editing rules. Open investigations analyzed before the import appear as **Stale analysis** on the Worklist.

## The detail pane

The right pane is read-only. It shows the name, antibody, exception antigen, whether heterozygous cells are allowed, the minimum rule-out count, and the description. Change those fields with **Edit**.

**Exception antigen** limits heterozygous permission to that antigen on the antibody named in the rule. A rule for anti-D with exception C does not let heterozygous C cells rule out anti-C. Leave the exception blank when the rule is only a count and a zygosity choice for its own antibody.

**Min Ruleout Count** replaces the default count for this antibody only. The Ruled Out tab shows that number in the **Needed** column and explains when the custom rule was used.

Rules apply the next time you run analysis. They do not rewrite a final ID you have already confirmed.

## Sandbox

**Sandbox…** (Supervisor or Administrator) runs an edited copy of the rules against past cases and compares the results with the current rules without saving anything. See **Rule sandbox**.

---

# Rule editor

This dialog adds or edits one custom rule-out rule.

- **Rule Name** is the label shown in the list.
- **Antibody** is the specificity. Pick one from the list or type a name such as anti-K.
  - The antigen must be a known antigen in its exact case. For example anti-fya is refused with "Did you mean anti-Fya?", because a rule that names no real antigen would never apply.
  - Each antibody can have only one rule, because only one is used for its rule-out count and separation settings. A second rule for the same antibody is refused and names the existing rule. Edit that rule instead.
  - anti-K and anti-k are different antibodies and can each have a rule.
- **Description** is a short note about why the laboratory uses this rule.
- **Exception Antigen** is optional. Pick or type an antigen when the rule depends on one.
- **Heterozygous OK** allows a heterozygous cell to count toward the rule-out. Leave it unchecked when only homozygous cells should count.
- **Min Ruleout Count** is how many qualifying antigen-positive nonreactive cells are required. The box starts at 3. Preferences limits the default count to 1–5; a custom rule replaces that default for this antibody.

- **Separation not required** exempts this antibody from the multiple-antibody separation criterion. Normally, when two or more antibodies are called together, each needs reactive cells that carry its antigen and are negative for the other called antigens.
- **Exempt from (antigens)** limits the exemption to the listed partner antigens, separated by commas. For example, anti-f with **e, c** (f-positive cells are always c-positive and e-positive). Leave it blank to exempt the antibody from every partner. Antigen names are case-sensitive: E and e are different.

**Save** stores the rule. The next analysis uses it for that antibody in place of the default count. **Cancel** discards the dialog. **Help** opens this chapter.

Delete a rule from the Rules tab if you want that antibody to return to the default.

---

# Rule sandbox

**Rules → Sandbox…** lets a Supervisor or Administrator try a proposed rule set on past cases before changing the real rules.

1. The grid starts with a copy of the current rules. Edit the copy: change rule-out cell counts, allow heterozygous cells, add or delete rows. The real rules are not changed.
2. Choose the cases: **Specimens created from … to …**, or a list of accession numbers. At most 500 cases run at once.
3. **Run sandbox** analyzes each case twice in memory, with the current rules and with the proposed rules. Each case uses its own identification-rule override (an analysis that was set to 1+1, for example) exactly as Run Analysis does, with one copy of the lab settings for the whole run.

The table shows each case's suspected antibodies under both rule sets, the number of ruled-out antibodies under each, whether the confirmed final identification agrees (each confirmed antibody suspected and none ruled out), and what changed. A case where the proposed rules would rule out an antibody that was confirmed is marked **RULES OUT A CONFIRMED ANTIBODY**. The summary counts cases changed, rule-outs and suspected antibodies added or removed, and final-ID agreement lost or gained.

Nothing is saved: no rule, rule-out, suspected list or analysis snapshot. The only record is one audit entry (rule_sandbox_run) with the scope and the counts. To adopt the proposed rules, change them on the Rules tab, where every change is audited.

---

# Home

Home is a read-only summary of the laboratory's work. Nothing on it changes data. It is the last tab, and HemoIQ opens on it at startup unless you clear **Open on the Home tab at startup** in Preferences (a setting for this workstation only).

Home refreshes in the background when you open it and whenever the Worklist refreshes while it is showing, for example after you save reactions or confirm an identification. **Refresh** reloads it now; the time of the last refresh is shown beside it.

## Work waiting

One card for each Worklist category: incomplete reactions, stale analyses, items expiring soon, expired items, and items to review. Click a card to open the Worklist showing only that category. On the Worklist, click the same card again, or **Show all**, to see every category.

## Investigations

- **Started**: investigations received in the period (the received date, or the date the specimen was added when no received date was recorded).
- **Confirmed**: final identifications confirmed in the period.
- **Awaiting review**: identifications confirmed in the period that have no supervisor review yet. It is counted only when **Require supervisor review** is on in Preferences.

**Today** is the current date. **This week** starts on Monday. Cancelled investigations are not counted.

## Alerts

- Expired panel lots, results recorded with an expired reagent, and data consistency findings are shown in red.
- Lots and specimens that expire within the Preferences warning period, and panel data issues (a duplicate lot or an untyped panel), are shown in gray.
- **Open** lists the matching items on the Worklist.
- The last time the data consistency check ran. It runs once a day by itself; when the last run is more than a day old the line says it is overdue. Run it now from **Tools > Data Consistency Report**.

## Your recent specimens

The specimens you added or changed most recently, from the audit log of the signed-in Windows login, newest first, with their investigation status and final identification. Double-click a row, or select it and choose **Open**, to show it on the Specimens tab.

## Quick actions

- **New specimen…** opens the Specimens tab and its new-specimen dialog.
- **Import panel…** opens the Panels tab and its panel import.
- **Search** opens the Search tab.

New specimen and Import panel are disabled for a view-only login. Press **Ctrl+K** anywhere for the command palette.

---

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

---

# Lab setup wizard

The first time HemoIQ opens a database that has no laboratory profile (the default laboratory name and no report header) and no setup on record, it offers the **Lab Setup Wizard**. **Tools → Lab Setup Wizard** opens it at any time.

The wizard has five steps. **Next** keeps a step's entries, **Skip this step** leaves those settings as they are, and **Back** returns to an earlier step. Nothing is saved until **Finish**.

1. **Laboratory and report header**: laboratory name, department, and the address, phone and accreditation printed on reports. The report template in Preferences adds a logo and a footer.
2. **Users and roles**: until the first user is registered, anyone can record results. When no user exists, enter your Windows login and initials to become the first Administrator. **Manage users** opens the Users dialog to add other users and roles.
3. **ACS antigens**: antigens added to the fixed core. An antibody to each one must also be ruled out before *All clinically significant antibodies ruled out* is suggested. Names are case-sensitive.
4. **Backups**: the backup folder (use another disk or a network share), how often to back up (0 = off) and how many backups to keep.
5. **Theme**: System, Light, Dark or High contrast, for this workstation.

**Finish** needs the *Configure preferences* permission. It saves the steps that were not skipped and writes one *lab_setup* entry in the audit log, with the values before and after. **Skip setup** changes nothing but records that setup was declined, so it is not offered again at start-up. Closing the window with its close button records nothing, so the wizard is offered again next time.

Every setting can also be changed later in **Tools → Preferences**.

---

# Purge database

**Tools → Purge Database** removes old specimens so the database file can shrink. The application also offers this dialog at startup when the file is at or above 80 percent of the maximum size in Preferences.

The text at the top shows the current file size and the configured maximum.

## What to remove

- **Keep specimens from the last N days** deletes specimens older than that many days. The box starts at 365.
- **Delete specimens created before** a date you pick on the calendar.

The preview line states how many specimens match before you commit.

## Archive

**Create an archive of the purged data** is checked by default. Leave it checked unless you have another copy of the records. The archive holds specimen records and should be stored securely. The completion message includes the archive path. Open that file later with **Tools → Open Archive**.

**Include selected cells and competency records** (checked by default) also puts a snapshot of the whole selected-cell inventory and every competency record in the archive. They are not patient data and are never deleted by a purge: they stay in the live database too.

**Purge** deletes the matching specimens after you confirm. Once users are registered, only an Administrator can purge. If any matching specimen has a confirmed identification, an archive is required: without one, the purge is refused and nothing is deleted. The deletion and its audit entry are saved together. Panels that are still needed by remaining specimens stay. **Cancel** closes the dialog without deleting anything.

After a purge, every tab reloads. The status bar reports how many specimens were removed and the new database size. **Help** opens this chapter.

---

# Open archive

**Tools → Open Archive** reads an archive created by Purge Database and can restore specimens that are no longer in the live database.

1. Click **Browse…** and choose the archive file. The path box shows the file you picked.
2. The summary states what the archive contains.
3. The grid lists each specimen with accession, type, created date, recorded evidence, and status. **Recorded** is the final identification when one was confirmed. Otherwise it is the antibodies stored with the specimen, plus DAT and notes. That text is the archive record, not a new identification. Status tells you whether that accession is already in the live database.
4. **Restore** copies missing specimens back into the database, including the saved analysis snapshot. That snapshot is the record of the last analysis, not a new identification. Restore stays disabled until an archive is loaded. Specimens that are already present are skipped and are not overwritten.
5. When the archive also contains panel lots that the live database does not have, those lots are restored with the specimens, including the saved antigen order. An order already stored for a lot that is still in the database is left as it is.

6. **Also restore selected cells and competency records** (on by default) brings back selected-cell vials and competency records from the archive's snapshot that are no longer in the live database. A record that is still live is kept as it is.

**Close** leaves the live database unchanged.

The completion message reports how many specimens were restored, how many were skipped because they were already present, and how many panels were restored. Every tab reloads after a successful restore. **Help** opens this chapter.

Store archive files with the same care as the live database. They contain specimen records.

---

# Audit log

**Tools → Audit Log** shows the append-only record of clinical actions. Events are never edited or deleted in this window.

Columns:

- **UTC** — when the event was recorded, in Coordinated Universal Time.
- **Operator** — the Windows login that recorded the action. Lab initials used on Confirm ID stay in the exported before-and-after detail.
- **Action** — what happened, such as confirming or clearing an identification, or saving a reaction.
- **Type** — the kind of record, such as a specimen.
- **Entity** — which record the event refers to.
- **Reason** — the text entered when a reason was required, including the reason from **Clear** on a confirmed ID.

**Find** narrows the newest 5,000 events by accession, action, Windows login, record type, or reason. **Export CSV…** saves those visible rows as a spreadsheet. **Close** returns to the main window. **Help** opens this chapter.

The log is a history of actions taken in the application. It is not the clinical report. Use **Reports** for the identification document, and use this dialog when you need to see who confirmed or cleared an ID and why.

**Tools > Verify Audit Log…** checks that no entry was edited, deleted or inserted outside HemoIQ. Each entry carries a hash of its content and of the entry before it; the check reports the first entry that fails, and is itself recorded. See **Security, backups and de-identified export**.

---

# Security, backups and de-identified export

These tools protect the record of who did what, keep a verified copy of the database, and let you share cases without patient identifiers.

## Windows password at Confirm ID and review

When **Preferences → Require Windows password to confirm and review identifications** is on, **Confirm ID** on the Analysis tab and **Supervisor review** on the Specimens tab ask for your Windows password after the other checks, just before the change is saved. The standard Windows prompt shows only the account signed in to Windows. Use your password; a PIN or smart card may not be accepted.

- **Cancel** stops the action and changes nothing.
- A wrong password, or a password for another account, changes nothing and is recorded in the audit log as **reauth_failed** (the outcome only; the password is never stored, logged or audited).
- After three failures in a row HemoIQ says so plainly. Check Caps Lock and the keyboard layout, and ask your system administrator if you have forgotten the password.

Only an Administrator can turn this setting on or off, and each change is audited.

## Verify Audit Log

Every audit entry carries a SHA-256 hash of its own content and of the entry before it, so the entries form a chain. **Tools → Verify Audit Log…** walks the chain and shows either that every entry is unchanged and in order, or the first entry that fails and why: its content was edited, an entry before it was deleted or one was inserted, or it was added outside HemoIQ. Deleting the newest entries is detected too. Each verification is itself recorded in the audit log. The scheduled data consistency check also verifies the chain and lists a broken chain as one finding.

The chain proves that the log was not changed by someone editing the database file. On its own it does not stop someone who rewrites the entire log and recomputes every hash, so HemoIQ also keeps a **keyed hash**.

### Keyed audit hash

Each entry also carries an HMAC-SHA256 of its chain hash under a secret audit key. Someone who edits the database cannot recompute it without the key. On a local (SQLite) database the key is created with the upgrade and protected by Windows for this computer (DPAPI, machine scope). On a shared SQL Server database the key is a file named in `database.json` (**AuditKeyFile**), kept on a share that HemoIQ users can read but the database administrator cannot; see *Shared database (SQL Server)*.

Keyed hashing starts at the upgrade: older entries are covered by the unkeyed chain only, and **Verify Audit Log** reports both checks: the chain for every entry, and the keyed hash from the first keyed entry on. If the key is not available on this workstation (for example a DPAPI key from another computer), the keyed entries are reported as not checkable here, not as failed.

**Tools → Start New Audit Key…** (Administrators, with a reason) starts a new key period, for example after a workstation or key file may have been exposed. The change is announced in the log with an **audit_key_started** entry signed by the previous key, so a key cannot be swapped in unnoticed.

**Tools → Export Audit Chain Head…** saves a small signed file naming the newest entry and its hash. Keep it outside the database (print it, or send it to your quality unit): a later rebuild of the log up to that entry cannot reproduce it. The export holds no patient data and is audited.

## Electronic signatures

Confirming an identification and recording the supervisor review each record an electronic signature: the signer's full name and login, the date and time in UTC and in local time, and its meaning (**Identified by** or **Reviewed by**), linked to the specimen. It is saved together with the change and recorded in the audit log as **electronic_signature**, shown on the Clinical Identification report under *Electronic signatures*, and marked when the password was re-entered for it. Clearing or re-confirming the identification withdraws its signatures (they are kept, marked withdrawn, never deleted).

## Backups

When the laboratory database is on SQL Server (see **Shared database (SQL Server)**), HemoIQ makes no scheduled backups: scheduled backups and restore tests are the database administrator's job. **Tools → Back Up Now** makes an extra *copy-only* backup on the database server (`BACKUP DATABASE … WITH COPY_ONLY, CHECKSUM`) and checks it with `RESTORE VERIFYONLY`; a copy-only backup does not disturb the administrator's backup chain. The file is written to a folder on the server (the instance's default backup folder, or **ServerBackupFolder** in `database.json`). If your SQL Server login may not back up the database, HemoIQ says so and changes nothing.

HemoIQ backs up the SQLite database automatically (by default daily) during its hourly housekeeping, and on request with **Tools → Back Up Now**. Each backup is a consistent copy named after the database and the time, for example `hemoiq_2026-12-24_093000.db`, followed by a test restore: the copy is opened read-only, SQLite's integrity check must pass, and the row counts of the main tables must equal the live database's. The outcome is audited as **backup_completed** (with sizes and counts) or **backup_failed** (with the reason).

Set the interval (0 = off, 24 = daily), the number of backups to keep (default 14) and the folder (blank = the HemoIQ data folder's **backups** subfolder) in Preferences. After a verified backup, older backups of the same database in that folder are deleted beyond the number to keep; no other file is touched. A folder on another disk or a network share protects against disk failure.

The last backup's time and outcome show in Preferences and as the tooltip of **Back Up Now**. A failed backup, or no verified backup within the interval plus two hours, is listed on the Worklist and in the status-bar alert until a verified backup is made.

## Roles and Permissions

**Tools → Roles and Permissions…** shows which role may do what. Roles are Technologist, Supervisor, Medical Director, Administrator and Read-only. By default the Medical Director has the Supervisor's permissions (supervisor review, clearing and reinstating identifications, rules, recording results and de-identified export); user administration, Preferences and purging stay with the Administrator.

With HemoIQ accounts (see *Sign in*) the same roles apply; only how people sign in changes.

Only Administrators can change the matrix. Two cells are fixed: the Administrator always keeps **Manage users and roles**, so the laboratory cannot lock itself out, and the Read-only role can never be given a permission that changes data. **Restore defaults** ticks the boxes as HemoIQ ships them. Saving needs a reason and is audited with the matrix before and after; the change takes effect at once.

## Export De-identified Cases

**Tools → Export De-identified Cases…** (Supervisor or above by default) writes one specimen, or the confirmed investigations identified between two dates, to a ZIP with `cases.json`, `cases.csv`, `reactions.csv`, `panel_cells.csv` and a README. It holds the panels (lot, cells, antigen typing), runs and reactions, the analysis results and the final identification, and the comments.

- Patient name, MRN, date of birth, encounter, accession numbers, collector, locations, ordering provider, operator names, logins and initials, and panel donor ids are removed.
- Cases, patients, panels and operators get random codes that are consistent within one export. The key is kept only while the export runs and is never saved.
- Dates either move back by one random number of days for the whole export, so intervals are kept, or are reduced to the year.
- Free-text comments are scrubbed of the identifiers HemoIQ knows (names and their parts, MRN, accession numbers, encounter, initials, logins) and of MRN-like and long number patterns. Dates written in free text (2026-03-01) are shifted like the other dates.

### Review free text before export

When the cases hold any free text, **Export…** first opens **Review free text before export**. Each distinct value is listed once, with the places it comes from (for example *Specimen notes* or *Final identification comment*). **Exported text** shows the text exactly as it will be exported, and the table below it lists each removal with why it was made:

- **Yellow**: removed automatically. **Red**: removed by you. **Green, underlined**: restored by you.
- **Restore** puts an automatic redaction back after you type a reason, for example "Kell is the antigen system, not the patient's name". Only name parts, short tokens and long numbers can be restored. Known identifiers (the full name, MRN, accession, encounter) and dates cannot. **Undo** reverses your choice.
- **Remove** redacts text HemoIQ could not recognize, such as a relative's name or a phone number written in words. Tick **in every value** to remove it everywhere it appears.
- **Export reviewed text…** continues to the save dialog. The file holds exactly the reviewed text. If the cases change before you save, the export stops and asks you to review again.

**Preferences → De-identification allow-list** holds the lab's safe terms (antigen system names such as Kell, Duffy, Kidd, Lewis; method names), separated by commas, semicolons or new lines. A term on the list is never removed when it matches a name part or a short token; it does not protect a full name, an MRN or a date.

The export is recorded in the audit log with who exported, the scope and the number of cases, never the content. After a review the entry also records how many values were reviewed, the automatic and manual redaction counts, and each restore with its place and reason (not the restored text). Exported results are evidence for trained staff, not a diagnosis.

---

# Shared database (SQL Server)

By default each workstation keeps the laboratory database in a local SQLite file. When several workstations must work on the same specimens, panels and rules, the laboratory can keep the database on Microsoft SQL Server instead. Every workstation then reads and saves the same data, and the audit log is one log for all of them.

## Database Connection

**Tools → Database Connection** shows the database in use and lets an Administrator choose between:

- **Local SQLite file (one workstation)**: the default.
- **Shared SQL Server database**: enter the **Server** (for example `LABSQL01\HEMOIQ`) and the **Database**.

Sign in with the **Windows account** (recommended: nothing is stored, and IT controls access with Windows groups) or with a **SQL Server login**. A SQL login's password is stored encrypted for this computer with Windows DPAPI, never in plain text. Leave the password empty to keep the stored one.

**Encrypt the connection** is on by default. **Trust the server certificate** is only for a server without a certificate this workstation trusts. **Imported files folder** is where imported panel source files are kept; use a share every workstation can reach, so each can open what another imported.

**Test connection** signs in without changing anything and reports the server version, whether the database exists, its HemoIQ schema version, and whether read committed snapshot is on. **Save** writes the setting for this Windows user and records the change in the audit log (never the password). The change takes effect when HemoIQ is restarted. Lab IT can also deploy the setting for every user of a workstation (see docs/SQL_SERVER.md).

If the shared database cannot be reached at start-up, HemoIQ says why and offers to work in the workstation's local SQLite database for that session only. Results saved there are not in the shared database.

## Copy SQLite Data to SQL Server

**Tools → Copy SQLite Data to SQL Server** is the one-time move to a shared database. Set the SQL Server database in Database Connection first (do not restart yet), then run the copy on the workstation whose SQLite database holds the laboratory's data. The SQL Server database must be new and empty.

The copy is one transaction: every table is copied with its ids, the row count of every table is compared with the SQLite file, and the audit log's hash chain is verified before the copy is kept. Any difference undoes the whole copy. The copy is recorded in both audit logs. The SQLite file is not changed. Then restart HemoIQ on each workstation with the shared database selected.

## Working together

- Saves from different workstations happen one after another, so the audit log never forks.
- **Confirm ID** checks that nobody changed the specimen since you opened it. If another workstation confirmed, cleared or re-analyzed it meanwhile, nothing is saved and HemoIQ shows what changed; review and confirm again.
- Saving panel typing checks that nobody changed the panel's cells since you started editing. If they did, nothing is saved; cancel, review the panel as it is now, and edit again.
- The same check protects every other edit: specimens, patients, panel details, reaction grades, rules, users and role permissions, and Preferences. If someone else saved first, HemoIQ says so, saves nothing and reloads what you were editing; nothing is ever silently overwritten.
- **Live refresh**: every 15 seconds (Preferences → **Live refresh (seconds)**, 0 = off) HemoIQ reads what other workstations changed, refreshes the open lists and, when the record you have open was changed, shows a yellow banner saying who changed what. Unsaved grades and panel typing are never reloaded under you.

## What stays local

- **Backups**: HemoIQ makes no scheduled backups of a SQL Server database; backups, log backups and restore tests are the database administrator's job. **Back Up Now** makes an extra copy-only backup on the server and verifies it (see *Security, backups and de-identified export*).
- **Audit key**: set **AuditKeyFile** in `database.json` on every workstation to the same key file on a share that HemoIQ users can read and the database administrator cannot. The first workstation creates it.
- **Archives**: **Purge Database** still writes the archive as a SQLite file, and **Open Archive** reads and restores it into the shared database.
- **Reporting views**: read-only views for Power BI or Excel (identifications, turnaround, antibody prevalence, audit summary) exist on both database types; see *docs/REPORTING_VIEWS.md*.
- **Training mode** always uses a separate local training workspace.

---

# Sign in (HemoIQ accounts)

By default HemoIQ uses your Windows login: whoever is signed in to Windows is the HemoIQ user. A laboratory whose bench PCs share one Windows logon can switch to **HemoIQ accounts**: then each person signs in to HemoIQ with their own HemoIQ login and password, and everything they do is recorded under that login.

## Turning HemoIQ accounts on

An Administrator opens **Preferences → Users & roles** and:

1. Sets a HemoIQ password for their own account (type it in **HemoIQ password** and choose **Set password**).
2. Sets a first password for every other user. Each person must choose a new password at their first sign-in, so the Administrator never knows the password in use.
3. Ticks **People sign in with HemoIQ accounts** and enters the reason. The change is audited and applies from the next start on every workstation of the database.

Roles and permissions are the same as with Windows logins.

## Signing in

At start-up HemoIQ asks for your login and password. Closing the window closes HemoIQ. **File → Switch User** signs you out and lets the next person sign in; unsaved grades are discarded after a warning. **File → Change Password** changes your own password.

Passwords must have at least 10 characters, must not contain the login and need at least four different characters. They are stored only as a salted PBKDF2-SHA256 hash (210,000 iterations); no password is ever stored, logged or written to the audit log.

## Failed sign-ins and lockout

A wrong password is recorded in the audit log as **sign_in_failed** (the login and the outcome only). After 5 failures in a row the account is locked for 15 minutes (**account_locked**). An Administrator can unlock it sooner with **Unlock** in Users & roles.

## Session lock and re-authentication

With HemoIQ accounts, unlocking a locked session and re-authenticating before **Confirm ID** or **Supervisor review** (when Preferences require it) ask for the HemoIQ password of the signed-in account instead of the Windows password. Each failure counts towards the lockout.

---

# Validation report, self-test and diagnostics

## Validation report (IQ/OQ evidence)

**Tools > Validation Report…** (or `HemoIQ.exe --validation-report <folder>`) writes a new folder of installation and operational qualification evidence for the laboratory's validation file:

- **summary.html**: the readable summary with a review and signature table. Print it to PDF for the file.
- **evidence.json**: every section, machine-readable.
- **installed-files.csv**: the size and SHA-256 of every file in the program folder.
- **self-test.txt**: the built-in self-test.

The report checks:

- the program files against the installed-files list the release build puts in the program folder (missing, changed or extra files are reported; a developer build has no list);
- the release manifest and its signature, when `release-manifest.json` lies beside the program or is given with `--manifest <file>`;
- the built-in self-test (below);
- the environment (Windows, .NET, workstation);
- the laboratory database's schema version. The database is opened read-only, only to read that number; nothing in it is changed.

A report that fails names the failing check. It is evidence for the laboratory's review, which decides whether the installation is acceptable.

## Self-test

`HemoIQ.exe --self-test [file]` runs the built-in self-test without opening a window and exits with code 0 when it passes and 1 when it fails (the release pipeline runs it on the installed program). The self-test works in a scratch database in memory, never the laboratory's: it checks the embedded reference data, the database schema and audit chain, antigen case sensitivity, the grade ladder, known-answer cases from the antibody study, and the whole antibody study (449 scenarios, including batch 10's cases for false-negative rule-outs, masked combinations, rouleaux, passive anti-D, daratumumab and phenotyped adsorption) against the release baseline (the study gate's per-scenario baseline, embedded in the program). `--skip-study` leaves the study out (faster).

## Diagnostics bundle

**Help > Create Diagnostics Bundle…** saves a zip for support: the application logs, the settings with passwords, keys and connection strings removed, the database connection with the user name and password removed, the software, Windows and .NET versions and the database schema version. It never contains the database or any patient record.

## Application log

The log is written to the `logs` folder of the HemoIQ data folder, one file a day (a new file after 5 MB), keeping the last 30 files. Log entries never name a patient, MRN, accession number, date of birth or comment. **Log level** in Preferences sets how much is written: **Information** (the default), **Debug** (more detail, for support), **Warning** or **Error**. It is a setting of this workstation and is not transferred with the laboratory's preferences.

---

# Import a molecular genotype report

**Tools → Import Molecular Genotype Report…** reads a genotyping report and stores it as the patient's structured genotype.

## The file

A CSV or TSV file with a header row and one row per sample and gene, in the style of common bead-array exports. HemoIQ recognizes these columns:

- **Sample ID** (or Sample, Specimen ID).
- **Gene** or **System** — the ISBT gene prefix (FY, JK, KEL, RHD, RHCE, GYPA, GYPB, DI, DO, CO, LU) or a system name such as Duffy or Kidd.
- **Allele 1** and **Allele 2**, or a **Genotype** column such as FY\*01/FY\*02N.01.
- **Predicted Phenotype** (optional) — the phenotype the report printed, for example Fy(a+b-).

## Steps

1. **Browse…** to the file. Problems in the file (missing columns, rows without a gene or allele) are listed and stop the import.
2. Enter or check the **Patient MRN** (filled in from the selected specimen) and choose the **Sample**. The patient must already have a record or a specimen with that MRN.
3. Review the preview. For each gene: the alleles, the phenotype HemoIQ predicts from the ISBT allele catalog, the phenotype the report printed, and a status:
   - **Unknown allele** — an allele not in the catalog. The gene is stored without a prediction.
   - **Conflict** — the prediction disagrees with the serologic phenotype recorded on the patient's newest specimen that has one, or with the phenotype printed in the report.
4. Tick **I confirm that this sample belongs to this patient**. HemoIQ says whether the sample id is the MRN; if it is not, check the requisition before confirming.
5. **Import** stores every gene in one step. Genes already stored for the patient are replaced; genes not in the report are kept. The import needs permission to record results and is written to the audit log (import_genotype) with the before and after alleles.

The analysis then reads the stored genotype together with the specimen's Genotype field. Predicted phenotypes are evidence for review, not a serologic type or a diagnosis.

## The ISBT allele catalog

Allele names and their predicted antigens are in the embedded data table isbt-allele-catalog.json, which names the ISBT table version and its source. It lists only long-established alleles. The table is checked when HemoIQ starts: an unknown antigen or an allele listed twice is an error in the log.

---

# Antigen-negative unit calculator

**Tools → Antigen-Negative Unit Calculator…**, or **Antigen-negative units…** above Final ID on the Suspected Antibodies tab (filled in with the Final ID), estimates how many donor units must be screened to find units negative for every antigen the antibodies recognize.

- **Antibodies** — for example anti-K; anti-E. Names are case-sensitive (anti-K is not anti-k).
- **Compatible units needed** — how many antigen-negative units are wanted (1 to 100).

For each donor population in the data table (White and Black donors) the result shows each antigen's antigen-negative frequency, their product (the expected share of compatible units), the expected number of units to screen (units needed ÷ share, rounded up), and the number of units that gives a 95% chance of finding enough.

Example: anti-K and anti-E. In White donors 91% are K− and 70% are E−, so about 64% of units are K− E−; about 4 units are screened to find 2.

What the figures do and do not mean:

- The product assumes the antigens are inherited independently. Antigens of the same blood group system (for example C and E, or Fya and Fyb) are inherited together, and the calculator says so; use a haplotype or phenotype frequency table for them.
- An antigen without a figure in the table is shown as **unknown**, and the combined frequency is then unknown. Nothing is guessed.
- When fewer than 1 in 100 donors are compatible, request the units from the blood supplier or a rare donor program.
- The frequencies come from the embedded table antigen-frequencies.json, which names its source. Local donor populations differ.

This is a planning estimate for the blood supplier request. It is not a crossmatch, does not select units, and is not a diagnosis.

---

# Demo data

**Tools → Load Demo Data** adds sample specimens, panels, and results so you can learn the screens. Existing data is not removed. The application asks you to confirm before it writes anything.

What the loader adds, when those records are not already present:

- 10 clinical specimens, accessions 2026-001 through 2026-010, on 5 shared panels.
- Enzyme (ficin) and absorption runs mixed into that workload.
- 11 DEMO- scenarios, including warehouse antigens with ficin and DTT runs.
- E2E- workups for warm allo, cold allo, warm and cold auto, mixed cold plus warm, combinations, exotic and HTLA patterns, a negative panel, and panreactivity with a negative autocontrol.

When it finishes, every tab refreshes. Open **Worklist** or **Specimens** and look for the 2026-, DEMO-, and E2E- accessions. You can enter grades, run analysis, and print reports against this data the same way you would for a real workup.

A DEMO- scenario that already has grades and has never been analyzed is analyzed when the application opens. The seeded grades and antigen typing stay as they are. Editing those grades afterward still marks the analysis stale.

Sample records are still stored in the same database as laboratory work. Delete individual DEMO- or 2026- specimens from the Specimens tab when you no longer want them, or exclude them by accession when you read Analytics.

**Help** for this action is this chapter. The menu item itself does not open a separate dialog before the confirmation prompt.

---

# Training mode

**Tools > Training Mode…** switches HemoIQ to a separate training workspace of known-answer cases for practice and competency assessment.

- The training workspace is its own database file in the `training` folder of the HemoIQ data folder, marked as a training database. It is created fresh from the cases built into HemoIQ each time training starts and deleted when training ends. The laboratory database is never shown in training, and a training file is never accepted as the laboratory database.
- Every training screen shows the purple banner **TRAINING MODE: not patient data**, and every training report starts with the same warning. Training specimens are numbered TRN-T01, TRN-T02 … with MRN TRAINING-….
- In training, Preferences, configuration import, opening an archive, purge, demo data and Training Mode itself are disabled. Training mode cannot start while unsaved grades are open on the Reactions tab, and unsaved training grades are discarded when training ends, so nothing typed in training is offered for recovery in the laboratory. Training identifications are never sent to the LIS (no HL7 message is written), and the training workspace is never backed up.

## A competency session

1. Choose the number of cases (the trainee is the signed-in Windows login) and **Start**.
2. In **Training cases…**, open a case. It opens on the Analysis tab with its reactions already entered. Work it up as usual and confirm the identification (**Confirm ID**).
3. Back in Training cases, choose **Score case**. Your confirmed antibodies and the antibodies your analysis ruled out are compared with the known answer:
   - **Correct**: exactly the expected antibodies, and none of them ruled out.
   - **Partially correct**: at least one expected antibody, but another missed, an extra one called, or an expected antibody ruled out.
   - **Missed**: no expected antibody identified.
   The feedback names what was found, missed, extra or wrongly ruled out, and explains the case. A case can be scored again.
4. When every case is scored, **Finish session…** records the result in the laboratory database: trainee login, date, case ids, counts, score (correct = 1, partial = ½) and the per-case verdicts. Nothing else from training is saved. The record is audited (`add_competency`).
5. **Leave training mode** (or close the window) deletes the workspace and returns to the laboratory database. A session that was not finished is lost.

## Competency results

**Tools > Competency Results…** (Supervisors and Administrators) lists the recorded sessions, newest first. Select one to see each case. **Export CSV…** saves the list for training records.

---

# Proficiency testing (CAP surveys)

**Tools > Proficiency Testing…** keeps the laboratory's proficiency-survey cases (for example a CAP J survey) and their grading, apart from patient work.

- Survey cases are stored in their own table. They are not specimens: they never appear on the Worklist, Specimens, Search or Analytics, are never sent to the LIS, and are not counted in turnaround or antibody statistics.
- Survey cases cannot be entered in training mode, and the menu item is disabled there.
- Every step is recorded in the audit log (`add_proficiency_case`, `edit_proficiency_case`, `record_proficiency_answer`, `record_proficiency_grade`). Entering cases and answers needs permission to record results; anyone can view them.

## Entering a survey case

1. **New case**. Enter the program (for example CAP J), the survey id, the survey specimen id, the date received and the technologist who worked it up. Program, survey and specimen together must be unique.
2. Choose the **Panel tested**. Its antigen typing is copied into the case, so later edits to the panel do not change the survey record.
3. Enter the grades for each cell (IS, 37, AHG and CC; the AC row too) in the grid, then **Save case**. Until the answer is recorded, the case can be edited and saved again.
4. **Show analysis** runs HemoIQ's analysis on the case in a scratch workspace and shows the evidence (suspected antibodies, whether each meets the lab's identification rule, and what is ruled out). It is evidence for the technologist, not the answer, and it is not saved.

## Answer and grade

1. **Record answer…** records the laboratory's answer (for example `anti-E, anti-K`, or `none`) and an optional comment. The answer can be recorded once, after the grades are entered; it cannot be changed afterwards.
2. When the provider's evaluation arrives, **Enter graded answer…** records the expected answer and the provider's grade (**Acceptable**, **Unacceptable** or **Not graded**). This can only be done after the laboratory's answer is recorded, and only once.
3. The comparison below the case shows whether the laboratory's answer agrees with the graded answer, antibody by antibody (antigen names are case-sensitive: anti-K is not anti-k). `none` and `negative` mean no antibody.

## Trend by technologist

The **Trend by technologist** tab counts each technologist's graded cases, how many were acceptable and how many agreed with the graded answer, for all time and per year, with the date of the last grade. **Export CSV…** saves the cases for the laboratory's proficiency-testing records.

---

# Keyboard shortcuts

Press **F1** anywhere in the application to open help for the section you are in. On the Analysis tab, F1 follows the inner tab that is selected, such as Explain or Suspected Antibodies.

## Every tab

- **Ctrl+S** saves the current tab. On Panels it saves the antigen grid. On Reactions it saves grades without analyzing. Other tabs report that there is nothing to save.
- **Ctrl+R** refreshes every tab.
- **Ctrl+N** creates a new item for the tab you are on: a specimen, a panel, or a rule. Other tabs report that there is nothing to create.
- **Alt+F4** exits. You are asked to confirm.
- **Ctrl+G** moves to the **Go to** box. Type or scan an accession number, a panel lot, or a patient MRN and press **Enter** to open it.
- A barcode scanned while no text box or grid has focus opens the same way, so you can scan a tube label from any screen. Scanning into a text box still fills that box.
- **Ctrl+K** opens the command palette (also **Edit > Command Palette…**). Type part of a name: every menu command, every tab ("Show the Analytics tab"), **New specimen**, **Import panel antigram**, every help topic, and your recent specimens are listed, best match first. Letters in order also match, so "prf" finds Preferences. Type an accession, panel lot or MRN to get a **Go to** entry that opens it, as the Go to box does. **Up** and **Down** choose, **Enter** runs, **Esc** closes. Commands you cannot use now, for example without the needed role, are greyed out and say why; they do not run. Ctrl+K does nothing while HemoIQ is locked.

## Worklist

- **Enter** opens the selected row.
- Click a count card to filter to that category. Click it again to show all.

## Reports

- **Ctrl+P** prints the current report.

## Analytics

Use **From** and **To**, or the **30 days**, **90 days**, **12 months**, and **All time** buttons, to set the confirmation range.

## Reaction entry

- **0–4** writes the grade 0, 1+, 2+, 3+, or 4+.
- **W** writes w+. **M** writes MF. **H** writes hemolysis. **N** writes NT.
- **Enter** moves to the next phase, then to the next cell.
- **Ctrl+S** saves grades without analyzing.
- With **Keyboard grading** on, type whole grades (`0`, `w`, `1+` … `4+`, `MF`, `H`, `NT`); each moves to the next cell. **Backspace** goes back one cell. See **Reactions**.

## Grids and layout

- **Ctrl+mouse wheel**, **Ctrl+Plus** and **Ctrl+Minus** zoom the grid under the pointer or with focus (75 % to 200 %); **Ctrl+0** returns it to 100 %.
- Column widths and order, splitter positions, the tab you were on, grid zoom and the window's size and position are remembered for your Windows login. **Tools > Reset Layout** puts them all back to the defaults.

## Panel antigen grid

- Press **Edit** to enter antigen edit mode.
- Click a cell, or press **Enter** or **Space**, to cycle NT, +, ++, and −. Antigens without an antithetical pair skip ++.
- Green means the antigen is present (+ or ++). Light gray means it is absent (−).
- **Save** or **Cancel** leaves edit mode. Ctrl+S saves.

## Keyboard only and screen readers

- **Alt** or **F10** moves to the menu bar. Every menu item has an underlined letter, for example **Alt+T, P** for Tools > Preferences.
- **Tab** and **Shift+Tab** move between controls. **Ctrl+Tab** moves between tabs when a tab has focus. Ctrl+K and "Show the … tab" reach any tab.
- **Enter** opens the selected row in any list or grid that opens on a double-click: Specimens, Home, Analysis suspected antibodies, Analytics, Search, Select panel and Training cases.
- **Shift+F10** or the **Menu** key opens a context menu, such as the Reactions grid menu.
- Screen readers (Narrator, NVDA, JAWS) read each field by its label and each grid by what it lists. Changes to the status bar, the alert button and the busy indicator are read out without moving focus.
- HemoIQ follows the Windows **Text size** setting and Windows high contrast. See **Preferences > Theme and language**.
