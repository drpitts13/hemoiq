# Special Panels

Special Panels collects the evidence that comes from treated cells and adsorbed serum. Create those runs with **+ Run** on the Reactions tab.

When the workup has only an untreated run, the comparison note is blank and the grids below are empty. There is no enzyme, DTT, or adsorption run to compare. That empty screen is the expected result, not a missing analysis.

## Treatment comparison

Enzyme and DTT runs are compared only with an untreated run on the same panel. The note under the heading names a run that was not compared, a comparison with fewer than three paired cells, or a comparison that fit no pattern. Scores in that note are evidence, not a diagnosis.

## Gated rule-outs

These rule-outs were suppressed because the antigen is destroyed by the cell treatment on that run. A ficin-treated or papain-treated panel cannot rule out an antibody to an enzyme-destroyed antigen. A DTT-treated panel cannot rule out an antibody to a DTT-destroyed antigen, including Kell-system antigens that DTT denatures. Lewis antigens (Lea, Leb) are not destroyed by ficin or papain; anti-Lea and anti-Leb usually react more strongly with enzyme-treated cells, so those cells can rule them out and a pattern that disappears on enzyme-treated cells does not point to Lewis. Indian antigens (Inb) are destroyed by ficin, papain and DTT, so none of those panels can rule out anti-Inb.

A rule-out is also withheld when the lab does not let cells carrying a called dosing antibody's antigen rule out others (Preferences). For example, with anti-M called, a nonreactive M+N+ cell does not rule out anti-K. The **Treatment** column then reads, for example, *anti-M called (dosage)*, and the reason lists the cells.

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
