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
