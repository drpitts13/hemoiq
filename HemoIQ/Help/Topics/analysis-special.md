# Special Panels

Special Panels collects the evidence that comes from treated cells and adsorbed serum. Create those runs with **+ Run** on the Reactions tab.

When the workup has only an untreated run, the comparison note is blank and the grids below are empty. There is no enzyme, DTT, or adsorption run to compare. That empty screen is the expected result, not a missing analysis.

## Treatment comparison

Enzyme and DTT runs are compared only with an untreated run on the same panel. The note under the heading names a run that was not compared, a comparison with fewer than three paired cells, or a comparison that fit no pattern. Scores in that note are evidence, not a diagnosis.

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
