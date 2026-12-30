# Clinical workup and transfusion requirements

The **Clinical workup and transfusion requirements** section on the Specimens tab, and the **Clinical workup…** window it opens, gather the records a difficult workup needs. Everything here is decision support for trained staff: it never confirms, adds or removes an identification, and the requirements are a review list, not an order. Every entry is checked against your permissions and written to the audit log.

The section opens by itself when something needs attention: the specimen is past its validity window, an evanescent antibody is in the history, a warm-autoantibody picture is present, a critical result has not been called, or the lab requires a grid review that is not done.

## Antibody history card

The card lists every antibody confirmed on any of the patient's specimens (same MRN), with the first and last confirmation dates and how many specimens confirmed it. Antibodies in the lab's **Evanescent antibodies** list (Preferences; by default Jka, Jkb, Fya, Fyb, E) are highlighted and labeled **EVANESCENT**: these antibodies can fall below detection and cause a delayed hemolytic reaction, so antigen-negative units are still required. Analysis adds a note when an evanescent antibody in the history is not suspected on the current specimen. The card is printed on the Specimen Summary and Clinical Identification reports.

## Transfusion requirements

The requirements are collected from:

- every antibody confirmed for the patient (anti-K gives K−, anti-Jka gives Jk(a−)). Anti-M, anti-N, anti-P1, anti-Lea, anti-Leb and anti-Lua are marked "per lab policy", because they are often not clinically significant;
- the patient record's structured **Antigen-negative units** list;
- anti-CD38 therapy, which adds K− (see below);
- **special products** you add on the **Transfusion requirements** tab: irradiated, CMV-safe, washed, HbS-negative, IgA-deficient donor plasma, volume-reduced, or other (with a description). **Remove…** needs a reason.

Because they belong to the MRN, the requirements carry forward to every new specimen of the patient. They appear on the Specimens tab and in the reports.

## Warm autoantibody workup

The **Warm autoantibody** tab shows the DAT (polyspecific, IgG and C3, from the specimen record) and the autocontrol of each run (the AC row of the grid). When the IgG (or polyspecific) DAT is positive and the autocontrol reacts or the untreated panel is panreactive, HemoIQ suggests an adsorption plan:

- **Alloadsorption** when the patient was transfused within the recent-transfusion window (Preferences), when the date is not recorded, or when the transfusion status is unknown: transfused donor cells in the sample would adsorb alloantibody. Use R1R1, R2R2 and rr cells (at least one K−, Jk(a−) and Jk(b−)) or phenotype-matched cells.
- **Autoadsorption** with the patient's own treated cells otherwise.

Record each adsorbed aliquot: the method, the adsorbing cells, the antigens on them, the number of adsorptions, and the panel run tested with it (add the run with the matching serum treatment on the Reactions tab first). For each aliquot HemoIQ lists the antibodies ruled out on that aliquot's panel (nonreactive antigen-positive cells, with the lab's dosage rules) and, for an alloadsorption, the antibodies the aliquot **cannot** exclude because the adsorbing cells carry the antigen. Record the antigens on the adsorbing cells; without them the aliquot's rule-outs cannot be interpreted. The analysis adds the plan and the aliquot results as WORKUP notes.

## RhIG and passive anti-D

Record each Rh immune globulin dose (date and, if known, the dose in µg) on the **RhIG and medications** tab. Doses belong to the patient. When anti-D is suspected or confirmed within the lab's **RhIG passive window** (Preferences, default 84 days) after a dose, or after the RhIG date on the specimen, analysis flags **Possibly passive anti-D** and explains the timing. When an anti-D titer is recorded, the note says whether it is in the range usually seen with passive RhIG (4 or less) or above it.

Within that window the reactions are also read. When the D+ cells react 1+ or weaker (apart from cells explained by other suspected antibodies) and no D− cell reacts (again apart from cells another suspected antibody, or the best antibody set, explains: a K+ D− cell reacting because of anti-K does not count), the finding is **Probably passive anti-D**; otherwise it stays **Possibly passive anti-D**. The note gives the days since the dose and recommends an anti-D titer (passive anti-D is usually 4 or less) and a repeat sample after the window. Other reactivity is worked up as usual: the finding rules nothing out and identifies nothing.

## Anti-CD38 therapy (daratumumab)

Tick **Patient receives anti-CD38 therapy** and save (the drug defaults to daratumumab). When the untreated panel is then panreactive, analysis recommends testing DTT-treated cells and explains that DTT destroys Kell antigens, so anti-K cannot be excluded on them: K− units are added to the transfusion requirements.

When no anti-CD38 therapy is recorded but an untreated run reacts uniformly at the antiglobulin phase with a nonreactive autocontrol, a negative or weak DAT and no DTT run on file, the workup notes say the picture fits an antibody to a high-prevalence antigen and also anti-CD38 interference: ask whether the patient receives an anti-CD38 antibody, and test DTT-treated cells (or use anti-CD38 neutralization) if so or if the history is unknown. HemoIQ does not report anti-CD38 interference in that case.

## Critical-result calls

When an identification is confirmed, each antibody in the lab's clinically significant (ACS) list that was not confirmed on an earlier specimen of the patient is a **new clinically significant antibody**. Record the call on the **Critical-result calls** tab: the antibodies, who was notified, when (blank means now), whether the result was read back, and notes. The caller is your login. Until every new antibody has a call, the Worklist lists the specimen under **Critical result** (for identifications confirmed within the **Critical-call look-back**, Preferences, default 30 days; 0 turns it off). The calls print on the reports.

## Eluate interpretation

For an eluate, or a specimen with linked eluates, HemoIQ combines the source specimen's DAT, the recent transfusion and the eluate panel into a suggested interpretation:

- **alloantibody**: a specificity in the eluate. After a recent transfusion this suggests alloantibody coating donor cells (possible delayed serologic or hemolytic transfusion reaction); without a transfusion, consider autoantibody with apparent specificity or passive antibody.
- **warm autoantibody**: the eluate is panreactive.
- **nonreactive eluate**: with a positive DAT, consider drug-related or ABO antibody, an antigen not on the panel, or complement-only coating.

## Specimen age

When the patient was transfused or pregnant within the **Dating look-back**, a specimen is valid for **Specimen dating days** after collection (default 3). Otherwise it is valid for **Untransfused validity** days (Preferences; 0, the default, means no limit). An older specimen shows a red warning on the Specimens tab, is listed on the Worklist under **Specimen age** while the investigation is open, and analysis adds a note. Collect a new specimen.

## Bench worksheet

**Bench worksheet** opens the Reports tab on a printable blank grid for the specimen: each linked panel with its antigen typing, blank IS, 37, AHG and CC cells (and the lab's extra phases), an autocontrol row and signature lines. Print it or save it as PDF, grade on paper, then enter the grades in HemoIQ.
