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
