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
