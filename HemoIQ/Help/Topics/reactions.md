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
