# HemoIQ: antibody identification improvements, round 3

Written 2026-12-30. These are proposals aimed at hard identifications: hidden combinations, antibodies ruled out on false-negative or dosage-weak cells, and reactions distorted by interference.

**Where things stand.** The study scores 309 / 416 correct, 86 partial and 21 missed.

- **The engine decides in one direction only.** Rule-outs are fixed early, at stage 3, and nothing later can undo them. The dosage, phase, likelihood, pattern and treatment stages after that only add notes.
- **One narrow gate can keep a ruled-out antibody as suspected.** It is in `CandidateScoringStage` and needs all four of: combined > 0.95, no reactive antigen-negative cells, at most 2 rule-outs and at least 3 positive cells. Even then the antibody stays in `RuledOut`, so the residual search, the solver and the selected-cell recommender all skip it.
- **The 21 misses**, by cause:
  - 10 are masking: one antibody's antigen appears only on cells another antibody already explains, which is common with E with c, Cw with C/e, and C with e.
  - 4 come from a wrong first pick that the greedy residual search then follows.
  - 4 have too few cells left after the first antibody is removed.
  - 2 are near-panreactive combinations.
  - 2 are interference: HTLA plus anti-Jkb, and daratumumab.
- **The 86 partials**, by cause:
  - 32 have too few antigen-positive cells.
  - 46 have too few antigen-negative nonreactive cells; 40 of these are a second antibody making the negative cells react.
  - 7 have a wrong antibody ranked above the true one.
  - 5 are interference.
  - 4 are high-incidence antibodies that tie with each other.
- **Reaction strength is barely used.** Scoring reads each reaction as positive or negative; only the solver uses grades, and only roughly.

Each item lists the study cases it targets. Effort: **S** is under a day, **M** is 1–3 days, **L** is more than 3 days.

**Status (2026-12-30):** all 31 items are built, 19 in full and 12 partly (4, 8, 10, 11, 12, 14, 19, 23, 24, 25, 27, 30; each item says what is missing). Study after round 3 and the B10 follow-up fixes: 366 / 449 correct, 69 partial, 14 missed (before the fixes: 361 / 68 / 20). On the original 416 cases it is 347 / 416 correct (was 309), with no earlier case worse; B10 is 19 / 33. No present antibody is ruled out at all (the 5 planted reading errors are now caught by reconsideration: 9 reconsiderations, all of a present antibody). Absent antibodies that meet the identification rule fall from 151 to 63 cases; 3 of them also pass separation (anti-E × 2, anti-C × 1), a picture the cell pattern cannot separate from a true antibody hidden under a linked one.

---

## A. Rule-outs that may be wrong ("preponderance of evidence")

1. **Rule-out reconsideration stage (L).** · **Done**
   - A new stage after the solver calculates a likelihood ratio for every ruled-out antibody, using only the cells the solver's best set does *not* explain.
   - Where the evidence strongly favours the antibody, it is marked "ruled out, but evidence suggests a false-negative rule-out". It goes back into the suspects with the reason shown and a recommendation to retest the rule-out cell.
   - It never counts as identified on its own.
   - This replaces the single hard-coded gate in `CandidateScoringStage`.
   - Follow-up after study batch B10 · **Done**: reconsideration reads every explaining set (best, alternatives, and each without an implausible cold member) and takes the strongest; a single-cell rule-out (reduced quality, or the only discordant cell among ≥ 5 concordant) uses the lab's lower single-cell threshold (`ReconsiderationSingleCellLikelihoodRatio`, default 10); the likelihood reads the weak-batch rate for every antigen-positive cell and tube-only readings of a PEG/gel-only antibody as low-sensitivity; reconsidered antibodies are ranked by their evidence. B10-01, -02, -04, -05 and -06 move from Miss to Partial (suspected despite the rule-out); false rule-outs 5 → 0, wrong reconsiderations 0.

2. **Rule-out quality check (M).** · **Done** Each rule-out cell gets a quality grade. Weak rule-outs count less, and the report says why. A cell is weak when:
   - the check cell failed (today this is only a note);
   - the cell is past expiry or older than a set age;
   - the run used a weaker method (saline or LISS tube) than the run where the antibody reacts (PEG or gel);
   - the cell's only nonreactive phase is one the antibody isn't expected to react in.

3. **Configurable rule-out strength (S).** · **Done** "Ruled out" gains three levels instead of a yes/no:
   - *excluded*: homozygous rule-outs that pass the quality check, at or above the required count;
   - *probably excluded*: heterozygous rule-outs, or only one rule-out;
   - *not excluded*.
   The levels flow through the results grid, the report and the "Antibodies not excluded" list, so the bench sees which exclusions are fragile.

4. **Same donor counted once (S).** · **Partial** (merged by donor id or lot and cell number; a matching antigen profile alone is deliberately not treated as the same donor) When the same donor cell (lot and cell number, or a matching profile) appears in more than one run or panel, its rule-outs and reactive counts are merged. Today they count twice, in the rule-outs, the 2×2 tables and the likelihood.

5. **Fully use homozygous and heterozygous information (S).** · **Done**
   - Work out zygosity from `RhPhenotype` (for example, R1R1 means C+c−).
   - Use the ++ notation even when the partner antigen isn't typed.
   - Use one shared list of antigens with variable expression, which removes the mismatch between `{P1, Xga, Lea, Leb}` and `{P1, Xga}`.
   - This brings more homozygous cells into play and stops some false exclusions of untyped cells.

## B. Dosage

6. **Dosage signature detector (M).** · **Done** This flags the classic Kidd/Duffy/MNS/Rh dosage picture: every reactive antigen-positive cell is homozygous, and every nonreactive one is heterozygous.
   - When the picture is present, those heterozygous nonreactive cells stop counting against the antibody in scoring and the solver.
   - The result says: "Pattern consistent with a dosage-dependent anti-Jka. Heterozygous cells are nonreactive, as expected."

7. **Dosage feeds the score and the solver (M).** · **Done** Today `DosageEffectStage` only reports.
   - Its output adjusts the heterozygous false-negative rate used for that antibody in the likelihood and the solver.
   - The fixed 0.6 and 0.5 thresholds become a grade-trend test.
   - Analysis can be per phase, with enzyme-enhanced runs kept separate from untreated ones.

8. **Enzyme enhancement as evidence (M).** · **Partial** (evidence enters the grade-aware likelihood and reconsideration, and an enzyme run counts at full weight for enhanced antigens; the 0.7 enzyme weight in the Fisher score and solver is unchanged for other antigens, and Lewis and I, which the treatment table does not list as enhanced, count as evidence for only, never as a stronger enzyme rule-out) Ficin or papain makes Rh, Kidd, Lewis, P1 and I antigens react more strongly. A cell nonreactive untreated but reactive after enzyme treatment, for an enhanced antigen, is evidence *for* that antibody and against the untreated rule-out.
   - A nonreactive enzyme-treated homozygous cell is a stronger rule-out than an untreated one.
   - Today enzyme runs are only down-weighted, by 0.7.

9. **Weak-batch support (S).** · **Done** A setting or an automatic detector notices when the panel's overall reaction strength is low, for example when everything is w+ to 1+. It then raises the heterozygous false-negative rate for that analysis, so weak antibodies aren't excluded by cells that are only just negative. This targets batch B8W, which gets 26 of 45 correct.

## C. Combinations and masked antibodies

10. **Strength-based unmasking (L).** · **Partial** (B7-R40 and B8W-R34 move from miss to partial; the other targets show no strength excess in the study's strongest-grade reaction model, so nothing can unmask them) This finds an antibody hiding under another, the largest single cause of misses at 10 cases. The engine compares grades:
    - cells carrying both antigens react more strongly than cells carrying only the lead antigen;
    - for example, c+E+ cells at 3+ against c+E− cells at 2+ suggest anti-E as well.
    - Targets: B6-R08, B7-R38, B7-R40, B8-R02, B8-R27, B8-R35, B8W-R31, B8W-R34, B5-R39 and B8W-R14.

11. **Additive strength model in the solver (M).** · **Partial** (the additive model and the enzyme-enhanced state are in the solver; the boost defaults to 0 grades because the study's reactions take the strongest grade, and 1 hid anti-E in B2-07) Today the solver predicts a cell's grade as the strongest of the antibodies acting on it. The change predicts it as the strongest antibody's grade plus a boost when a second antibody also reacts with that cell, which makes strength unmasking possible inside the solver. The solver would also allow an antigen-enhanced state for enzyme runs.

12. **Global search replaces the greedy residual search (M).** · **Partial** (the solver is the combination path: the residual search only seeds it, the 80% gate is gone and up to 3 alternatives are shown; B5-R38, B6-R50 and B5-R01 are not fixed, B8-R19 see report) The solver already searches every set of up to 4 antibodies. The change makes it the main path:
    - the greedy residual search is retired, or only seeds the solver;
    - the 80% "explains enough" gate goes;
    - up to 3 alternative sets with similar cost are shown.
    This targets the 4 wrong-first-pick misses: B5-R38, B6-R50, B8-R19 and B5-R01.

13. **Solver may include ruled-out antibodies (S).** · **Done** Ruled-out antibodies join the candidate pool at a cost penalty set by their rule-out strength from item 3, instead of being barred. A combination needing a weakly excluded antibody can then win if it explains the panel much better. This works together with item 1.

14. **Solver works when the autocontrol is reactive (M).** · **Partial** (clean-run and baseline modes; B3-27, B4-32 and B9-03 now name the alloantibody but stay partial, as the rule cannot be met with every cell reactive; B9-10 unchanged) Today the solver and the residual search turn off entirely when the autocontrol is reactive. The change:
    - runs them on adsorbed or DTT data;
    - or treats the autocontrol strength as a baseline and models only the reactions above it.
    Targets: B3-27, B4-32, B9-03 and B9-10.

15. **Haplotype-aware ranking (M).** · **Done** When two antigens usually travel together, the ranking accounts for it. Examples are C with e (R1), c with E (R2), M with S, f with c/e, and P1/Xga/Leb as passengers.
    - A linked antigen that adds nothing beyond the true antibody is ranked lower, and the report says so ("anti-f explained by anti-c").
    - This targets the 7 wrong-ranking partials and the 151 cases where a passenger antibody also meets the 3+3 rule.

16. **Ready-made patterns for common combinations (S).** · **Done**
    - The combinations are anti-D+C, D+E, c+E, e+C, Fya+Fyb, Jka+Jkb, M+N and Lea+Leb.
    - Each gets its own expected-pattern check with a plain-language note on how to tell the pair apart.
    - Common Rh combinations are treated as one unit in the prior, so D+C costs less than two unrelated antibodies.

17. **Combination-aware 3+3 rule (M).** · **Done** When several antibodies are present, antigen-negative cells that react because of the *other* antibody are counted as unavailable, not as failures. The report gives the antigen-negative cells still needed to confirm each antibody separately, and these feed the selected-cell recommender. Targets: about 40 combination partials.

## D. Statistics and the identification rule

18. **Probability-based identification rule (S).** · **Done** The lab can set the rule to "3+3", "Fisher p ≤ 0.05" or "either". The p ≤ 0.05 method is accepted by AABB and in Kanter's method: for example, 2 reactive K+ cells with 9 nonreactive K− cells gives p ≈ 0.018. This targets the 32 partials with too few antigen-positive cells: K, Kpa, Lua and Cw.

19. **Grade-aware (ordinal) likelihood (M).** · **Partial** (computed for every candidate and shown as **Evidence (grades)**; it changes the list only through rule-out reconsideration, because the study has 0 false rule-outs of a present antibody and so gives no evidence that ranking by it would improve results) `LikelihoodScoringStage` would use reaction grades, not just reactive versus nonreactive, and run for every candidate, not only suspected ones. A w+ on a heterozygous cell then fits a dosage antibody better than a 3+ does. This likelihood becomes the score that "preponderance of evidence" means.

20. **Remove the score's step and its penalty for a second antibody (S).** · **Done**
    - Today the Fisher term jumps from 0 to 1 − p at p = 0.5; the change makes it continuous.
    - Today the "pattern" term penalises an antibody for reactions another antibody explains; the change computes it only on cells the other antibodies in the set leave unexplained.

21. **Patient phenotype in the main score (S).** · **Done**
    - **Patient antigen-negative:** the antibody's evidence is supported, and the result can show "consistent with patient phenotype".
    - **Patient antigen-positive:** the antibody is strongly marked down. The report says what that suggests: an autoantibody, a variant (partial D, partial C, c or e, Fy GATA), or a phenotype error.
    - **Transfused patients:** the existing transfusion reliability check stays as it is.
    - **High-incidence antibodies:** this also separates anti-k, Kpb, Lub and Jsb, which today tie at 0.50, in B3-10 and B3-11.

22. **One shared prevalence model (S).** · **Done** Combine the solver's hard-coded prevalence sets and `antibody-priors.json` into one prior, editable by the lab and recorded in each result's settings copy. Both the solver and the likelihood use it.

## E. Interference and false reactions

23. **Interference checks before scoring (M).** Detect HTLA, cold, panreactive and daratumumab patterns *before* scoring and adjust the scoring accordingly. Today they are detected after scoring. · **Partial** (cold, HTLA, rouleaux and anti-CD38 are set aside before rule-outs and scores through `AnalysisContext.ScoringByRun`; a panreactive warm-autoantibody picture is still only reported, because it needs an adsorbed aliquot to score)
    - **Cold autoantibody:** reactions only at immediate spin or room temperature are kept out of the IgG scores.
    - **HTLA:** reactions that are weak and evenly spread don't count as conflicts on antigen-negative cells.
    - **Panreactive daratumumab:** handled as described in item 25.

24. **Rouleaux and false-positive model (S).** This looks for rouleaux: immediate-spin or 37 °C reactions on most cells, a negative AHG, and often a reactive autocontrol. Those reactions are set aside and saline replacement is recommended. A separate check flags a single cell reacting in a way no candidate explains, as a possible random false positive, rather than letting it push a wrong antibody up the list. · **Partial** (the random-false-positive flag is reported and explained but does not change ranking; B10 fixes: rouleaux now sets aside only the IS/RT/37 °C readings, keeping AHG, and is detected on the 37 °C picture with the autocontrol, so rouleaux with anti-K or anti-Fya is resolved)

25. **Daratumumab (anti-CD38) classifier (S).** The pattern is uniform weak-to-moderate AHG panreactivity, a negative autocontrol and a negative or weak DAT, often with a recorded drug. · **Partial** (B9-10 meets its expected partial result; B9-08 has no DTT run and expects the pattern `DttDestroyed`, so it stays a miss until the scenario accepts `AntiCD38`; B10 fixes: with the drug recorded a stronger subset over a uniform baseline (anti-K) still reads as anti-CD38 and takes precedence over HTLA; with no drug recorded the workup asks about anti-CD38 therapy and recommends DTT cells. B10-26 stays partial (two K+ cells on the panel) and B10-28 a known miss)
    - It is reported as possible anti-CD38 interference, and a DTT or anti-CD38-neutralised panel is recommended.
    - When a DTT run exists, only the DTT run is scored for non-Kell antibodies, and anti-K is assessed with a K-negative strategy.
    Targets: B9-08 and B9-10.

26. **Passive anti-D from RhIG (S).** When anti-D is within the RhIG window from the patient history, the result checks two things: whether the reaction is weak, and whether it is D-only. If both hold, the antibody is labelled "probably passive anti-D", with a recommendation to check titre and timing. Any other antibody found alongside it is still worked up normally. · **Done**

27. **Phenotype-based adsorption model (M).** Record the adsorbing cells' phenotype, for example R1R1 K− Jk(a−) for allogeneic adsorption. · **Partial** (phenotype and completeness are entered when the run is added and stored by migration 17; there is no dialog to edit them on an existing run (only `DatabaseService.UpdatePanelRunAdsorption`), and the Clinical Workup adsorption-aliquot record is not yet fed into the analysis)
    - Antibodies whose antigens are on the adsorbing cells count as removed.
    - Antibodies whose antigens aren't on them are expected to remain.
    - Adsorption completeness is recorded.
    Today only fixed R1R1/R2R2/rr lists are used, and autoadsorption removes nothing specific.

## F. Next steps and confirmation

28. **Selected cells to test doubtful rule-outs (S).** · **Done** The selected-cell recommender also proposes cells that would confirm or overturn a doubtful rule-out. Examples are a homozygous or enzyme-treated cell for an antibody ruled out only on heterozygous cells, or on a cell whose check cell failed. It also proposes cells that separate masked combinations, such as E+c− cells for an anti-c with suspected anti-E.

29. **Plain-language reasoning per antibody (S).** · **Done** Each antibody gets one line explaining its status, built from the new evidence. Example: "anti-Jka: ruled out on 1 heterozygous cell; dosage pattern present; evidence favours anti-Jka 14:1; retest with a Jk(a+b−) cell." It appears in the results grid tooltip and in the report.

30. **New study cases and a scoring update (M).** About 30 new study cases test the new logic: · **Partial** (batch B10, 33 cases, and the scoring update are in; Lewis antibodies with the patient's secretor status are left out, because neither the specimen nor the analysis records secretor status)
    - false-negative rule-outs, including the check-cell failure and method mismatch from item 2;
    - masked combinations;
    - rouleaux;
    - passive anti-D;
    - daratumumab with anti-K.
    The study's own scoring would also give credit for a "suspected despite rule-out" result. The baseline file is rewritten, and the study gate stays in place so no case that was correct can get worse.

31. **Per-analysis override of the identification rule (M).** The lab-wide setting (cell count N of 1–3, and the method: cell count, Fisher or Either) stays the default. On an analysis, staff with permission to record results can choose a different rule for that analysis only, for example 1+1 on one specimen. The override: · **Done**
    - needs a recorded reason;
    - is audited;
    - is saved with that analysis and used when it is reopened or re-analysed;
    - is shown on the result, the report and the rule trace;
    - never changes the lab-wide setting.
    Added 2026-12-30 at the laboratory owner's request.

---

**Suggested core set:** 1, 2, 6, 10, 12, 13, 17, 18 and 19. Together these target most of the 21 misses and the largest groups of partials. The rest can be done in any order.
