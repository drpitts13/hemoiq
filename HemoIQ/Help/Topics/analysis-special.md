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
