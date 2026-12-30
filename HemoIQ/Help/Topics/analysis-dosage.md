# Dosage

Dosage compares reaction strength on homozygous cells with reaction strength on heterozygous cells for suspected antibodies.

A row appears for a suspected antibody to an antigen with an antithetical partner when either of these holds:

- **Grade trend.** In some phase (IS/RT, 37 °C or AHG), homozygous cells react more strongly than heterozygous ones by a one-sided Mann–Whitney test at p ≤ 0.05, nonreactive cells counted as 0, with at least two cells of each kind.
- **Dosage signature.** Every reactive antigen-positive cell is homozygous and every nonreactive one heterozygous, with at least two reactive homozygous cells: "Pattern consistent with a dosage-dependent anti-Jka. Heterozygous cells are nonreactive, as expected."

Neither is read when another antigen explains the same split: one antigen carried by every reactive antigen-positive cell and by none of the nonreactive ones (for example M on the reactive Jk(b+) cells of an anti-M), or antigens of antibodies not ruled out that together cover the reactive cells.

Untreated runs and ficin or papain runs are compared apart (enzymes enhance Rh and Kidd antigens, so heterozygous cells may react there and not untreated); the untreated reading is shown when both qualify. Each donor counts once. The grid is empty when no suspected antibody shows either. A workup where nothing is suspected, including a nonreactive panel used for rule-out, has no dosage rows.

**What the dosage evidence changes.** It is read for every dosage antigen before scoring:

- Where the signature holds, heterozygous nonreactive cells stop counting against the antibody in the score, the multiple-antibody solver and the likelihood.
- When at least two homozygous cells react and none is nonreactive, the antibody gets its own heterozygous false-negative rate from this panel: (nonreactive heterozygous + 4 × the lab's rate) / (heterozygous + 4). It can rise above the lab's rate only with the trend or the signature, and never above 80 percent. The likelihood columns, the solver and rule-out reconsideration use it; the suggestion text gives it.

The note at the top of the tab describes the comparison. The grid columns are:

- **Antibody** and **Antigen**.
- **Homo avg** and **Het avg** — average reaction strength on homozygous and heterozygous cells.
- **Homo n** and **Het n** — how many cells of each kind were included.
- **Severity** — how large the difference is.

A higher average on homozygous cells is the pattern expected when an antibody shows dosage. Small counts mean the average is based on very few cells, so read **Homo n** and **Het n** before you lean on the averages.

Dosage on this tab is evidence about reaction strength. The **Show dosage** checkbox on Reactions only changes how the antigram is drawn. Neither one changes the rule-out count. Zygosity still follows the Rules tab and the default rule-out setting.
