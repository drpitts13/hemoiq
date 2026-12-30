# Suspected Antibodies

This tab lists antibodies whose combined score meets the threshold from Preferences, and it is where a qualified professional records the final identification.

## The score grid

- **Antibody**, **Score**, **Fisher p-value**, and **Pattern Score** describe the statistical support.
- **Ag+ reactive** is the number of antigen-positive cells that reacted.
- **Ag- nonreactive** is the number of antigen-negative cells that did not react.
- **ID rule** shows whether the row meets the identification cell rule from Preferences. The usual standard is 3 antigen-positive reactive cells and 3 antigen-negative nonreactive cells.
- **Tier** says how far the evidence goes. Nothing on this tab is ever marked confirmed: only **Confirm ID** confirms.
  - **Meets rule, not confirmed**: the row meets the ID rule.
  - **Probable, needs selected cells**: the evidence points to this antibody but the rule is not met yet. Examples: one reactive cell carrying a low-incidence antigen (Kpa, Jsa, Lua, Cw, V, Wra and others) with no nonreactive antigen-positive cell, or a high-incidence antigen the patient types negative for while every cell reacts.
  - **Possible, not excluded**: the antibody is not ruled out but the evidence is weaker.
  The tooltip gives the reason, and why the row is ranked where it is (for example ranked below the antibodies the multiple-antibody solver chose).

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

- **LR (supporting)** is a likelihood ratio: how much more likely the reactions are if the antibody is present than if they are unrelated to the antigen. With the antibody present, an antigen-positive cell is expected to react except for a small false-negative rate (higher for a heterozygous cell of a dosage antigen) and an antigen-negative cell is expected not to react except for a small false-positive rate. Without it, every cell reacts at the panel's overall reactive rate. The rates are set in Preferences (**Likelihood errors**). The same donor cell tested in several runs counts once. In a weak batch (see Ruled Out) the heterozygous false-negative rate is raised to the weak-batch figure in Preferences.
- **Posterior (model)** combines the likelihood ratio with a prior: the approximate share of that specificity among identified alloantibodies, from the embedded table antibody-priors.json, which names its sources, or from **Antibody priors** in Preferences when the lab has set one. Specificities not in the table get a small default prior. The multiple-antibody solver uses the same priors (common, less common, rare). The tooltip shows the counts, the error rates and the prior.
- **Rule status** states the identification rule in words: **Meets 3 + 3**; **Meets the 2 + 2 rule with 2 + 3 cells; 3 + 3 not met (…)** when the rule in force (Preferences, or this analysis's override) is smaller; or **Not met (3 + 3): needs 1 more antigen-negative nonreactive cell**, including antigen-positive cells that should have reacted and did not. It always agrees with the green or yellow row colour.

The same sentences appear in the candidate's explanation on the Explain tab. A model-based probability is not a diagnosis.

## How the score is built

- **Fisher term.** The one-sided Fisher exact p of the antigen against the reactions is turned into a term: 1 − p below p = 0.5, then falling in a straight line from 0.5 to 0 at p = 0.6. There is no jump at p = 0.5.
- **Pattern term.** The share of reactive cells that carry the antigen. Reactive antigen-negative cells that carry the antigen of another suspected antibody are left out: they are that antibody's reactions, not evidence against this one. This applies only when the antibody has at least one reactive antigen-positive cell that no other suspect explains. The score is the mean of the two terms.
- **Same donor once.** A donor cell tested in several runs or panels counts once in the 2 × 2 table and in the likelihood.
- **Patient phenotype.** When the patient's own typing is usable (the transfusion and transplant checks do not set it aside), a patient negative for the antigen adds a little support ("Consistent with the patient phenotype"). A patient positive for the antigen marks the score down by up to 0.25, never below the threshold, and the tooltip says what that suggests: an autoantibody (especially with a reactive autocontrol), a variant (partial D; partial C, c or e; Fy GATA) or a typing error. The antibody is not excluded. A variant typing (for example weak D) changes nothing. This also separates high-incidence antibodies that tie on the cells (anti-k, Kpb, Lub, Jsb) when the patient is typed.
- When the antibody is also scored on the cells the leading antibody leaves unexplained (the second pass), the higher of the two scores is used and the tooltip says so.

## Identification rule method

**Identification rule method** in Preferences chooses how **ID rule** is decided (the Analysis tab can override N, the method or both for one analysis; see Analysis):

- **Cell count (N+N)** (stored as 3+3): the cell counts from **ID cell rule**, where the lab sets N from 1 to 3.
- **Fisher**: one-sided Fisher exact p ≤ 0.05 on distinct donor cells, with at least 2 reactive antigen-positive cells and 1 nonreactive antigen-negative cell (AABB; Kanter). For example, 2 reactive K+ cells with 9 nonreactive K− cells give p ≈ 0.018. **Rule status** then reads "Meets Fisher p ≤ 0.05 (p = 0.018)".
- **Either** (default): whichever is met. On the validation study it made 10 more of 416 cases meet the rule correctly than 3+3 and none worse, mostly anti-K, anti-Cw and others with only two antigen-positive cells on the panel. Two antigen-positive cells then suffice where the p-value allows it, so choose it as a laboratory policy.

A conflicting cell stops the rule in every method. The rule actually used (the lab's, or this analysis's override) is recorded with the analysis and in the rule trace.

## Multiple antibodies, compound Rh antigens and workups

- **Multiple-antibody solver.** HemoIQ searches for the smallest set of antibodies (up to four) that explains every reactive cell without reacting with a nonreactive cell that carries the antigen on both chromosomes. It also uses the strength of each reaction and the phase it appears in: a cell that reacts more strongly than one antibody alone predicts points to a second antibody (for example R2R2 cells reacting 3+ with anti-c 2+ show an anti-E). An antibody the set needs is added to the list, and antibodies the set does not need are ranked below it. Nothing is ruled out by the solver. Suggestions gives the set, the cells it explains, the strength evidence and up to three alternative sets of similar cost. With a reactive autocontrol it reads the runs whose autocontrol is nonreactive (adsorbed or DTT-treated) or only the reactions above the autocontrol's grade. A possibly masked antibody, an antibody explained by a set member (with the haplotype when the antigens travel together, for example "anti-f explained by anti-c") and a ruled-out antibody the set would need are described under Combinations. When such a set explains a panel in which every cell reacts, the case is no longer called panreactive or high-prevalence (Special reactions says so).
- **Compound Rh antigens** (f, Ce, rhi, cE, CE, G) are ranked below the single antigen they are built from (for example anti-f below anti-c or anti-e) whenever that antigen explains every reactive cell. They are not excluded: a reactive cell positive for the compound antigen and negative for the single antigen would show the compound antibody is real.
- **Cells still needed for the identification rule.** For each candidate short of the ID rule, Suggestions says how many more antigen-positive and antigen-negative cells are needed and names untested cells from the active panels and in-stock vials from the selected-cell inventory, preferring cells that are negative for the other candidates and homozygous for dosage antigens. When the solver's set has more than one antibody, antigen-negative cells that react because of another member are not counted against the lab's N + N or Fisher rule; the tooltip gives the cells still needed, which also lack the other members' antigens.
- **Not separately demonstrated.** An antibody whose every reactive antigen-positive cell is explained by other antibodies, and whose own antigen-positive cells (without their antigens) were tested and did not react, shows **ID rule: Not separately demonstrated** and does not meet the rule, even when the cell counts would. It is not ruled out; the tooltip names the explaining antibodies and the cells still needed. See Combinations.
- **High-prevalence workup.** When every cell reacts in a uniform way and the autocontrol is negative, Suggestions lists the high-incidence antigens on the panels to consider and the next steps: phenotype the patient's cells, test rare antigen-negative cells, DTT, enzyme and neutralization studies, ask about daratumumab (anti-CD38) therapy, and refer to a reference laboratory. If the patient types negative for one of these antigens, that antibody is named as probable.
- **Low-incidence antigens.** A single reactive cell carrying a low-incidence antigen is reported as probable, with a recommendation to test more cells positive for that antigen.
- **Cold reactivity removed by prewarming.** When a prewarmed run removes the room-temperature reactivity of the untreated run, the Cold pattern is reported.

These are evidence for review, not a diagnosis.

## Preponderance of evidence

**Evidence (grades)** is a second likelihood ratio, computed for every candidate antibody, ruled-out ones included. It is the "preponderance of evidence" figure: how much more likely all the reactions are with the antibody than without it. Hover it for the counts and the rates used. Unlike **LR (supporting)** it reads grades:

- A reaction is **strong** when its grade is at least the median grade of the reactive cells, otherwise **weak**. For an antigen with dosage, a homozygous cell is a little more likely to react strongly and a heterozygous cell a little more likely to react weakly, so a w+ on a heterozygous cell fits a dosage antibody better than a 3+ does. For other antigens the grades are neutral.
- **Dosage.** When this panel's dosage evidence gives the antibody its own heterozygous false-negative rate (see Dosage), that rate is used. Where the dosage signature holds, heterozygous nonreactive cells do not count against the antibody.
- **Enzymes.** A cell nonreactive untreated but reactive after ficin or papain (the same cell or the same donor) is read as reactive, for antigens the enzyme enhances (Rh, Kidd, Lewis, P1, I). An enzyme-treated cell of such an antigen is read at full weight, with half the usual false-negative rate.
- **Same donor once**, as everywhere else.
- **Weak batch.** When the panel's reactions are weak overall, every antigen-positive cell, homozygous ones included, is read with the weak-batch false-negative rate (**Weak batch het. false-negative** in Preferences), because a double-dose cell can also read just negative.
- **Reading errors.** A heterozygous cell is never read as less likely to miss than a full-expression cell: the lab's false-negative rate also covers a reading or clerical error.
- **Method mismatch.** When an antibody reacts only by PEG, gel or solid phase in this specimen, its antigen-positive cells read only by tube AHG count as low-sensitivity evidence (50 percent false-negative): a nonreactive tube cell is weak evidence against it, not firm evidence.

**How it may change the list.** The figure ranks nothing on its own. It is used by rule-out reconsideration (see Ruled Out): a ruled-out antibody the evidence strongly favours comes back to this list, marked **Ruled out; evidence suggests false-negative rule-out**, never meeting the ID rule on this alone. It is ranked by its evidence: above suspects that have conflicting cells, that the solver explains by other antibodies, or whose own evidence is weaker (they move just below it, and their rank note says why), and below every other suspect, always below one that meets the ID rule with no conflicting cell. **LR (supporting)** for suspected antibodies also uses the panel's dosage rate for the antibody when there is one. Evidence for review, not a diagnosis.

**The dosage signature in the score.** When every reactive antigen-positive cell is homozygous and every nonreactive one heterozygous (for example anti-Jka reacting only with Jk(a+b−) cells), the heterozygous nonreactive cells are left out of the Fisher table, so they no longer count against the antibody. The ID rule cell counts are unchanged.

