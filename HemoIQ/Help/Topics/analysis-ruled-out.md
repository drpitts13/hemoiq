# Ruled Out

This tab shows the rule-out count for each antibody and the cells that produced it.

## The count grid

- **Antibody** is the specificity.
- **Count** is how many qualifying cells ruled it out.
- **Needed** is the minimum required. That number comes from a rule on the Rules tab when one exists for the antibody, and otherwise from **Default rule-outs** in Preferences.
- **Status** says whether the needed count was met.
- **Explanation** states why the row passed or failed, including zygosity limits. When a counted cell's check cell is 0, the sentence names that cell and says the check cell did not react. A counted cell at CC 2+ is listed without that phrase.

Green rows met the required count. Yellow rows did not. Hover a row to read the same explanation, followed by **Why**: the antibody's text from **Explain**.

## Cells that counted

Select a row. The lower grid lists the cells that counted toward that rule-out, with the panel, the run, and the grades. The check-cell grade sits beside AHG, so a rule-out cell shows whether the antiglobulin phase was controlled. When AHG is 0 and the check cell did not react, that CC cell is pink and the tooltip says check cells should react when AHG is 0. A reacting check cell, such as 2+, stays ordinary text. A cell counts when it is antigen-positive, nonreactive in the phases that count, and allowed by the zygosity rule. Homozygous cells are the usual standard. **Heterozygous OK** on a custom rule allows a heterozygous cell to count for that antibody.

**Cells not counted for dosage.** For antigens with an antithetical partner (for example Jka/Jkb), a nonreactive cell counts only when it is homozygous, unless heterozygous cells are allowed. A cell is treated as heterozygous when the partner is typed +, and as of **unknown zygosity** when the partner is not typed. It never counts as homozygous. These cells are now named rather than silently skipped:
- When no cell counts, the antibody still gets a row. Its explanation reads, for example, "Anti-Jka cannot currently be ruled out because the only nonreactive Jka-positive cells are heterozygous (cells 1, 2), and heterozygous cells are not allowed for this antibody (dosage)", and says what to test next.
- When some cells count but not enough, the explanation adds "Not counted for dosage:" with the heterozygous and unknown-zygosity cells.
- The same sentences appear in the analysis suggestions.
- On the grid, a row with no counted cell has the status **Blocked by dosage**. Selecting any row lists all its nonreactive antigen-positive cells: first the counted ones (**Counted: Yes**), then those left out (**No (dosage)**). The Zygosity column says Homozygous, Heterozygous, or Unknown (for example "Unknown (Jkb not typed)").
- **Explain** lists the same cells, each marked "not counted: heterozygous" or "not counted: zygosity unknown", and gives such an antibody the status **Not ruled out (dosage)**.
- **Selected Cells** recommends untested inventory cells that are homozygous for that antigen, for example "It is homozygous Jka+ Jkb- and, if nonreactive, would count toward ruling out anti-Jka (0 of 1 so far)". Cells carrying the antigen of a suspected antibody are skipped, because they are expected to react.

Antigen-positive cells that reacted do not rule the antibody out. w+, mixed field, and hemolysis are reactive, so they do not count as rule-outs. Cells whose antigen was destroyed by ficin, papain, or DTT are listed on **Special Panels** as gated rule-outs instead of counting here.

The specimen detail pane on the Specimens tab repeats the ruled-out list as a summary. This tab is the one that shows the cells behind each count.

## Rule-out strength and cell quality

**Strength** grades each row: **Excluded**, **Probably excluded** or **Not excluded**. It never changes whether the antibody is ruled out; it says how much the rule-out rests on.

- **Excluded**: at least **Cells for Excluded** (Preferences, default 2, never fewer than the rule-out count) good-quality donor cells with full expression ruled it out. Full expression means homozygous for a dosage antigen, or any positive cell for an antigen without dosage.
- **Probably excluded**: the rule-out count is met, but only on heterozygous cells, on cells of a variable-expression antigen (P1, Xga, Lea, Leb), on reduced-quality cells, or on too few good cells. The explanation adds "Probably excluded only: …" with the reason, and Suggestions lists clinically significant antibodies excluded only this way.
- **Not excluded**: the rule-out count is not met.

Each rule-out cell also has a **quality**:

- **Reduced**: AHG 0 with a check cell of 0 (the negative is not controlled; repeat the test); the panel lot had expired on the day of the run; the antibody reacts only by an enhanced method (PEG, gel or solid phase) and this cell was read only by tube AHG; or the antibody reacts only cold and this cell was not tested at IS or RT. A reduced cell still counts toward the rule-out count, but not toward **Excluded**. The lower grid shows it as **Counted: Yes (reduced: …)** with the reason.
- **Good**: none of the above.

**The same donor counts once.** A cell tested in several runs (untreated and enzyme, for example), or the same donor in two panels of the same lot or with the same donor id, is one rule-out cell. The Count column, the homozygous and heterozygous counts and the scores count donors, not reactions; the lower grid still lists every reaction.

**Zygosity from the Rh phenotype.** When a cell's partner antigen is not typed, the cell's Rh phenotype (for example R1R1 or R2r) settles the zygosity of C, c, E and e. A value of ++ is homozygous when the partner is not typed. A typed partner always wins.

**Weak batch.** When every reactive cell is w+ to 1+ (at least 3 reactive cells; or always, with **Weak batch** set to On), heterozygous cells of dosage antigens are not counted as rule-outs even where a rule allows them, because a weak antibody may miss them. The explanation and the report say so. **Weak batch: Off** turns the check off.
