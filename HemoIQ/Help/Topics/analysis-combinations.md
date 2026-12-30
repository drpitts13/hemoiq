# Combinations

Combinations lists antibody pairs whose combination score is above 50 percent. That score suggests both antibodies may be present together when a single specificity leaves reactions unexplained.

The grid is empty when fewer than two antibodies are suspected. A pair is taken from the top five suspected antibodies, plus any member of the multiple-antibody solver's set. It is listed when at least one reactive cell carries both antigens and the combination score exceeds 50 percent. The score is the share of those reactive cells that carry one or both antigens. A workup with nothing suspected, including a nonreactive panel used for rule-out, has no pairs.

The note at the top of the tab states that threshold. The grid columns are:

- **Antibody Pair** — the two specificities.
- **Individual Scores** — each antibody’s own score.
- **Combination Score** — the score for the pair.
- **Both +** — cells that carry both antigens.
- **Ab1 Only** and **Ab2 Only** — cells that carry only one of the two.
- **Neither** — cells that carry neither antigen.
- **Separation** — for a common combination (below), whether its usual pattern fits and the cells that would tell the two apart. Point at the cell to read the whole note. It is empty for other pairs.

Read the pair against the reaction grid. A strong combination score is a prompt to look for two antibodies, not a confirmed identification. Confirm each specificity that you accept on **Suspected Antibodies**, and record both in **Final ID** separated by a semicolon, for example anti-E; anti-K.

## Common combinations

Some pairs are seen together often: anti-D + anti-C, anti-D + anti-E, anti-c + anti-E, anti-e + anti-C, anti-Fya + anti-Fyb, anti-Jka + anti-Jkb, anti-M + anti-N and anti-Lea + anti-Leb. For these pairs the analysis checks the expected pattern: every reactive cell carries one of the two antigens, and every nonreactive cell lacks both. A note then says whether the reactions fit and how to tell the pair apart, for example with r'r and R0r cells for anti-D + anti-C (and the anti-G caution), or with enzyme-treated cells for anti-Fya + anti-Fyb. The solver also counts the common Rh pairs as slightly more likely than two unrelated antibodies.

## The multiple-antibody solver

The solver searches every set of up to four antibodies for the one that best explains the panel. The analysis explanation (**Explain**) lists its findings:

- **Best set and alternatives.** Up to three other sets of similar cost are listed as "about as good". The second-pass residual search only proposes antibodies; a proposal is added to the suspected list when it is in the best set or in one of these alternatives.
- **Masked antibodies.** When cells carrying a second antigen are all explained by the leading antibody but react more strongly than it alone, the evidence suggests the second antibody may be masked. It is listed just below the set with the cells to test (for example E+ c− cells beside anti-c). A masked antibody never meets the identification rule until those cells are tested.
- **Ruled-out antibodies.** An antibody ruled out only on heterozygous or weak cells may take part at a penalty. If the best set needs it, the explanation says so and asks you to review the rule-out cells. It is not added back to the suspected list. A firmly excluded antibody never takes part.
- **Linked antigens.** An antibody whose reactions are explained by a set member is ranked below the set. When the two antigens travel together on a common haplotype (C with D and e on R1, E with D and c on R2, f with c and e, S with M), the note names the haplotype, for example "anti-f explained by anti-c".
- **Reactive autocontrol.** The solver reads the runs whose autocontrol is nonreactive, such as an adsorbed or DTT-treated run. Without one, it models only the reactions above the autocontrol's grade. An autoantibody can still hide an alloantibody, so test an adsorbed aliquot.

**Preferences > Combinations** turns the ruled-out penalty and the masked-antibody search on or off. It also sets the mixture boost: how many grades stronger a cell with both antigens may react than the stronger antibody alone (0 by default).

## The identification rule with more than one antibody

When the solver's set has more than one antibody, an antigen-negative cell that reacts because of another member's antigen is counted as unavailable, not as a failure of the lab's N + N rule (or of the Fisher table). **Suspected Antibodies** then shows the cells still needed for each antibody. These are antigen-positive or antigen-negative cells that also lack the other antibodies' antigens, for example K− c− cells for anti-K beside anti-c. The selected-cell recommender ranks the cells that fit first.

## Not separately demonstrated

An antibody can reach the cell counts of the rule only because its antigen sits on cells that another antibody explains, for example anti-K when every reactive K+ cell is also E+ beside anti-E. When every reactive cell carrying its antigen is explained by the other antibodies, and the cells carrying its antigen without theirs were tested and did not react, the antibody is shown as **Not separately demonstrated** and does not meet the identification rule. It is not ruled out. The tooltip names the explaining antibodies, and the cells still needed are its antigen-positive cells without their antigens (K+ E- in the example); the selected-cell recommender ranks such cells. When no such cell has been tested at all, the antibody keeps its rule status and is described as explained by the set or possibly masked, as above.
