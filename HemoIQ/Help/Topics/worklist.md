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
