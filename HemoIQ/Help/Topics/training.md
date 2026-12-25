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
