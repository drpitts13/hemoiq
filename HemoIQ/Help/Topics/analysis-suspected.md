# Suspected Antibodies

This tab lists antibodies whose combined score meets the threshold from Preferences, and it is where a qualified professional records the final identification.

## The score grid

- **Antibody**, **Score**, **Fisher p-value**, and **Pattern Score** describe the statistical support.
- **Ag+ reactive** is the number of antigen-positive cells that reacted.
- **Ag- nonreactive** is the number of antigen-negative cells that did not react.
- **ID rule** shows whether the row meets the identification cell rule from Preferences. The usual standard is 3 antigen-positive reactive cells and 3 antigen-negative nonreactive cells.

- **Separation** appears when two or more rows meet the ID rule. It counts reactive cells that carry this antigen and are negative for every other called antigen, against the number set in Preferences (**Multiple-Ab separation**), for example **2 / 1**. A cell with an untested (NT) partner antigen does not count. **Exempt (history)** means the antibody is known from this patient's history, either in the specimen's previous antibodies or from a confirmed identification on another specimen with the same MRN. **Exempt (rule)** means a rule on the Rules tab exempts it. A count that falls short is shown in bold amber, and Suggestions says which phenotype to test next.

Green rows meet that rule. Yellow rows do not. Double-click a row to add it to **Final ID**. A green row is a candidate that meets the cell rule. A yellow row can still be added, and the tooltip says that it does not yet meet the rule. Below that, the tooltip shows **Why**: the same text as the antibody's entry on **Explain**, so you can review the evidence without changing tabs. It is evidence for review, not a diagnosis.

## Supporting and conflicting cells

**Supporting cells** are antigen-positive cells that reacted, with the panel, run, cell number, phase grades, and the check cell.

**Conflicting cells (Ag− but reactive)** are cells that lack the antigen and still reacted. The same grades are shown, including the check cell. Conflicts mean another antibody, a typing discrepancy, or a reaction that the single specificity does not explain. Resolve them before you confirm.

## Final ID

- **Final ID** is the confirmed text, for example anti-E; anti-K. Separate specificities with a semicolon. Green rows are pre-filled when they meet the ID rule.
- **Add selected** appends the highlighted row.
- **Comment** is an optional note stored with the confirmation.
- **Initials** identifies who confirmed the ID. Preferences can pre-fill this, and a successful confirmation updates the default initials.
- **Confirm ID** locks the identification onto the specimen. If the specimen was never analyzed, or the analysis is out of date (the orange warning), HemoIQ says why and asks whether to confirm anyway, with **No** as the default. If the latest analysis left testing open (for example clinically significant antibodies not yet ruled out, an ID-rule shortfall or recommended selected cells), HemoIQ lists the open items and asks whether to confirm anyway, with **No** as the default. When Final ID lists two or more antibodies and one falls short of the separation criterion, HemoIQ lists the shortfall and asks whether to confirm anyway. It does not block confirmation.
  - Each warning you confirm past is recorded with the confirmation in the audit log. It is shown on the Timeline ("WARNINGS OVERRIDDEN"), on the identification worksheet ("Warning overridden at confirmation"), and in the Worklist's supervisor-review item, so the reviewer sees exactly what was overridden.
  - Clearing the identification removes the overrides from the current record. The audit log keeps them. Reports, Analytics, and the Worklist then treat the specimen as confirmed.
- **Clear** removes a confirmed ID. You must enter a reason. The reason is written to the audit log.

Confirm only after you agree with the evidence. The software does not confirm an identification for you.

## Supporting likelihood ratio and rule status

Three more columns sit beside the Fisher score. They are supporting evidence and change nothing that is suspected or ruled out.

- **LR (supporting)** is a likelihood ratio: how much more likely the reactions are if the antibody is present than if they are unrelated to the antigen. With the antibody present, an antigen-positive cell is expected to react except for a small false-negative rate (higher for a heterozygous cell of a dosage antigen) and an antigen-negative cell is expected not to react except for a small false-positive rate. Without it, every cell reacts at the panel's overall reactive rate. The rates are set in Preferences (**Likelihood errors**). Each counted reaction is treated as independent, which overstates the evidence when the same cell is tested in several runs.
- **Posterior (model)** combines the likelihood ratio with a prior: the approximate share of that specificity among identified alloantibodies, from the embedded table antibody-priors.json, which names its sources. Specificities not in the table get a small default prior. The tooltip shows the counts, the error rates and the prior.
- **Rule status** states the identification rule in words: **Meets 3 + 3**; **Meets lab rule 2 + 2 with 2 + 3 cells; 3 + 3 not met (…)** when Preferences uses a smaller rule; or **Not met (3 + 3): needs 1 more antigen-negative nonreactive cell**, including antigen-positive cells that should have reacted and did not. It always agrees with the green or yellow row colour.

The same sentences appear in the candidate's explanation on the Explain tab. A model-based probability is not a diagnosis.
