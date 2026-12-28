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
