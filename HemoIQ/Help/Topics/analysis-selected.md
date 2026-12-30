# Selected Cells

Selected Cells lists unused panel cells ranked by how well they separate the antibodies that are still candidates.

The note on the tab says these are testing suggestions, not identifications. The grid columns are:

- **Panel**, **Lot**, and **Cell** — where to find the cell.
- **Profile** — the antigen pattern that makes the cell useful.
- **Score** — how much the cell would discriminate among the remaining candidates.
- **Why this cell** — the short reason, such as which antibody it could rule out or support.

When two or more antibodies are called together and one falls short of the multiple-antibody separation criterion (see **Separation** on Suspected Antibodies), cells with the missing phenotype rank first. For anti-E with anti-K, a K+ E- cell would rank first if anti-K falls short. **Why this cell** says the cell would count toward the criterion if the serum reacts with it, and Suggestions names these cells. A rule on the Rules tab that exempts a partner antigen removes that antigen from the phenotype needed.

Two more kinds of cell are ranked (round 3):

- **A doubtful rule-out.** When an antibody is ruled out only as *probably excluded* (on heterozygous or variable-expression cells, on a cell of reduced quality, or with a check cell that did not react), or the analysis says evidence suggests a false-negative rule-out, a cell with full expression of the antigen (homozygous, for example Jka+ Jkb-) that lacks the suspected antibodies' antigens ranks high. **Why this cell** says that nonreactive it would confirm the rule-out and reactive it would overturn it, and why the rule-out is doubtful. For an antigen that enzymes enhance (Rh, Kidd, P1) it adds that the cell tested enzyme-treated would also enhance the antibody.
- **A masked or not separately demonstrated antibody.** A cell that carries the antibody's antigen and none of the antigens hiding it, for example E+ c- for an anti-E beside anti-c, ranks high: reactive, it would show the antibody apart from the other; nonreactive, it argues against it.

Use the list to choose the next cells to test. Enter the new grades on **Reactions**, then **Run Analysis** again. The suggestions box at the top of Analysis repeats the highest-priority next steps when the engine has them.

**In stock: selected-cell inventory**, below the grid, lists cells from the Panels tab's selected-cell inventory that are active, in date and have vials left, and that would help the same way. They are scored exactly like panel cells, and the row shows the vials on hand, the storage location and the expiry. Used-up and expired cells are never listed. Record a vial taken on the Panels tab with **Use 1 vial**.

A suggestion does not add a grade and does not change the final ID. If you test the cell, the new grades become part of the evidence on the next analysis.
