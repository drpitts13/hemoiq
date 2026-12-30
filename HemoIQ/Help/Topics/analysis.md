# Analysis

Analysis computes rule-outs, scores, and pattern statistics from the grades and the antigram. The results are analytical evidence for a qualified professional. They are not a diagnosis, and the application does not release blood.

## Top of the tab

- **Find** filters specimens by accession, type, phenotype, previous antibodies, notes, or final ID.
- **Specimen** selects the accession to review. Selecting a specimen updates the status line to name that accession.
- An orange **Analysis is stale** warning says why the results shown are out of date. Either grades were saved after the last run, or analysis rules or clinical Preferences changed after it, or the identification rule for this analysis was set or cleared after it (for investigations without a confirmed identification). Click **Run Analysis** again before you rely on the tabs. The status strip on Specimens, the Worklist and the Pending Work report all use this same rule.
- **Enter Reactions** jumps to the Reactions tab for this specimen.
- **Clinical Report** opens the clinical identification report.
- **Run Analysis** recalculates every inner tab.
- **Help** opens help for the inner tab you are viewing, or this overview if no inner topic is available.

## Identification rule for this analysis

The line under the toolbar states the identification rule the shown analysis used, for example **Identification rule: 3 + 3 or Fisher p ≤ 0.05 (lab default)**. The lab-wide rule (N + N, the method, or both) is set in Preferences and is the default for every analysis.

For one specimen you can use a different rule, for example **1 + 1** when only one antigen-negative cell of a rare type can be tested:

1. Open **Change the identification rule for this analysis**.
2. Choose **Cells (N + N)** (1 + 1, 2 + 2 or 3 + 3), the **Method** (Cell count, Fisher or Either), or both. **Lab default** keeps the lab's value for that part.
3. Enter a **Reason** and click **Use for this analysis**. Then click **Run Analysis**.

The rule is saved with the specimen and used every time it is reopened or analysed again, by the report too. It never changes Preferences. While an override is saved the line turns orange and reads, for example, **Identification rule for this analysis: 1 + 1, overridden by tech on 2026-12-30 10:15: reason. Lab default: 3 + 3 or Fisher p ≤ 0.05.** The same line is printed on the clinical report, the rule appears in the Summary's rule configuration, and the stored analysis records it with who set it, when and why. Results say which rule was met ("Meets 1 + 1").

Setting, changing or clearing the rule needs permission to record results and a reason. Each is written to the audit log (set_identification_rule_override, clear_identification_rule_override) and marks the analysis out of date until **Run Analysis** runs again. **Return to lab default** removes the override. A confirmed identification (or a cancelled investigation) is locked: clear the confirmation with a reason first, as for any other change, and confirm again after re-analysis.

When the engine has testing suggestions, they appear in the yellow **Suggestions** box under the toolbar. Read them as next steps, such as cells still worth testing. The box is ordered by priority. Warnings and REVIEW items come first, then important next steps, then informational notes.

The box shows the first three suggestions and stays short, so the tabs below remain visible. It scrolls if those three run long. **Show all N (+M more)** at its top right expands it to the full list, still in a scrolling box of limited height. **Show fewer** collapses it again. Each new analysis starts collapsed. The Analysis Results report and the clinical report print every suggestion.

## Inner tabs

- **Explain** lists every candidate with the evidence behind it.
- **Suspected Antibodies** shows scores and is where you enter and confirm the final ID.
- **Ruled Out** shows which antibodies met the rule-out count and which cells counted.
- **Pattern Matches**, **Combinations**, and **Dosage** are additional views of the same run.
- **Special Panels** covers enzyme and DTT rule-out gates, treatment inferences, and adsorption comparison.
- **Patient Typing** lines the candidates up against phenotype, genotype, and history.
- **Selected Cells** suggests unused panel cells that would separate the remaining candidates, and in-stock cells from the selected-cell inventory.
- **Heat map** shows every cell in every run against every typed antigen, marking the cells used to rule out (✕), consistent with (✓) or conflicting with (!) a suspected antibody, and those that cannot be evaluated (–).
- **Summary** is a single text review of the run.

Press **F1** on this tab to open the chapter for the inner tab that is selected. Confirm an identification only from **Suspected Antibodies**, and only after you have reviewed the evidence.
