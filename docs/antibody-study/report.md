# HemoIQ antibody identification study

Run 2026-12-30 12:53. Database: `C:\Users\drpit\Documents\GitHub\antibody-panels-2-c-sharp\.claude\worktrees\program-improvement-analysis-fc1dea\HemoIQ.Tests\bin\Debug\net8.0-windows\TestData\antibody_study.db`

**Score: 320 / 416 correct** (77%), 76 partial, 20 missed.

Second pass (reactivity the leading antibody cannot explain): added 190 antibodies, 177 present and 13 absent (anti-Jka in B2-10, anti-C in B2-26, anti-Lea in B4-23, anti-Fya in B4-31, anti-Fyb in B5-R02, anti-C in B5-R30, anti-C in B5-R53, anti-Jka in B6-R31, anti-Jka in B7-R06, anti-K in B7-R18, anti-Lea in B7-R23, anti-C in B7-R27, anti-S in B8W-R16).

False rule-outs of a present antibody: **0** scenario(s). Absent antibodies that still meet 3+3: **153** scenario(s) (anti-C ×42, anti-f ×42, anti-S ×32, anti-E ×26, anti-K ×22, anti-Lea ×19, anti-Jsa ×6, anti-Leb ×5, anti-N ×5, anti-Fya ×4, anti-P1 ×3, anti-Fyb ×2, anti-Cw ×2, anti-s ×1, anti-V ×1, anti-Jka ×1). Of those, absent antibodies that also pass the separation criterion, so look fully identified: **9** scenario(s) (anti-E ×2, anti-C ×2, anti-K ×2, anti-Lea ×1, anti-s ×1, anti-P1 ×1).

B1: 26/33 correct. B2: 24/31 correct. B3: 23/32 correct. B4: 30/34 correct. B5: 50/66 correct. B6: 52/60 correct. B7: 50/60 correct. B8: 32/45 correct. B8W: 27/45 correct. B9: 6/10 correct. 

Hard cases the app cannot fully resolve from the runs given (scored as usual; the expected outcome is stated):

- B9-03 Warm autoantibody + anti-c, no adsorption yet: **Partial**. Expected partial: every cell and the autocontrol react, so anti-c is masked until an adsorbed aliquot is tested; the Autoantibody pattern should be reported.
- B9-06 HTLA, ficin-sensitive (Ch/Rg-like): **Correct**. Expected partial: losing every reaction on ficin-treated cells also fits ficin-sensitive alloantibodies (anti-M, anti-N), which then meet 3 + 3; Ch/Rg are not typed on panels, so plasma neutralization or C4-coated cells are needed.
- B9-07 HTLA + anti-Jkb: **Partial**. Expected miss: the HTLA reactivity leaves no nonreactive cell, so anti-Jkb shows only as stronger grades, which the solver does not use without antigen-negative nonreactive cells; neutralization of the HTLA antibody would separate them.
- B9-08 Daratumumab panreactivity, no DTT run yet: **Miss**. Expected miss: without DTT-treated cells the picture is that of an antibody to a high-prevalence antigen; the high-prevalence workup asks about anti-CD38 therapy and DTT-treated cells.
- B9-10 Daratumumab + anti-K, DTT: **Partial**. Expected partial: DTT removes the daratumumab reactivity but also destroys K, so anti-K cannot be named from either run (the DttDestroyed pattern is reported); K-negative units are given empirically.

Persistence: every panel, reaction and stored analysis read back unchanged after the database was closed and reopened, and re-analysis gave the same result.

| # | Scenario | Runs | Expected | Verdict | HemoIQ suspected (score) | Meets 3+3 | Patterns | Problem | Probable reason |
|---|---|---|---|---|---|---|---|---|---|
| B1-01 | Anti-D, alloimmune | A | anti-D | Correct | anti-D 1.00, anti-C 0.70 | anti-C, anti-D | none |  |  |
| B1-02 | Anti-D, weak passive (RhIG) | A | anti-D | Correct | anti-D 1.00, anti-C 0.70 | anti-C, anti-D | none |  |  |
| B1-03 | Anti-C | A | anti-C | Correct | anti-C 1.00 | anti-C | none |  |  |
| B1-04 | Anti-E | A | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B1-05 | Anti-E, naturally occurring IgM/IgG | A | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B1-06 | Anti-c | A | anti-c | Correct | anti-c 0.99, anti-N 0.64, anti-f 0.63 | anti-c | Warm |  |  |
| B1-07 | Anti-e | A | anti-e | Partial | anti-e 0.96, anti-f 0.67, anti-M 0.67, anti-Fya 0.57 | none | Warm, Panreactive, HighPrevalence | found but does not meet the 3+3 rule: anti-e | anti-e: fewer than 3 nonreactive e-negative cells (1); 3+3 needs selected e-negative cells (panel limitation) |
| B1-08 | Anti-K | A | anti-K | Correct | anti-K 0.99 | anti-K | LowFrequency |  |  |
| B1-09 | Anti-k (high-incidence) | A | anti-k | Partial | anti-Jsb 0.50, anti-k 0.50, anti-Kpb 0.50, anti-Lub 0.50 | none | Warm, Panreactive, HighPrevalence | found but does not meet the 3+3 rule: anti-k | anti-k: no k-negative cell on the panel(s), so the pattern is panreactive and no specificity can be scored (needs selected k-negative cells) |
| B1-10 | Anti-Fya | A | anti-Fya | Correct | anti-Fya 1.00, anti-C 0.58 | anti-C, anti-Fya | Warm |  |  |
| B1-11 | Anti-Fyb | A | anti-Fyb | Correct | anti-Fyb 1.00, anti-Lea 0.61 | anti-Fyb, anti-Lea | Warm |  |  |
| B1-12 | Anti-Jka, moderate dosage | A | anti-Jka | Correct | anti-Jka 1.00, anti-N 0.79 | anti-Jka | Warm |  |  |
| B1-13 | Anti-Jka, weak, homozygous-only | A | anti-Jka | Correct | anti-Jka 0.95 | anti-Jka | none |  |  |
| B1-14 | Anti-Jkb | A | anti-Jkb | Correct | anti-Jkb 1.00, anti-E 0.61 | anti-E, anti-Jkb | Warm |  |  |
| B1-15 | Anti-S | A | anti-S | Correct | anti-S 1.00 | anti-S | none |  |  |
| B1-16 | Anti-s | A B | anti-s | Correct | anti-s 1.00 | anti-s | Warm |  |  |
| B1-17 | Anti-M, cold | A | anti-M | Correct | anti-M 1.00 | anti-M | Cold |  |  |
| B1-18 | Anti-N, cold, weak | A | anti-N | Correct | anti-N 1.00, anti-Fyb 0.74, anti-Lea 0.52 | anti-Lea, anti-N | Cold |  |  |
| B1-19 | Anti-Lea | A | anti-Lea | Correct | anti-Lea 1.00, anti-K 0.81, anti-Kpa 0.53 | anti-Lea | none |  |  |
| B1-20 | Anti-Leb | A | anti-Leb | Correct | anti-Leb 1.00, anti-P1 0.99, anti-Fya 0.76, anti-E 0.61 | anti-E, anti-Fya, anti-Leb, anti-P1 | Cold |  |  |
| B1-21 | Anti-P1 | A | anti-P1 | Correct | anti-P1 1.00, anti-Leb 0.93, anti-Fya 0.60, anti-E 0.52 | anti-E, anti-Leb, anti-P1 | Cold |  |  |
| B1-22 | Anti-Kpa (low-incidence) | A | anti-Kpa | Partial | anti-Kpa 0.96 | none | LowFrequency | found but does not meet the 3+3 rule: anti-Kpa | anti-Kpa: only 1 Kpa+ cell(s) on the panel(s); 3+3 needs selected Kpa+ cells (panel limitation, flagged Incomplete as it should be) |
| B1-23 | Anti-Lua (low-incidence) | A | anti-Lua | Partial | anti-Lua 0.96 | none | LowFrequency | found but does not meet the 3+3 rule: anti-Lua | anti-Lua: only 1 Lua+ cell(s) on the panel(s); 3+3 needs selected Lua+ cells (panel limitation, flagged Incomplete as it should be) |
| B1-24 | Anti-Cw (low-incidence) | A B | anti-Cw | Correct | anti-Cw 1.00 | anti-Cw | LowFrequency |  |  |
| B1-25 | Anti-D + anti-C | A | anti-D, anti-C | Correct | anti-D 0.99, anti-C 0.98 | anti-C, anti-D | Warm |  |  |
| B1-26 | Anti-E + anti-c | A B | anti-E, anti-c | Correct | anti-c 1.00, anti-E 0.54, anti-f 0.53 | anti-c, anti-E, anti-f | Warm |  |  |
| B1-27 | Anti-E + anti-K | A | anti-E, anti-K | Partial | anti-K 0.98, anti-E 0.97 | anti-E | none | found but does not meet the 3+3 rule: anti-K | anti-K: only 2 K+ cell(s) on the panel(s); 3+3 needs selected K+ cells (panel limitation, flagged Incomplete as it should be) |
| B1-28 | Anti-Fya + anti-Jkb | A B | anti-Fya, anti-Jkb | Correct | anti-Jkb 1.00, anti-Fya 0.99 | anti-Fya, anti-Jkb | Warm |  |  |
| B1-29 | Anti-K + anti-Fya | A | anti-K, anti-Fya | Partial | anti-Fya 0.92, anti-K 0.90 | anti-Fya | Warm | found but does not meet the 3+3 rule: anti-K | anti-K: only 2 K+ cell(s) on the panel(s); 3+3 needs selected K+ cells (panel limitation, flagged Incomplete as it should be) |
| B1-30 | Anti-c + anti-E + anti-Jka | A B | anti-c, anti-E, anti-Jka | Partial | anti-c 0.94, anti-Jka 0.92, anti-E 0.52, anti-S 0.51, anti-f 0.50 | anti-c | Warm | found but does not meet the 3+3 rule: anti-E, anti-Jka | anti-E: fewer than 3 nonreactive E-negative cells (2); 3+3 needs selected E-negative cells (panel limitation) anti-Jka: fewer than 3 nonreactive Jka-negative cells (2); 3+3 needs selected Jka-negative cells (panel limitation) |
| B1-31 | Anti-Fyb + anti-E | A B | anti-Fyb, anti-E | Correct | anti-Fyb 1.00, anti-E 0.97, anti-K 0.54 | anti-E, anti-Fyb, anti-K | Warm |  |  |
| B1-32 | Anti-S + anti-K | A B | anti-S, anti-K | Correct | anti-S 1.00, anti-K 0.97 | anti-K, anti-S | Warm |  |  |
| B1-33 | No antibody (negative panel) | A | none | Correct | none | none | none |  |  |
| B2-01 | Anti-c with separation panel | A C | anti-c | Correct | anti-c 1.00, anti-f 0.85 | anti-c, anti-f | Warm |  |  |
| B2-02 | Anti-e with separation panel | A C | anti-e | Correct | anti-e 1.00, anti-C 0.65, anti-S 0.57, anti-f 0.56 | anti-C, anti-e, anti-f, anti-S | Warm |  |  |
| B2-03 | Anti-K with separation panel | A C | anti-K | Correct | anti-K 1.00 | anti-K | none |  |  |
| B2-04 | Anti-k with a KK cell | A C | anti-k, HighPrevalence pattern | Correct | anti-k 0.99, anti-M 0.65, anti-Jkb 0.61, anti-D 0.51 | anti-k | Warm, Panreactive, HighPrevalence |  |  |
| B2-05 | Anti-K + anti-Fya with separation panel | A C | anti-K, anti-Fya | Correct | anti-Fya 1.00, anti-K 0.99, anti-C 0.54 | anti-C, anti-Fya, anti-K | Warm |  |  |
| B2-06 | Anti-E + anti-c with E+c- cell | A C | anti-E, anti-c | Correct | anti-c 0.97, anti-E 0.91, anti-f 0.82 | anti-c, anti-E, anti-f | Warm |  |  |
| B2-07 | Anti-c + anti-E + anti-Jka, three panels + phenotype | A B C | anti-c, anti-E, anti-Jka | Correct | anti-Jka 0.99, anti-c 0.94, anti-E 0.51, anti-S 0.50, anti-M 0.49, anti-Fya 0.48, anti-f 0.47 | anti-c, anti-E, anti-f, anti-Jka, anti-S | Warm |  |  |
| B2-08 | Anti-Fya + anti-E, ficin | A A:Ficin | anti-Fya, anti-E | Correct | anti-E 1.00, anti-Fya 0.99 | anti-E, anti-Fya | EnzymeDestroyed |  |  |
| B2-09 | Anti-M (IgG) + anti-Jka, ficin | A A:Ficin | anti-M, anti-Jka | Partial | anti-Jka 0.95, anti-S 0.62, anti-E 0.52, anti-Fya 0.51, anti-Leb 0.50, anti-M 0.49 | anti-E, anti-Jka | Warm, HTLA, EnzymeDestroyed | ranked above the true antibody: anti-E, anti-Fya, anti-Leb, anti-S; found but does not meet the 3+3 rule: anti-M | anti-M: fewer than 3 nonreactive M-negative cells (0); 3+3 needs selected M-negative cells (panel limitation) anti-E: E is on 3 of 11 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage anti-Fya: Fya is on 6 of 11 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage anti-Leb: Leb is on 7 of 11 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage anti-S: S is on 5 of 11 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage |
| B2-10 | Anti-S + anti-c, papain | B B:Papain | anti-S, anti-c | Partial | anti-Jka 0.92, anti-c 0.86, anti-M 0.67, anti-S 0.57, anti-f 0.56 | none | Warm, EnzymeResistant | ranked above the true antibody: anti-Jka, anti-M; found but does not meet the 3+3 rule: anti-S, anti-c | anti-S: fewer than 3 nonreactive S-negative cells (1); 3+3 needs selected S-negative cells (panel limitation) anti-c: fewer than 3 nonreactive c-negative cells (1); 3+3 needs selected c-negative cells (panel limitation) anti-Jka: Jka is on 7 of 10 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage anti-M: M is on 7 of 10 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage |
| B2-11 | Anti-K + anti-Jkb, DTT | A A:DTT | anti-K, anti-Jkb | Partial | anti-K 0.93, anti-Jkb 0.93, anti-E 0.53 | anti-E, anti-Jkb | Warm, DttDestroyed | found but does not meet the 3+3 rule: anti-K | anti-K: only 2 K+ cell(s) on the panel(s); 3+3 needs selected K+ cells (panel limitation, flagged Incomplete as it should be) |
| B2-12 | Anti-D on ficin cells only | A:Ficin | anti-D | Correct | anti-D 0.99, anti-C 0.66 | anti-C, anti-D | EnzymeUnpaired |  |  |
| B2-13 | Weak anti-Jka enhanced by ficin | A A:Ficin | anti-Jka | Correct | anti-Jka 0.98 | anti-Jka | Warm, HTLA, EnzymeEnhanced |  |  |
| B2-14 | Anti-E + anti-c, R1R1 phenotype | A B | anti-E, anti-c | Correct | anti-c 1.00, anti-E 0.55, anti-f 0.54 | anti-c, anti-E, anti-f | Warm |  |  |
| B2-15 | Warm autoantibody | A | Autoantibody pattern | Correct | none | none | Warm, Panreactive, Autoantibody |  |  |
| B2-16 | Cold autoantibody (anti-I) | A | Cold pattern | Correct | none | none | Cold, Panreactive, Autoantibody, Rouleaux |  |  |
| B2-17 | HTLA-like antibody | A | HTLA pattern | Correct | anti-Jsb 0.50, anti-k 0.50, anti-Kpb 0.50, anti-Lub 0.50 | none | Warm, HTLA, Panreactive, HighPrevalence |  |  |
| B2-18 | Anti-G | A C | anti-D, anti-C | Correct | anti-D 1.00, anti-C 1.00 | anti-C, anti-D | Warm |  |  |
| B2-19 | Anti-D + anti-K | A C | anti-D, anti-K | Correct | anti-D 1.00, anti-K 0.99, anti-C 0.61 | anti-C, anti-D, anti-K | Warm |  |  |
| B2-20 | Anti-C + anti-e | A C | anti-C, anti-e | Correct | anti-e 1.00, anti-C 0.65, anti-S 0.57, anti-f 0.56 | anti-C, anti-e, anti-f, anti-S | Warm |  |  |
| B2-21 | Anti-Fya + anti-Fyb | A C | anti-Fya, anti-Fyb | Partial | anti-Fyb 0.98, anti-Fya 0.71, anti-Leb 0.70, anti-S 0.61, anti-C 0.50 | none | Warm | found but does not meet the 3+3 rule: anti-Fya, anti-Fyb | anti-Fya: fewer than 3 nonreactive Fya-negative cells (2); 3+3 needs selected Fya-negative cells (panel limitation) anti-Fyb: fewer than 3 nonreactive Fyb-negative cells (2); 3+3 needs selected Fyb-negative cells (panel limitation) |
| B2-22 | Anti-M, IgG (warm) | A | anti-M | Correct | anti-M 1.00 | anti-M | Warm |  |  |
| B2-23 | Anti-Lea + anti-Leb | A B | anti-Lea, anti-Leb | Partial | anti-Leb 0.71, anti-Lea 0.70, anti-Fyb 0.69, anti-Jkb 0.65, anti-Fya 0.51, anti-S 0.50 | none | Cold | found but does not meet the 3+3 rule: anti-Lea, anti-Leb | anti-Lea: fewer than 3 nonreactive Lea-negative cells (1); 3+3 needs selected Lea-negative cells (panel limitation) anti-Leb: fewer than 3 nonreactive Leb-negative cells (1); 3+3 needs selected Leb-negative cells (panel limitation) |
| B2-24 | Anti-P1 + anti-K | A C | anti-P1, anti-K | Correct | anti-K 0.95, anti-P1 0.94 | anti-K, anti-P1 | Cold |  |  |
| B2-25 | Anti-E + anti-Jka + anti-K | A B C | anti-E, anti-Jka, anti-K | Correct | anti-Jka 1.00, anti-K 0.99, anti-E 0.98 | anti-E, anti-Jka, anti-K | Warm |  |  |
| B2-26 | Anti-s + anti-Fya | B C | anti-s, anti-Fya | Correct | anti-s 1.00, anti-Fya 0.74, anti-C 0.73, anti-Jkb 0.64 | anti-C, anti-Fya, anti-s | Warm |  |  |
| B2-27 | Anti-M (cold) + anti-K, prewarm | A A:Prewarm | anti-M, anti-K | Partial | anti-M 0.99, anti-K 0.98, anti-Lea 0.52 | anti-Lea, anti-M | Cold | found but does not meet the 3+3 rule: anti-K | anti-K: only 2 K+ cell(s) on the panel(s); 3+3 needs selected K+ cells (panel limitation, flagged Incomplete as it should be) |
| B2-28 | Anti-D + anti-C + anti-E | A C | anti-D, anti-C, anti-E | Correct | anti-D 1.00, anti-C 0.99, anti-E 0.99 | anti-C, anti-D, anti-E | Warm |  |  |
| B2-29 | Anti-Jkb + anti-S | A C | anti-Jkb, anti-S | Partial | anti-S 0.99, anti-Jkb 0.92, anti-Fyb 0.75, anti-C 0.50 | none | Warm | found but does not meet the 3+3 rule: anti-Jkb, anti-S | anti-Jkb: fewer than 3 nonreactive Jkb-negative cells (2); 3+3 needs selected Jkb-negative cells (panel limitation) anti-S: fewer than 3 nonreactive S-negative cells (2); 3+3 needs selected S-negative cells (panel limitation) |
| B2-30 | Anti-Fyb, weak, homozygous-only | A C | anti-Fyb | Correct | anti-Fyb 1.00 | anti-Fyb | none |  |  |
| B2-31 | No antibody, three panels | A B C | none | Correct | none | none | none |  |  |
| B3-01 | Anti-D + anti-C + anti-K | A D | anti-D, anti-C, anti-K | Correct | anti-D 1.00, anti-C 0.99, anti-K 0.99 | anti-C, anti-D, anti-K | Warm |  |  |
| B3-02 | Anti-E + anti-Fya | A D | anti-E, anti-Fya | Correct | anti-Fya 1.00, anti-E 1.00 | anti-E, anti-Fya | Warm |  |  |
| B3-03 | Anti-c + anti-K | A C | anti-c, anti-K | Partial | anti-c 0.95, anti-K 0.95, anti-s 0.94, anti-Jkb 0.75, anti-f 0.70 | anti-c, anti-s | Warm | found but does not meet the 3+3 rule: anti-K | anti-K: fewer than 3 nonreactive K-negative cells (2); 3+3 needs selected K-negative cells (panel limitation) |
| B3-04 | Anti-e + anti-K | C D | anti-e, anti-K | Correct | anti-e 0.95, anti-K 0.95, anti-C 0.58, anti-f 0.57 | anti-C, anti-e, anti-f, anti-K | Warm |  |  |
| B3-05 | Anti-Jka + anti-Fyb | A D | anti-Jka, anti-Fyb | Correct | anti-Fyb 0.99, anti-Jka 0.98, anti-N 0.70, anti-S 0.67, anti-C 0.58 | anti-C, anti-Fyb, anti-Jka, anti-S | Warm |  |  |
| B3-06 | Anti-Jkb + anti-K | C D | anti-Jkb, anti-K | Correct | anti-Jkb 1.00, anti-K 1.00, anti-N 0.70 | anti-Jkb, anti-K, anti-N | Warm |  |  |
| B3-07 | Anti-S + anti-Fya + anti-K | A C D | anti-S, anti-Fya, anti-K | Correct | anti-Fya 1.00, anti-S 1.00, anti-K 0.99 | anti-Fya, anti-K, anti-S | Warm |  |  |
| B3-08 | Anti-Kpa + anti-E | A D | anti-Kpa, anti-E | Partial | anti-E 1.00, anti-Kpa 0.97 | anti-E | none | found but does not meet the 3+3 rule: anti-Kpa | anti-Kpa: only 2 Kpa+ cell(s) on the panel(s); 3+3 needs selected Kpa+ cells (panel limitation, flagged Incomplete as it should be) |
| B3-09 | Anti-Jsa (low-incidence) | A C D | anti-Jsa | Correct | anti-Jsa 1.00, anti-V 0.88 | anti-Jsa, anti-V | none |  |  |
| B3-10 | Anti-Lub (high-incidence) | A D | anti-Lub, HighPrevalence pattern | Partial | anti-Lub 0.50 | none | Warm, Panreactive, HighPrevalence | found but does not meet the 3+3 rule: anti-Lub | anti-Lub: no Lub-negative cell on the panel(s), so the pattern is panreactive and no specificity can be scored (needs selected Lub-negative cells) |
| B3-11 | Anti-Kpb (high-incidence) | A D | anti-Kpb, HighPrevalence pattern | Partial | anti-Kpb 0.50 | none | Warm, Panreactive, HighPrevalence | found but does not meet the 3+3 rule: anti-Kpb | anti-Kpb: no Kpb-negative cell on the panel(s), so the pattern is panreactive and no specificity can be scored (needs selected Kpb-negative cells) |
| B3-12 | Eluate: anti-c | A D | anti-c | Correct | anti-c 1.00, anti-E 0.54, anti-f 0.53 | anti-c, anti-E, anti-f | Warm |  |  |
| B3-13 | Eluate: anti-K | A C | anti-K | Correct | anti-K 1.00 | anti-K | none |  |  |
| B3-14 | Anti-E, weak, with history | A C | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B3-15 | Anti-Jka, evanescent, with history | A D | anti-Jka | Correct | anti-Jka 1.00, anti-Cw 0.53, anti-V 0.52 | anti-Jka | none |  |  |
| B3-16 | Anti-M (cold) + anti-Fya | A D | anti-M, anti-Fya | Correct | anti-Fya 0.99, anti-M 0.99, anti-Jkb 0.65 | anti-Fya, anti-M | none |  |  |
| B3-17 | Anti-Lea + anti-K | A C | anti-Lea, anti-K | Correct | anti-Lea 1.00, anti-K 1.00 | anti-K, anti-Lea | none |  |  |
| B3-18 | Anti-P1 + anti-Jka | A D | anti-P1, anti-Jka | Correct | anti-P1 1.00, anti-Jka 0.98 | anti-Jka, anti-P1 | MixedPhase |  |  |
| B3-19 | Anti-E + anti-c + anti-K + anti-Fya | A B C D | anti-E, anti-c, anti-K, anti-Fya | Partial | anti-c 0.97, anti-Fya 0.90, anti-K 0.83, anti-E 0.52, anti-S 0.51, anti-f 0.50 | anti-c | Warm | found but does not meet the 3+3 rule: anti-E, anti-K, anti-Fya | anti-E: fewer than 3 nonreactive E-negative cells (2); 3+3 needs selected E-negative cells (panel limitation) anti-K: fewer than 3 nonreactive K-negative cells (2); 3+3 needs selected K-negative cells (panel limitation) anti-Fya: fewer than 3 nonreactive Fya-negative cells (2); 3+3 needs selected Fya-negative cells (panel limitation) |
| B3-20 | Anti-D + anti-E | A D | anti-D, anti-E | Correct | anti-D 1.00, anti-E 0.99, anti-C 0.65, anti-Jsa 0.50 | anti-C, anti-D, anti-E, anti-Jsa | Warm |  |  |
| B3-21 | Anti-D + anti-C + anti-Fya | C D | anti-D, anti-C, anti-Fya | Correct | anti-D 0.96, anti-Fya 0.93, anti-C 0.88, anti-N 0.82, anti-Jkb 0.59, anti-K 0.53 | anti-C, anti-D, anti-Fya, anti-K, anti-N | Warm |  |  |
| B3-22 | Anti-Fyb + anti-Jkb, ficin | A A:Ficin | anti-Fyb, anti-Jkb | Partial | anti-Jkb 0.99, anti-Fyb 0.98, anti-N 0.64, anti-E 0.51 | anti-E, anti-Jkb | Warm, EnzymeDestroyed | found but does not meet the 3+3 rule: anti-Fyb | anti-Fyb: fewer than 3 nonreactive Fyb-negative cells (2); 3+3 needs selected Fyb-negative cells (panel limitation) |
| B3-23 | Anti-E + anti-K, DTT | C C:DTT | anti-E, anti-K | Correct | anti-K 0.99, anti-E 0.99 | anti-E, anti-K | DttDestroyed |  |  |
| B3-24 | Anti-Fya + anti-K, ficin + DTT | A A:Ficin A:DTT | anti-Fya, anti-K | Partial | anti-K 1.00, anti-Fya 0.99 | anti-Fya | EnzymeDestroyed, DttDestroyed | found but does not meet the 3+3 rule: anti-K | anti-K: only 2 K+ cell(s) on the panel(s); 3+3 needs selected K+ cells (panel limitation, flagged Incomplete as it should be) |
| B3-25 | Anti-s + anti-Jkb | B D | anti-s, anti-Jkb | Partial | anti-s 0.98, anti-Jkb 0.95 | anti-s | Warm | found but does not meet the 3+3 rule: anti-Jkb | anti-Jkb: fewer than 3 nonreactive Jkb-negative cells (2); 3+3 needs selected Jkb-negative cells (panel limitation) |
| B3-26 | Anti-e, weak with dosage | A C D | anti-e | Correct | anti-e 1.00, anti-C 0.69, anti-S 0.51, anti-f 0.50 | anti-C, anti-e, anti-f, anti-S | Warm, HTLA |  |  |
| B3-27 | Warm autoantibody masking anti-E | A C | anti-E, Autoantibody pattern | Partial | none | none | Warm, HTLA, Panreactive, Autoantibody | not named, but the Autoantibody pattern was reported: anti-E | anti-E: masked by a warm autoantibody reacting with every cell; an adsorbed (or prewarmed) aliquot is needed to see it |
| B3-28 | Cold autoantibody + anti-K, prewarm | A A:Prewarm C:Prewarm | anti-K, Cold pattern | Correct | anti-K 1.00, anti-Lea 0.97, anti-N 0.73 | anti-K | Rouleaux, Cold |  |  |
| B3-29 | Anti-Xga | A D | anti-Xga | Correct | anti-Xga 1.00, anti-S 0.74 | anti-S, anti-Xga | Warm, HTLA |  |  |
| B3-30 | Anti-C on panel D | D | anti-C | Correct | anti-C 1.00 | anti-C | none |  |  |
| B3-31 | Anti-Fya on panel D | D | anti-Fya | Correct | anti-Fya 1.00 | anti-Fya | Warm |  |  |
| B3-32 | Anti-Jkb, weak, homozygous-only | A D | anti-Jkb | Correct | anti-Jkb 1.00 | anti-Jkb | none |  |  |
| B4-01 | Anti-D, panel D | D | anti-D | Correct | anti-D 1.00, anti-C 0.63 | anti-C, anti-D | Warm |  |  |
| B4-02 | Anti-E, panel D | D | anti-E | Correct | anti-E 1.00, anti-Kpa 0.56 | anti-E | none |  |  |
| B4-03 | Anti-c, panel D | D | anti-c | Correct | anti-c 1.00, anti-f 0.90 | anti-c, anti-f | Warm |  |  |
| B4-04 | Anti-e, panel D | D | anti-e | Correct | anti-e 1.00, anti-C 0.51, anti-f 0.50 | anti-e | Warm |  |  |
| B4-05 | Anti-K, panel D | D | anti-K | Correct | anti-K 1.00 | anti-K | none |  |  |
| B4-06 | Anti-Fyb, panel D | D | anti-Fyb | Correct | anti-Fyb 1.00 | anti-Fyb | Warm |  |  |
| B4-07 | Anti-Jka, panel D | D | anti-Jka | Correct | anti-Jka 1.00, anti-S 0.66 | anti-Jka, anti-S | Warm |  |  |
| B4-08 | Anti-Jkb, panel D | D | anti-Jkb | Correct | anti-Jkb 1.00, anti-S 0.52 | anti-Jkb, anti-S | Warm |  |  |
| B4-09 | Anti-S, panel D | D | anti-S | Correct | anti-S 1.00 | anti-S | none |  |  |
| B4-10 | Anti-s, panel D | D | anti-s | Correct | anti-s 1.00, anti-D 0.75 | anti-s | Warm |  |  |
| B4-11 | Anti-M (cold), panel D | D | anti-M | Correct | anti-M 1.00, anti-P1 0.97 | anti-M | Cold |  |  |
| B4-12 | Anti-N (cold), panel D | D | anti-N | Correct | anti-N 1.00 | anti-N | Cold |  |  |
| B4-13 | Anti-Lea, panel D | D | anti-Lea | Correct | anti-Lea 1.00 | anti-Lea | none |  |  |
| B4-14 | Anti-Leb, panel D | D | anti-Leb | Correct | anti-Leb 1.00 | anti-Leb | Cold |  |  |
| B4-15 | Anti-P1, panel D | D | anti-P1 | Correct | anti-P1 1.00, anti-M 0.88, anti-S 0.60 | anti-P1 | Cold |  |  |
| B4-16 | Anti-c + anti-E, panel D | D | anti-c, anti-E | Correct | anti-c 1.00, anti-E 0.52, anti-f 0.51 | anti-c, anti-E, anti-f | Warm |  |  |
| B4-17 | Anti-K + anti-Fya, panel D | D | anti-K, anti-Fya | Correct | anti-Fya 1.00, anti-K 0.98, anti-N 0.66 | anti-Fya, anti-K, anti-N | Warm |  |  |
| B4-18 | Anti-E + anti-K | C D | anti-E, anti-K | Correct | anti-E 1.00, anti-K 1.00 | anti-E, anti-K | none |  |  |
| B4-19 | Anti-c + anti-E + anti-K, phenotype | C D | anti-c, anti-E, anti-K | Correct | anti-c 1.00, anti-K 0.98, anti-E 0.52, anti-f 0.51 | anti-c, anti-E, anti-f, anti-K | Warm |  |  |
| B4-20 | Daratumumab interference | A A:DTT | DttDestroyed pattern | Correct | none | none | Warm, AntiCD38, DttDestroyed |  |  |
| B4-21 | Daratumumab + anti-E | C C:DTT | anti-E | Correct | anti-E 0.99 | anti-E | Warm, AntiCD38, DttDestroyed |  |  |
| B4-22 | Daratumumab + anti-Jkb | A A:DTT | anti-Jkb | Correct | anti-Jkb 0.99, anti-E 0.54 | anti-E, anti-Jkb | Warm, Panreactive, HighPrevalence, AntiCD38, DttDestroyed |  |  |
| B4-23 | Anti-Fya + anti-Jka + anti-S | A C D | anti-Fya, anti-Jka, anti-S | Correct | anti-Jka 0.99, anti-Fya 0.98, anti-S 0.71, anti-Lea 0.70 | anti-Fya, anti-Jka, anti-Lea, anti-S | Warm |  |  |
| B4-24 | Anti-C + anti-E | A D | anti-C, anti-E | Correct | anti-C 1.00, anti-E 1.00 | anti-C, anti-E | Warm |  |  |
| B4-25 | Anti-D + anti-C + anti-E + anti-K | C D | anti-D, anti-C, anti-E, anti-K | Correct | anti-D 1.00, anti-C 0.96, anti-K 0.94, anti-E 0.92 | anti-C, anti-D, anti-E, anti-K | Warm |  |  |
| B4-26 | Anti-Fyb + anti-S, papain | D D:Papain | anti-Fyb, anti-S | Correct | anti-Fyb 0.98, anti-S 0.97, anti-Lea 0.60 | anti-Fyb, anti-Lea, anti-S | EnzymeDestroyed |  |  |
| B4-27 | Anti-Jkb + anti-M (IgG), ficin | D D:Ficin | anti-Jkb, anti-M | Partial | anti-M 1.00, anti-Jkb 0.99 | anti-Jkb | Warm, EnzymeDestroyed | found but does not meet the 3+3 rule: anti-M | anti-M: fewer than 3 nonreactive M-negative cells (2); 3+3 needs selected M-negative cells (panel limitation) |
| B4-28 | Anti-Lua + anti-K | A D | anti-Lua, anti-K | Correct | anti-K 1.00, anti-Lua 1.00 | anti-K, anti-Lua | none |  |  |
| B4-29 | Anti-E + anti-Leb | A D | anti-E, anti-Leb | Correct | anti-Leb 1.00, anti-E 0.94, anti-Fya 0.79 | anti-E, anti-Fya, anti-Leb | none |  |  |
| B4-30 | Anti-M (IgG) + anti-c | A C | anti-M, anti-c | Partial | anti-c 0.89, anti-Jka 0.65, anti-M 0.65, anti-f 0.56, anti-Fya 0.56 | none | Warm, Panreactive, HighPrevalence | found but does not meet the 3+3 rule: anti-M, anti-c | anti-M: fewer than 3 nonreactive M-negative cells (1); 3+3 needs selected M-negative cells (panel limitation) anti-c: fewer than 3 nonreactive c-negative cells (1); 3+3 needs selected c-negative cells (panel limitation) |
| B4-31 | Anti-e + anti-Jka | C D | anti-e, anti-Jka | Partial | anti-e 0.98, anti-Jka 0.79, anti-Fya 0.78, anti-f 0.71 | anti-e | Warm | found but does not meet the 3+3 rule: anti-Jka | anti-Jka: fewer than 3 nonreactive Jka-negative cells (2); 3+3 needs selected Jka-negative cells (panel limitation) |
| B4-32 | Warm autoantibody + anti-K | A C | anti-K, Autoantibody pattern | Partial | none | none | Warm, HTLA, Panreactive, Autoantibody | not named, but the Autoantibody pattern was reported: anti-K | anti-K: masked by a warm autoantibody reacting with every cell; an adsorbed (or prewarmed) aliquot is needed to see it |
| B4-33 | Anti-K, weak | D | anti-K | Correct | anti-K 1.00 | anti-K | none |  |  |
| B4-34 | No antibody, panel D | D | none | Correct | none | none | none |  |  |
| B5-01 | Passive anti-D (RhIG) + anti-C | A D | anti-D, anti-C | Correct | anti-D 1.00, anti-C 1.00, anti-Jsa 0.50 | anti-C, anti-D, anti-Jsa | Warm |  |  |
| B5-02 | Anti-D in a partial-D patient | A D | anti-D | Correct | anti-D 0.75, anti-Jsa 0.55, anti-C 0.51 | anti-C, anti-D, anti-Jsa | Warm |  |  |
| B5-03 | Anti-E, IgM only | A D | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B5-04 | Anti-M + anti-P1, cold | A D | anti-M, anti-P1 | Correct | anti-P1 1.00, anti-M 0.99 | anti-M, anti-P1 | Cold |  |  |
| B5-05 | Anti-Fya, papain | C C:Papain | anti-Fya | Correct | anti-Fya 1.00 | anti-Fya | EnzymeDestroyed |  |  |
| B5-06 | Anti-Jka + anti-E, ficin | D D:Ficin | anti-Jka, anti-E | Correct | anti-Jka 1.00, anti-E 0.99, anti-K 0.90, anti-S 0.55 | anti-E, anti-Jka, anti-K, anti-S | Warm, EnzymeResistant |  |  |
| B5-R01 | Random: anti-P1 + anti-K + anti-M | A | anti-P1, anti-K, anti-M | Partial | anti-Lea 0.52, anti-P1 0.52 | none | Cold | missing from the main list, found only in the phase-specific probabilities: anti-K (AHG 0.99), anti-M (IS 0.67) | anti-K: the leading suspect anti-Lea is not present (its antigen tracks the true ones), so the second pass set aside the wrong cells anti-M: the leading suspect anti-Lea is not present (its antigen tracks the true ones), so the second pass set aside the wrong cells anti-P1: fewer than 3 nonreactive P1-negative cells (0); 3+3 needs selected P1-negative cells (panel limitation) |
| B5-R02 | Random: anti-N + anti-Leb | B C | anti-N, anti-Leb | Partial | anti-Leb 0.96, anti-N 0.83, anti-Fyb 0.82 | none | Cold | found but does not meet the 3+3 rule: anti-N, anti-Leb | anti-N: fewer than 3 nonreactive N-negative cells (2); 3+3 needs selected N-negative cells (panel limitation) anti-Leb: fewer than 3 nonreactive Leb-negative cells (2); 3+3 needs selected Leb-negative cells (panel limitation) |
| B5-R03 | Random: anti-M + anti-E | C D | anti-M, anti-E | Correct | anti-M 1.00, anti-E 0.97 | anti-E, anti-M | none |  |  |
| B5-R04 | Random: anti-D | A D | anti-D | Correct | anti-D 1.00, anti-C 0.74, anti-Jsa 0.55 | anti-C, anti-D, anti-Jsa | Warm |  |  |
| B5-R05 | Random: anti-Fya + anti-K + anti-Cw | C D | anti-Fya, anti-K, anti-Cw | Partial | anti-Fya 1.00, anti-K 0.99, anti-Cw 0.94, anti-C 0.93 | anti-C, anti-Fya, anti-K | Warm, HTLA | found but does not meet the 3+3 rule: anti-Cw | anti-Cw: only 2 Cw+ cell(s) on the panel(s); 3+3 needs selected Cw+ cells (panel limitation, flagged Incomplete as it should be) |
| B5-R06 | Random: anti-K + anti-D | B | anti-K, anti-D | Partial | anti-D 0.99, anti-K 0.92 | anti-D | Warm, HTLA | found but does not meet the 3+3 rule: anti-K | anti-K: only 2 K+ cell(s) on the panel(s); 3+3 needs selected K+ cells (panel limitation, flagged Incomplete as it should be) |
| B5-R07 | Random: anti-K + anti-M | B | anti-K, anti-M | Partial | anti-M 0.93, anti-K 0.88, anti-Lea 0.52 | anti-Lea, anti-M | Cold | found but does not meet the 3+3 rule: anti-K | anti-K: only 2 K+ cell(s) on the panel(s); 3+3 needs selected K+ cells (panel limitation, flagged Incomplete as it should be) |
| B5-R08 | Random: anti-Jka + anti-D | B C | anti-Jka, anti-D | Correct | anti-Jka 1.00, anti-D 0.98, anti-S 0.78, anti-Fyb 0.75, anti-E 0.60, anti-K 0.54, anti-Lea 0.53 | anti-D, anti-E, anti-Fyb, anti-Jka, anti-K, anti-Lea, anti-S | Warm |  |  |
| B5-R09 | Random: anti-Lea + anti-S + anti-K | A B | anti-Lea, anti-S, anti-K | Correct | anti-S 1.00, anti-Lea 0.99, anti-K 0.61 | anti-K, anti-Lea, anti-S | none |  |  |
| B5-R10 | Random: anti-N + anti-Fyb | D | anti-N, anti-Fyb | Correct | anti-N 0.99, anti-Fyb 0.98 | anti-Fyb, anti-N | none |  |  |
| B5-R11 | Random: anti-Leb + anti-E | A D | anti-Leb, anti-E | Correct | anti-Leb 1.00, anti-E 0.94, anti-Fya 0.79 | anti-E, anti-Fya, anti-Leb | none |  |  |
| B5-R12 | Random: anti-K + anti-M | C | anti-K, anti-M | Partial | anti-M 0.95, anti-K 0.92, anti-Jka 0.83, anti-C 0.53 | none | none | found but does not meet the 3+3 rule: anti-K, anti-M | anti-K: fewer than 3 nonreactive K-negative cells (2); 3+3 needs selected K-negative cells (panel limitation) anti-M: fewer than 3 nonreactive M-negative cells (2); 3+3 needs selected M-negative cells (panel limitation) |
| B5-R13 | Random: anti-D + anti-P1 | C | anti-D, anti-P1 | Partial | anti-P1 0.86, anti-D 0.57, anti-e 0.56, anti-Fyb 0.55, anti-Jkb 0.54 | none | none | found but does not meet the 3+3 rule: anti-D, anti-P1 | anti-D: fewer than 3 nonreactive D-negative cells (1); 3+3 needs selected D-negative cells (panel limitation) anti-P1: fewer than 3 nonreactive P1-negative cells (1); 3+3 needs selected P1-negative cells (panel limitation) |
| B5-R14 | Random: anti-E | A C | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B5-R15 | Random: anti-K + anti-P1 + anti-E | C | anti-K, anti-P1, anti-E | Partial | anti-P1 0.86, anti-E 0.52, anti-K 0.52, anti-s 0.51, anti-c 0.50, anti-Leb 0.49, anti-Jkb 0.48 | none | none | found but does not meet the 3+3 rule: anti-K, anti-P1, anti-E | anti-K: fewer than 3 nonreactive K-negative cells (1); 3+3 needs selected K-negative cells (panel limitation) anti-P1: fewer than 3 nonreactive P1-negative cells (1); 3+3 needs selected P1-negative cells (panel limitation) anti-E: fewer than 3 nonreactive E-negative cells (1); 3+3 needs selected E-negative cells (panel limitation) |
| B5-R16 | Random: anti-E + anti-K + anti-c | B C | anti-E, anti-K, anti-c | Correct | anti-K 0.95, anti-c 0.94, anti-E 0.79, anti-f 0.78 | anti-c, anti-E, anti-f, anti-K | Warm, HTLA |  |  |
| B5-R17 | Random: anti-Jka | C | anti-Jka | Correct | anti-Jka 1.00, anti-S 0.61 | anti-Jka, anti-S | Warm |  |  |
| B5-R18 | Random: anti-c | A B | anti-c | Correct | anti-c 1.00, anti-E 0.54, anti-f 0.53 | anti-c, anti-E, anti-f | Warm |  |  |
| B5-R19 | Random: anti-K + anti-E | B | anti-K, anti-E | Partial | anti-E 0.99, anti-K 0.95, anti-S 0.94 | anti-E | none | found but does not meet the 3+3 rule: anti-K | anti-K: only 2 K+ cell(s) on the panel(s); 3+3 needs selected K+ cells (panel limitation, flagged Incomplete as it should be) |
| B5-R20 | Random: anti-Fyb | A | anti-Fyb | Correct | anti-Fyb 1.00, anti-Lea 0.61 | anti-Fyb, anti-Lea | Warm |  |  |
| B5-R21 | Random: anti-D + anti-K | A | anti-D, anti-K | Partial | anti-D 0.99, anti-K 0.92, anti-C 0.58 | anti-C, anti-D | Warm, HTLA | found but does not meet the 3+3 rule: anti-K | anti-K: only 2 K+ cell(s) on the panel(s); 3+3 needs selected K+ cells (panel limitation, flagged Incomplete as it should be) |
| B5-R22 | Random: anti-C | A D | anti-C | Correct | anti-C 1.00, anti-Cw 0.55 | anti-C | none |  |  |
| B5-R23 | Random: anti-P1 | A C | anti-P1 | Correct | anti-P1 1.00 | anti-P1 | Cold |  |  |
| B5-R24 | Random: anti-E | A | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B5-R25 | Random: anti-D | A D | anti-D | Correct | anti-D 1.00, anti-C 0.74, anti-Jsa 0.55 | anti-C, anti-D, anti-Jsa | Warm |  |  |
| B5-R26 | Random: anti-S + anti-Lea | D | anti-S, anti-Lea | Correct | anti-S 1.00, anti-Lea 0.98 | anti-Lea, anti-S | none |  |  |
| B5-R27 | Random: anti-Jkb + anti-D | C D | anti-Jkb, anti-D | Correct | anti-Jkb 1.00, anti-D 1.00, anti-C 0.68, anti-Lea 0.59 | anti-C, anti-D, anti-Jkb, anti-Lea | Warm |  |  |
| B5-R28 | Random: anti-D + anti-K | A C | anti-D, anti-K | Correct | anti-D 1.00, anti-K 0.99, anti-C 0.61 | anti-C, anti-D, anti-K | Warm |  |  |
| B5-R29 | Random: anti-D | A | anti-D | Correct | anti-D 1.00, anti-C 0.70 | anti-C, anti-D | none |  |  |
| B5-R30 | Random: anti-Fya + anti-K + anti-Jka | A C | anti-Fya, anti-K, anti-Jka | Miss | anti-Jka 0.98, anti-C 0.88, anti-Fya 0.86, anti-Leb 0.85 | anti-C, anti-Fya, anti-Jka, anti-Leb | Warm | not suspected: anti-K | anti-K: 13 reactive K-negative cells come from Fya/Jka; after anti-Jka was set aside the 8 remaining cells did not single out K (1 carry it alone) anti-C: C is on 8 of 19 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage |
| B5-R31 | Random: anti-N + anti-Fya + anti-Jka | D | anti-N, anti-Fya, anti-Jka | Partial | anti-Fya 0.52, anti-Jka 0.52, anti-N 0.52 | none | none | found but does not meet the 3+3 rule: anti-N, anti-Fya, anti-Jka | anti-N: fewer than 3 nonreactive N-negative cells (0); 3+3 needs selected N-negative cells (panel limitation) anti-Fya: fewer than 3 nonreactive Fya-negative cells (0); 3+3 needs selected Fya-negative cells (panel limitation) anti-Jka: fewer than 3 nonreactive Jka-negative cells (0); 3+3 needs selected Jka-negative cells (panel limitation) |
| B5-R32 | Random: anti-E | A C | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B5-R33 | Random: anti-D + anti-Fya + anti-Fyb | A | anti-D, anti-Fya, anti-Fyb | Miss | none | none | Warm, Panreactive, HighPrevalence | not suspected: anti-D, anti-Fya, anti-Fyb | anti-D: nothing scored high enough to lead, so the second pass had no starting point (6 reactive D-negative cells from Fya/Fyb) anti-Fya: nothing scored high enough to lead, so the second pass had no starting point (5 reactive Fya-negative cells from D/Fyb) anti-Fyb: nothing scored high enough to lead, so the second pass had no starting point (4 reactive Fyb-negative cells from D/Fya) |
| B5-R34 | Random: anti-E | B C | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B5-R35 | Random: anti-c + anti-E | A B | anti-c, anti-E | Correct | anti-c 1.00, anti-E 0.54, anti-f 0.53 | anti-c, anti-E, anti-f | Warm |  |  |
| B5-R36 | Random: anti-Leb | A B | anti-Leb | Correct | anti-Leb 1.00, anti-P1 0.99 | anti-Leb, anti-P1 | Cold |  |  |
| B5-R37 | Random: anti-E | A C | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B5-R38 | Random: anti-Fya + anti-E + anti-Jka | B | anti-Fya, anti-E, anti-Jka | Miss | anti-c 0.86, anti-f 0.76, anti-Jka 0.67, anti-M 0.67, anti-S 0.57 | none | Warm, Panreactive, HighPrevalence | not suspected: anti-Fya, anti-E | anti-Fya: the leading suspect anti-c is not present (its antigen tracks the true ones), so the second pass set aside the wrong cells anti-E: masked; every E+ cell also carries Fya/Jka, so its reactivity is fully explained by the other antibody (needs E+ cells negative for Fya/Jka, or patient phenotype) anti-Jka: fewer than 3 nonreactive Jka-negative cells (1); 3+3 needs selected Jka-negative cells (panel limitation) anti-c: c is on 9 of 10 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage anti-f: f is on 8 of 10 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage |
| B5-R39 | Random: anti-K + anti-Leb + anti-Jka | B | anti-K, anti-Leb, anti-Jka | Miss | anti-Jka 0.52, anti-Leb 0.52 | none | none | not suspected: anti-K | anti-K: masked; every K+ cell also carries Leb/Jka, so its reactivity is fully explained by the other antibody (needs K+ cells negative for Leb/Jka, or patient phenotype) anti-Leb: fewer than 3 nonreactive Leb-negative cells (0); 3+3 needs selected Leb-negative cells (panel limitation) anti-Jka: fewer than 3 nonreactive Jka-negative cells (0); 3+3 needs selected Jka-negative cells (panel limitation) |
| B5-R40 | Random: anti-Jka | B | anti-Jka | Correct | anti-Jka 1.00, anti-S 0.92, anti-E 0.61, anti-Lea 0.60 | anti-E, anti-Jka, anti-Lea, anti-S | Warm |  |  |
| B5-R41 | Random: anti-E | A B | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B5-R42 | Random: anti-Jka + anti-E | A D | anti-Jka, anti-E | Correct | anti-Jka 1.00, anti-E 0.99 | anti-E, anti-Jka | Warm |  |  |
| B5-R43 | Random: anti-M + anti-C | A | anti-M, anti-C | Correct | anti-M 0.99, anti-C 0.89 | anti-C, anti-M | none |  |  |
| B5-R44 | Random: anti-Jkb | B D | anti-Jkb | Correct | anti-Jkb 1.00 | anti-Jkb | Warm, HTLA |  |  |
| B5-R45 | Random: anti-P1 + anti-K | A | anti-P1, anti-K | Partial | anti-P1 0.76, anti-K 0.76, anti-Jka 0.75, anti-Fya 0.74, anti-Leb 0.67 | none | Cold | found but does not meet the 3+3 rule: anti-P1, anti-K | anti-P1: fewer than 3 nonreactive P1-negative cells (1); 3+3 needs selected P1-negative cells (panel limitation) anti-K: only 2 K+ cell(s) on the panel(s); 3+3 needs selected K+ cells (panel limitation, flagged Incomplete as it should be) |
| B5-R46 | Random: anti-E | A D | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B5-R47 | Random: anti-Jka | B | anti-Jka | Correct | anti-Jka 1.00, anti-S 0.92, anti-E 0.61, anti-Lea 0.60 | anti-E, anti-Jka, anti-Lea, anti-S | Warm |  |  |
| B5-R48 | Random: anti-S | C | anti-S | Correct | anti-S 1.00 | anti-S | none |  |  |
| B5-R49 | Random: anti-K | A C | anti-K | Correct | anti-K 1.00 | anti-K | none |  |  |
| B5-R50 | Random: anti-D + anti-K | B C | anti-D, anti-K | Correct | anti-D 1.00, anti-K 0.99, anti-C 0.51 | anti-C, anti-D, anti-K | Warm |  |  |
| B5-R51 | Random: anti-E + anti-Fya | C D | anti-E, anti-Fya | Correct | anti-Fya 1.00, anti-E 1.00, anti-K 0.50 | anti-E, anti-Fya, anti-K | Warm |  |  |
| B5-R52 | Random: anti-E | A | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B5-R53 | Random: anti-Jka + anti-K | C | anti-Jka, anti-K | Correct | anti-Jka 0.99, anti-K 0.64, anti-C 0.63 | anti-C, anti-Jka, anti-K | Warm |  |  |
| B5-R54 | Random: anti-Jka + anti-E | C | anti-Jka, anti-E | Correct | anti-Jka 0.93, anti-E 0.88, anti-S 0.75, anti-Lea 0.52 | anti-E, anti-Jka, anti-Lea, anti-S | Warm |  |  |
| B5-R55 | Random: anti-E | A C | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B5-R56 | Random: anti-E + anti-K + anti-D | B D | anti-E, anti-K, anti-D | Correct | anti-D 1.00, anti-K 0.99, anti-E 0.97 | anti-D, anti-E, anti-K | Warm |  |  |
| B5-R57 | Random: anti-E + anti-Jka | D | anti-E, anti-Jka | Correct | anti-Jka 1.00, anti-E 0.90, anti-K 0.89, anti-S 0.55 | anti-E, anti-Jka, anti-K, anti-S | Warm |  |  |
| B5-R58 | Random: anti-E | C D | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B5-R59 | Random: anti-M + anti-E | B D | anti-M, anti-E | Correct | anti-M 1.00, anti-E 0.95 | anti-E, anti-M | none |  |  |
| B5-R60 | Random: anti-K | A | anti-K | Correct | anti-K 0.99 | anti-K | LowFrequency |  |  |
| B6-R01 | Random: anti-K | A B C | anti-K | Correct | anti-K 1.00 | anti-K | none |  |  |
| B6-R02 | Random: anti-K + anti-D | C D | anti-K, anti-D | Correct | anti-D 1.00, anti-K 1.00, anti-C 0.59 | anti-C, anti-D, anti-K | Warm |  |  |
| B6-R03 | Random: anti-e | A | anti-e | Partial | anti-e 0.97, anti-f 0.67, anti-M 0.67, anti-Fya 0.57 | none | Warm, Panreactive, HighPrevalence | found but does not meet the 3+3 rule: anti-e | anti-e: fewer than 3 nonreactive e-negative cells (1); 3+3 needs selected e-negative cells (panel limitation) |
| B6-R04 | Random: anti-Kpa + anti-K | B C D | anti-Kpa, anti-K | Partial | anti-Kpa 0.98, anti-K 0.96 | anti-K | none | found but does not meet the 3+3 rule: anti-Kpa | anti-Kpa: only 1 Kpa+ cell(s) on the panel(s); 3+3 needs selected Kpa+ cells (panel limitation, flagged Incomplete as it should be) |
| B6-R05 | Random: anti-e + anti-S | D | anti-e, anti-S | Miss | anti-e 0.90, anti-Xga 0.74, anti-f 0.67, anti-Jka 0.67, anti-Fya 0.52 | none | Warm, HTLA, Panreactive, HighPrevalence | not suspected: anti-S | anti-S: once anti-e is set aside only 2 cell(s) remain, too few for the second pass to score S anti-e: fewer than 3 nonreactive e-negative cells (1); 3+3 needs selected e-negative cells (panel limitation) |
| B6-R06 | Random: anti-c | A B | anti-c | Correct | anti-c 1.00, anti-E 0.54, anti-f 0.53 | anti-c, anti-E, anti-f | Warm |  |  |
| B6-R07 | Random: anti-E | B D | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B6-R08 | Random: anti-c + anti-K | B | anti-c, anti-K | Miss | anti-c 0.99, anti-f 0.92 | anti-c | Warm, HTLA | not suspected: anti-K | anti-K: masked; every K+ cell also carries c, so its reactivity is fully explained by the other antibody (needs K+ cells negative for c, or patient phenotype) |
| B6-R09 | Random: anti-K + anti-c | A B D | anti-K, anti-c | Correct | anti-c 0.98, anti-K 0.98, anti-E 0.54, anti-f 0.53 | anti-c, anti-E, anti-f, anti-K | Warm |  |  |
| B6-R10 | Random: anti-C + anti-E | A B C | anti-C, anti-E | Correct | anti-C 1.00, anti-E 1.00 | anti-C, anti-E | Warm |  |  |
| B6-R11 | Random: anti-K | B C D | anti-K | Correct | anti-K 1.00 | anti-K | none |  |  |
| B6-R12 | Random: anti-K + anti-Jkb | A B D | anti-K, anti-Jkb | Correct | anti-Jkb 1.00, anti-K 1.00 | anti-Jkb, anti-K | Warm, HTLA |  |  |
| B6-R13 | Random: anti-K | A B D | anti-K | Correct | anti-K 1.00 | anti-K | none |  |  |
| B6-R14 | Random: anti-D + anti-E + anti-K | C D | anti-D, anti-E, anti-K | Correct | anti-D 1.00, anti-K 0.99, anti-E 0.98 | anti-D, anti-E, anti-K | Warm |  |  |
| B6-R15 | Random: anti-Lea + anti-K | C | anti-Lea, anti-K | Correct | anti-Lea 0.99, anti-K 0.96, anti-C 0.73 | anti-C, anti-K, anti-Lea | none |  |  |
| B6-R16 | Random: anti-C | A B D | anti-C | Correct | anti-C 1.00, anti-Cw 0.61 | anti-C, anti-Cw | none |  |  |
| B6-R17 | Random: anti-Fya | D | anti-Fya | Correct | anti-Fya 1.00 | anti-Fya | Warm, HTLA |  |  |
| B6-R18 | Random: anti-E + anti-P1 | C D | anti-E, anti-P1 | Correct | anti-P1 1.00, anti-E 0.88, anti-M 0.87 | anti-E, anti-P1 | Cold |  |  |
| B6-R19 | Random: anti-Jkb | B C D | anti-Jkb | Correct | anti-Jkb 1.00 | anti-Jkb | Warm, HTLA |  |  |
| B6-R20 | Random: anti-Fyb | A B C | anti-Fyb | Correct | anti-Fyb 1.00, anti-K 0.50 | anti-Fyb, anti-K | Warm |  |  |
| B6-R21 | Random: anti-c | A B C | anti-c | Correct | anti-c 1.00, anti-E 0.53, anti-f 0.52 | anti-c, anti-E, anti-f | Warm |  |  |
| B6-R22 | Random: anti-c | B C | anti-c | Correct | anti-c 1.00, anti-f 0.88 | anti-c, anti-f | Warm |  |  |
| B6-R23 | Random: anti-c | B D | anti-c | Correct | anti-c 1.00, anti-E 0.54, anti-f 0.53 | anti-c, anti-E, anti-f | Warm |  |  |
| B6-R24 | Random: anti-K | C | anti-K | Correct | anti-K 1.00 | anti-K | none |  |  |
| B6-R25 | Random: anti-K | A B C | anti-K | Correct | anti-K 1.00 | anti-K | none |  |  |
| B6-R26 | Random: anti-S | A B D | anti-S | Correct | anti-S 1.00, anti-K 0.51 | anti-K, anti-S | none |  |  |
| B6-R27 | Random: anti-Jkb + anti-E | B | anti-Jkb, anti-E | Partial | anti-Jkb 0.84, anti-E 0.84, anti-P1 0.83, anti-Leb 0.82, anti-N 0.64 | anti-P1 | Warm | found but does not meet the 3+3 rule: anti-Jkb, anti-E | anti-Jkb: fewer than 3 nonreactive Jkb-negative cells (2); 3+3 needs selected Jkb-negative cells (panel limitation) anti-E: fewer than 3 nonreactive E-negative cells (2); 3+3 needs selected E-negative cells (panel limitation) |
| B6-R28 | Random: anti-E + anti-Jka | D | anti-E, anti-Jka | Correct | anti-Jka 1.00, anti-E 0.90, anti-K 0.89, anti-S 0.55 | anti-E, anti-Jka, anti-K, anti-S | Warm, HTLA |  |  |
| B6-R29 | Random: anti-E | A C D | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B6-R30 | Random: anti-Leb + anti-Kpa | A B D | anti-Leb, anti-Kpa | Partial | anti-Leb 0.99, anti-Kpa 0.96 | anti-Leb | Cold | found but does not meet the 3+3 rule: anti-Kpa | anti-Kpa: only 2 Kpa+ cell(s) on the panel(s); 3+3 needs selected Kpa+ cells (panel limitation, flagged Incomplete as it should be) |
| B6-R31 | Random: anti-Lea + anti-E + anti-Fya | B | anti-Lea, anti-E, anti-Fya | Correct | anti-Fya 0.95, anti-E 0.84, anti-Lea 0.84, anti-Jka 0.75 | anti-E, anti-Fya, anti-Lea | none |  |  |
| B6-R32 | Random: anti-Jkb | A B D | anti-Jkb | Correct | anti-Jkb 1.00 | anti-Jkb | Warm |  |  |
| B6-R33 | Random: anti-K | B | anti-K | Correct | anti-K 1.00, anti-E 0.51 | anti-K | LowFrequency |  |  |
| B6-R34 | Random: anti-S + anti-E | D | anti-S, anti-E | Correct | anti-S 1.00, anti-E 0.98 | anti-E, anti-S | Warm |  |  |
| B6-R35 | Random: anti-C + anti-K | B C | anti-C, anti-K | Correct | anti-K 1.00, anti-C 1.00 | anti-C, anti-K | Warm |  |  |
| B6-R36 | Random: anti-E | A B D | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B6-R37 | Random: anti-D + anti-Lea | A | anti-D, anti-Lea | Correct | anti-D 0.99, anti-Lea 0.97 | anti-D, anti-Lea | none |  |  |
| B6-R38 | Random: anti-E + anti-Jka | A B C | anti-E, anti-Jka | Correct | anti-E 1.00, anti-Jka 1.00 | anti-E, anti-Jka | Warm |  |  |
| B6-R39 | Random: anti-C + anti-S | C | anti-C, anti-S | Correct | anti-C 0.90, anti-S 0.83, anti-Fyb 0.82, anti-Lea 0.61 | anti-C, anti-Fyb, anti-Lea, anti-S | Warm |  |  |
| B6-R40 | Random: anti-Lea | A C D | anti-Lea | Correct | anti-Lea 1.00 | anti-Lea | none |  |  |
| B6-R41 | Random: anti-E + anti-K | B D | anti-E, anti-K | Correct | anti-K 1.00, anti-E 1.00 | anti-E, anti-K | none |  |  |
| B6-R42 | Random: anti-E + anti-D | B | anti-E, anti-D | Correct | anti-D 1.00, anti-E 0.92, anti-S 0.88 | anti-D, anti-E, anti-S | Warm |  |  |
| B6-R43 | Random: anti-c + anti-E | A B D | anti-c, anti-E | Correct | anti-c 1.00, anti-E 0.60, anti-f 0.59 | anti-c, anti-E, anti-f | Warm |  |  |
| B6-R44 | Random: anti-Jka + anti-D + anti-C | B C | anti-Jka, anti-D, anti-C | Correct | anti-D 0.96, anti-Jka 0.93, anti-C 0.88, anti-S 0.74, anti-Fyb 0.64, anti-E 0.54 | anti-C, anti-D, anti-E, anti-Jka, anti-S | Warm |  |  |
| B6-R45 | Random: anti-M | B | anti-M | Correct | anti-M 1.00, anti-Lea 0.61 | anti-Lea, anti-M | Cold |  |  |
| B6-R46 | Random: anti-Lea | B D | anti-Lea | Correct | anti-Lea 1.00 | anti-Lea | none |  |  |
| B6-R47 | Random: anti-E + anti-K + anti-Lea | D | anti-E, anti-K, anti-Lea | Correct | anti-K 0.98, anti-Lea 0.98, anti-E 0.93 | anti-E, anti-K, anti-Lea | none |  |  |
| B6-R48 | Random: anti-E | C D | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B6-R49 | Random: anti-D + anti-K + anti-Jka | A B D | anti-D, anti-K, anti-Jka | Partial | anti-D 1.00, anti-Jka 1.00, anti-C 0.62, anti-K 0.59 | anti-C, anti-D, anti-Jka, anti-K | Warm | ranked above the true antibody: anti-C | anti-C: C is on 11 of 28 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage |
| B6-R50 | Random: anti-c + anti-E + anti-Fyb | B C | anti-c, anti-E, anti-Fyb | Miss | anti-P1 0.84, anti-c 0.80, anti-s 0.79, anti-Leb 0.70, anti-N 0.70, anti-Fyb 0.62, anti-f 0.61, anti-Jkb 0.61 | none | Warm, Panreactive, HighPrevalence | not suspected: anti-E | anti-E: the leading suspect anti-P1 is not present (its antigen tracks the true ones), so the second pass set aside the wrong cells anti-c: fewer than 3 nonreactive c-negative cells (1); 3+3 needs selected c-negative cells (panel limitation) anti-Fyb: fewer than 3 nonreactive Fyb-negative cells (1); 3+3 needs selected Fyb-negative cells (panel limitation) anti-Leb: Leb is on 15 of 21 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage anti-N: N is on 15 of 21 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage anti-P1: P1 is on 18 of 21 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage anti-s: s is on 17 of 21 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage |
| B6-R51 | Random: anti-K | A B C | anti-K | Correct | anti-K 1.00 | anti-K | none |  |  |
| B6-R52 | Random: anti-E + anti-Lea | A B C | anti-E, anti-Lea | Correct | anti-E 1.00, anti-Lea 1.00 | anti-E, anti-Lea | none |  |  |
| B6-R53 | Random: anti-Fyb | C D | anti-Fyb | Correct | anti-Fyb 1.00 | anti-Fyb | Warm, HTLA |  |  |
| B6-R54 | Random: anti-K + anti-E | B D | anti-K, anti-E | Correct | anti-K 1.00, anti-E 1.00 | anti-E, anti-K | none |  |  |
| B6-R55 | Random: anti-E + anti-Jka | B D | anti-E, anti-Jka | Correct | anti-Jka 1.00, anti-E 0.94, anti-S 0.81, anti-K 0.64 | anti-E, anti-Jka, anti-K, anti-S | Warm, HTLA |  |  |
| B6-R56 | Random: anti-E | C D | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B6-R57 | Random: anti-P1 | B C D | anti-P1 | Correct | anti-P1 1.00 | anti-P1 | Cold |  |  |
| B6-R58 | Random: anti-Leb + anti-K + anti-Jkb | B C D | anti-Leb, anti-K, anti-Jkb | Correct | anti-Leb 1.00, anti-Jkb 1.00, anti-K 0.93, anti-N 0.65 | anti-Jkb, anti-K, anti-Leb, anti-N | MixedPhase |  |  |
| B6-R59 | Random: anti-K | C | anti-K | Correct | anti-K 1.00 | anti-K | none |  |  |
| B6-R60 | Random: anti-N | A C D | anti-N | Correct | anti-N 1.00 | anti-N | Cold |  |  |
| B7-R01 | Random: anti-Fya + anti-Jka + anti-E | B C D | anti-Fya, anti-Jka, anti-E | Correct | anti-Jka 1.00, anti-Fya 0.98, anti-E 0.97, anti-S 0.73, anti-Lea 0.53 | anti-E, anti-Fya, anti-Jka, anti-Lea, anti-S | Warm, HTLA |  |  |
| B7-R02 | Random: anti-Fya | C D C:Ficin | anti-Fya | Correct | anti-Fya 1.00 | anti-Fya | EnzymeDestroyed |  |  |
| B7-R03 | Random: anti-K | A C A:Ficin | anti-K | Correct | anti-K 1.00 | anti-K | EnzymeIncomplete |  |  |
| B7-R04 | Random: anti-N | B D B:Ficin | anti-N | Correct | anti-N 1.00 | anti-N | EnzymeDestroyed |  |  |
| B7-R05 | Random: anti-E | A B C | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B7-R06 | Random: anti-S + anti-c | A B C | anti-S, anti-c | Correct | anti-c 0.93, anti-S 0.70, anti-Jka 0.69, anti-M 0.68, anti-Fya 0.53, anti-E 0.50, anti-f 0.49 | anti-c, anti-E, anti-f, anti-Jka, anti-S | Warm |  |  |
| B7-R07 | Random: anti-C + anti-D + anti-K | A B D | anti-C, anti-D, anti-K | Correct | anti-C 1.00, anti-D 1.00, anti-K 1.00 | anti-C, anti-D, anti-K | Warm |  |  |
| B7-R08 | Random: anti-E | B C B:Ficin | anti-E | Correct | anti-E 1.00 | anti-E | EnzymeResistant |  |  |
| B7-R09 | Random: anti-K | B C D B:Ficin | anti-K | Correct | anti-K 1.00 | anti-K | EnzymeIncomplete |  |  |
| B7-R10 | Random: anti-e + anti-Jka | A C D | anti-e, anti-Jka | Partial | anti-e 0.99, anti-Jka 0.97, anti-Fya 0.67, anti-f 0.66 | anti-e | Warm | found but does not meet the 3+3 rule: anti-Jka | anti-Jka: fewer than 3 nonreactive Jka-negative cells (2); 3+3 needs selected Jka-negative cells (panel limitation) |
| B7-R11 | Random: anti-M + anti-E | A B D A:Ficin | anti-M, anti-E | Correct | anti-E 1.00, anti-M 1.00 | anti-E, anti-M | EnzymeDestroyed |  |  |
| B7-R12 | Random: anti-Lea | B C D B:Ficin | anti-Lea | Correct | anti-Lea 1.00 | anti-Lea | EnzymeResistant |  |  |
| B7-R13 | Random: anti-E | B C B:Ficin | anti-E | Correct | anti-E 1.00 | anti-E | EnzymeResistant |  |  |
| B7-R14 | Random: anti-K + anti-c | A D | anti-K, anti-c | Correct | anti-c 0.95, anti-K 0.95, anti-f 0.85 | anti-c, anti-f, anti-K | Warm |  |  |
| B7-R15 | Random: anti-Jka + anti-Fya | A B D | anti-Jka, anti-Fya | Correct | anti-Jka 1.00, anti-Fya 1.00, anti-S 0.58 | anti-Fya, anti-Jka, anti-S | Warm |  |  |
| B7-R16 | Random: anti-Kpa | B C D B:Ficin | anti-Kpa | Partial | anti-Kpa 1.00 | none | LowFrequency, EnzymeIncomplete | found but does not meet the 3+3 rule: anti-Kpa | anti-Kpa: only 1 Kpa+ cell(s) on the panel(s); 3+3 needs selected Kpa+ cells (panel limitation, flagged Incomplete as it should be) |
| B7-R17 | Random: anti-E | A D A:Ficin | anti-E | Correct | anti-E 1.00 | anti-E | EnzymeResistant |  |  |
| B7-R18 | Random: anti-Lea | A B D A:Ficin | anti-Lea | Correct | anti-Lea 1.00, anti-K 0.71, anti-Kpa 0.71 | anti-K, anti-Lea | EnzymeResistant |  |  |
| B7-R19 | Random: anti-K + anti-E | B C D B:Ficin | anti-K, anti-E | Correct | anti-E 1.00, anti-K 1.00 | anti-E, anti-K | EnzymeResistant |  |  |
| B7-R20 | Random: anti-Fya | A D A:Ficin | anti-Fya | Correct | anti-Fya 1.00 | anti-Fya | EnzymeDestroyed |  |  |
| B7-R21 | Random: anti-Jka | A C D | anti-Jka | Correct | anti-Jka 1.00 | anti-Jka | Warm |  |  |
| B7-R22 | Random: anti-P1 | B D B:Ficin | anti-P1 | Correct | anti-P1 1.00 | anti-P1 | Cold, EnzymeResistant |  |  |
| B7-R23 | Random: anti-Fyb + anti-Fya + anti-Leb | A D A:Ficin | anti-Fyb, anti-Fya, anti-Leb | Partial | anti-Leb 0.94, anti-Fyb 0.91, anti-E 0.63, anti-Cw 0.52, anti-Lea 0.51, anti-Fya 0.50, anti-S 0.49 | anti-E | Panreactive, HighPrevalence, EnzymeDestroyed | ranked above the true antibody: anti-Cw, anti-E, anti-Lea; found but does not meet the 3+3 rule: anti-Fyb, anti-Fya, anti-Leb | anti-Fyb: fewer than 3 nonreactive Fyb-negative cells (2); 3+3 needs selected Fyb-negative cells (panel limitation) anti-Fya: fewer than 3 nonreactive Fya-negative cells (2); 3+3 needs selected Fya-negative cells (panel limitation) anti-Leb: fewer than 3 nonreactive Leb-negative cells (2); 3+3 needs selected Leb-negative cells (panel limitation) anti-Cw: Cw is on 2 of 23 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage anti-E: E is on 6 of 23 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage anti-Lea: Lea is on 7 of 23 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage |
| B7-R24 | Random: anti-Fya + anti-K + anti-M | C D C:Ficin | anti-Fya, anti-K, anti-M | Partial | anti-Fya 0.99, anti-M 0.91, anti-K 0.86, anti-Leb 0.65 | anti-K | EnzymeDestroyed | found but does not meet the 3+3 rule: anti-Fya, anti-M | anti-Fya: fewer than 3 nonreactive Fya-negative cells (1); 3+3 needs selected Fya-negative cells (panel limitation) anti-M: fewer than 3 nonreactive M-negative cells (1); 3+3 needs selected M-negative cells (panel limitation) |
| B7-R25 | Random: anti-C + anti-Jka | B D | anti-C, anti-Jka | Correct | anti-Jka 1.00, anti-C 0.99, anti-S 0.74 | anti-C, anti-Jka, anti-S | Warm, HTLA |  |  |
| B7-R26 | Random: anti-E | B C | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B7-R27 | Random: anti-K + anti-Jka | A C | anti-K, anti-Jka | Correct | anti-Jka 1.00, anti-K 0.64, anti-C 0.63 | anti-C, anti-Jka, anti-K | Warm |  |  |
| B7-R28 | Random: anti-E | B C D B:Ficin | anti-E | Correct | anti-E 1.00 | anti-E | EnzymeResistant |  |  |
| B7-R29 | Random: anti-e + anti-K | A C A:Ficin | anti-e, anti-K | Correct | anti-e 0.98, anti-K 0.90, anti-M 0.86, anti-C 0.59, anti-f 0.58 | anti-C, anti-e, anti-f, anti-K | Warm, EnzymeResistant |  |  |
| B7-R30 | Random: anti-K + anti-Lea | B C B:Ficin | anti-K, anti-Lea | Correct | anti-Lea 1.00, anti-K 0.89 | anti-K, anti-Lea | EnzymeResistant |  |  |
| B7-R31 | Random: anti-Lea + anti-M + anti-c | A B D A:Ficin | anti-Lea, anti-M, anti-c | Partial | anti-c 0.98, anti-M 0.96, anti-K 0.88, anti-Lea 0.52, anti-S 0.51, anti-f 0.50 | anti-c, anti-f, anti-K, anti-Lea | MixedPhase, EnzymeDestroyed | ranked above the true antibody: anti-K; found but does not meet the 3+3 rule: anti-M | anti-M: fewer than 3 nonreactive M-negative cells (2); 3+3 needs selected M-negative cells (panel limitation) anti-K: K is on 8 of 34 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage |
| B7-R32 | Random: anti-K | A B D A:Ficin | anti-K | Correct | anti-K 1.00 | anti-K | EnzymeIncomplete |  |  |
| B7-R33 | Random: anti-D + anti-M + anti-E | B C D | anti-D, anti-M, anti-E | Correct | anti-M 1.00, anti-D 1.00, anti-E 0.61, anti-Lea 0.60 | anti-D, anti-E, anti-Lea, anti-M | none |  |  |
| B7-R34 | Random: anti-M + anti-Jka | B C D | anti-M, anti-Jka | Correct | anti-Jka 1.00, anti-M 1.00, anti-S 0.71 | anti-Jka, anti-M, anti-S | none |  |  |
| B7-R35 | Random: anti-Fya + anti-c | B D | anti-Fya, anti-c | Partial | anti-c 0.99, anti-Fya 0.95, anti-S 0.63, anti-f 0.62 | anti-c | Warm | found but does not meet the 3+3 rule: anti-Fya | anti-Fya: fewer than 3 nonreactive Fya-negative cells (2); 3+3 needs selected Fya-negative cells (panel limitation) |
| B7-R36 | Random: anti-S | A B C A:Ficin | anti-S | Correct | anti-S 1.00, anti-K 0.57 | anti-K, anti-S | EnzymeDestroyed |  |  |
| B7-R37 | Random: anti-C + anti-Lea | A B C | anti-C, anti-Lea | Correct | anti-C 1.00, anti-Lea 1.00, anti-Cw 0.54 | anti-C, anti-Cw, anti-Lea | none |  |  |
| B7-R38 | Random: anti-Fyb + anti-c + anti-E | A D A:Ficin | anti-Fyb, anti-c, anti-E | Miss | anti-c 0.99, anti-Fyb 0.98, anti-N 0.79, anti-s 0.73, anti-f 0.72 | anti-c, anti-f | Warm, EnzymeDestroyed | not suspected: anti-E | anti-E: masked; every E+ cell also carries Fyb/c, so its reactivity is fully explained by the other antibody (needs E+ cells negative for Fyb/c, or patient phenotype) anti-Fyb: fewer than 3 nonreactive Fyb-negative cells (2); 3+3 needs selected Fyb-negative cells (panel limitation) |
| B7-R39 | Random: anti-S | B C D | anti-S | Correct | anti-S 1.00, anti-K 0.54 | anti-K, anti-S | none |  |  |
| B7-R40 | Random: anti-Cw + anti-E + anti-Fyb | B C D | anti-Cw, anti-E, anti-Fyb | Miss | anti-E 1.00, anti-Fyb 1.00, anti-K 0.54 | anti-E, anti-Fyb, anti-K | Warm | not suspected: anti-Cw | anti-Cw: masked; every Cw+ cell also carries E/Fyb, so its reactivity is fully explained by the other antibody (needs Cw+ cells negative for E/Fyb, or patient phenotype) |
| B7-R41 | Random: anti-M | A B | anti-M | Correct | anti-M 1.00 | anti-M | Cold |  |  |
| B7-R42 | Random: anti-Jka + anti-S + anti-E | A C D A:Ficin | anti-Jka, anti-S, anti-E | Correct | anti-S 1.00, anti-Jka 1.00, anti-E 0.94, anti-Lua 0.89 | anti-E, anti-Jka, anti-S | Warm, EnzymeDestroyed |  |  |
| B7-R43 | Random: anti-E + anti-K + anti-Fya | B D | anti-E, anti-K, anti-Fya | Correct | anti-Fya 1.00, anti-K 0.99, anti-E 0.95 | anti-E, anti-Fya, anti-K | Warm |  |  |
| B7-R44 | Random: anti-K + anti-E | B C B:Ficin | anti-K, anti-E | Correct | anti-E 1.00, anti-K 1.00 | anti-E, anti-K | EnzymeResistant |  |  |
| B7-R45 | Random: anti-c | A B D A:Ficin | anti-c | Correct | anti-c 1.00, anti-E 0.60, anti-f 0.59 | anti-c, anti-E, anti-f | Warm, HTLA, EnzymeResistant |  |  |
| B7-R46 | Random: anti-E | A C | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B7-R47 | Random: anti-D + anti-E | A B C | anti-D, anti-E | Correct | anti-D 1.00, anti-E 1.00, anti-C 0.61 | anti-C, anti-D, anti-E | Warm |  |  |
| B7-R48 | Random: anti-K + anti-E | B C D | anti-K, anti-E | Correct | anti-E 1.00, anti-K 1.00 | anti-E, anti-K | none |  |  |
| B7-R49 | Random: anti-Kpa + anti-E + anti-M | A B C A:Ficin | anti-Kpa, anti-E, anti-M | Partial | anti-M 1.00, anti-E 0.97, anti-Kpa 0.95 | anti-E, anti-M | EnzymeDestroyed | found but does not meet the 3+3 rule: anti-Kpa | anti-Kpa: only 1 Kpa+ cell(s) on the panel(s); 3+3 needs selected Kpa+ cells (panel limitation, flagged Incomplete as it should be) |
| B7-R50 | Random: anti-c + anti-Jka + anti-Leb | B C D B:Ficin | anti-c, anti-Jka, anti-Leb | Partial | anti-c 0.52, anti-Jka 0.52, anti-Leb 0.52, anti-P1 0.52 | none | MixedPhase, EnzymeResistant | found but does not meet the 3+3 rule: anti-c, anti-Jka, anti-Leb | anti-c: fewer than 3 nonreactive c-negative cells (0); 3+3 needs selected c-negative cells (panel limitation) anti-Jka: fewer than 3 nonreactive Jka-negative cells (0); 3+3 needs selected Jka-negative cells (panel limitation) anti-Leb: fewer than 3 nonreactive Leb-negative cells (0); 3+3 needs selected Leb-negative cells (panel limitation) |
| B7-R51 | Random: anti-Fya | A B A:Ficin | anti-Fya | Correct | anti-Fya 1.00, anti-Lua 0.52 | anti-Fya | EnzymeDestroyed |  |  |
| B7-R52 | Random: anti-E + anti-P1 | A B C A:Ficin | anti-E, anti-P1 | Correct | anti-P1 1.00, anti-E 0.94, anti-Leb 0.91 | anti-E, anti-Leb, anti-P1 | Cold, EnzymeResistant |  |  |
| B7-R53 | Random: anti-D | B D B:Ficin | anti-D | Correct | anti-D 1.00, anti-C 0.67 | anti-C, anti-D | Warm, EnzymeResistant |  |  |
| B7-R54 | Random: anti-Fya + anti-Jka | C D | anti-Fya, anti-Jka | Correct | anti-Jka 1.00, anti-Fya 1.00, anti-S 0.63 | anti-Fya, anti-Jka, anti-S | Warm |  |  |
| B7-R55 | Random: anti-c | A C | anti-c | Correct | anti-c 1.00, anti-f 0.85 | anti-c, anti-f | Warm |  |  |
| B7-R56 | Random: anti-E | A C | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B7-R57 | Random: anti-c | B D | anti-c | Correct | anti-c 1.00, anti-E 0.54, anti-f 0.53 | anti-c, anti-E, anti-f | Warm |  |  |
| B7-R58 | Random: anti-Fya | A B C | anti-Fya | Correct | anti-Fya 1.00 | anti-Fya | Warm |  |  |
| B7-R59 | Random: anti-Fyb + anti-C | A B C | anti-Fyb, anti-C | Correct | anti-C 1.00, anti-Fyb 1.00, anti-S 0.81, anti-Lea 0.67, anti-K 0.51 | anti-C, anti-Fyb, anti-K, anti-Lea, anti-S | Warm |  |  |
| B7-R60 | Random: anti-s | A C D A:Ficin | anti-s | Correct | anti-s 1.00, anti-K 0.60 | anti-K, anti-s | Warm, HTLA, EnzymeDestroyed |  |  |
| B8-R01 | Random: anti-Jkb + anti-K | B D | anti-Jkb, anti-K | Correct | anti-Jkb 1.00, anti-K 1.00 | anti-Jkb, anti-K | Warm |  |  |
| B8-R02 | Random: anti-S + anti-c + anti-E | C D | anti-S, anti-c, anti-E | Miss | anti-S 0.98, anti-c 0.93, anti-M 0.75, anti-Fya 0.54, anti-f 0.53 | anti-c, anti-f, anti-S | Warm | not suspected: anti-E | anti-E: masked; every E+ cell also carries S/c, so its reactivity is fully explained by the other antibody (needs E+ cells negative for S/c, or patient phenotype) |
| B8-R03 | Random: anti-s | A B | anti-s | Correct | anti-s 1.00 | anti-s | Warm |  |  |
| B8-R04 | Random: anti-Fya | D | anti-Fya | Correct | anti-Fya 1.00 | anti-Fya | Warm |  |  |
| B8-R05 | Random: anti-K + anti-Jka + anti-s | B | anti-K, anti-Jka, anti-s | Miss | anti-Jka 0.99, anti-S 0.81, anti-Fyb 0.73, anti-K 0.62, anti-D 0.60, anti-Jsb 0.50, anti-k 0.50, anti-Kpb 0.50, anti-Lub 0.50 | none | Warm, HTLA, Panreactive, HighPrevalence | not suspected: anti-s | anti-s: 3 reactive s-negative cells come from K/Jka; after anti-Jka was set aside the 4 remaining cells did not single out s (4 carry it alone) anti-K: only 2 K+ cell(s) on the panel(s); 3+3 needs selected K+ cells (panel limitation, flagged Incomplete as it should be) anti-Jka: fewer than 3 nonreactive Jka-negative cells (0); 3+3 needs selected Jka-negative cells (panel limitation) anti-Fyb: Fyb is on 7 of 11 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage anti-S: S is on 6 of 11 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage |
| B8-R06 | Random: anti-Jka | B | anti-Jka | Correct | anti-Jka 1.00, anti-S 0.92, anti-E 0.61, anti-Lea 0.60 | anti-E, anti-Jka, anti-Lea, anti-S | Warm |  |  |
| B8-R07 | Random: anti-Kpa + anti-K | D | anti-Kpa, anti-K | Partial | anti-Kpa 0.95, anti-K 0.90 | anti-K | none | found but does not meet the 3+3 rule: anti-Kpa | anti-Kpa: only 1 Kpa+ cell(s) on the panel(s); 3+3 needs selected Kpa+ cells (panel limitation, flagged Incomplete as it should be) |
| B8-R08 | Random: anti-D + anti-Jkb + anti-E | A C | anti-D, anti-Jkb, anti-E | Correct | anti-E 0.90, anti-D 0.88, anti-Jkb 0.85, anti-s 0.81, anti-Fya 0.69 | anti-D, anti-E, anti-Fya, anti-Jkb | Warm |  |  |
| B8-R09 | Random: anti-c | C D | anti-c | Correct | anti-c 1.00, anti-f 0.87 | anti-c, anti-f | Warm, HTLA |  |  |
| B8-R10 | Random: anti-Fya + anti-Jka | A B | anti-Fya, anti-Jka | Partial | anti-Fya 0.98, anti-Jka 0.94 | none | Warm, HTLA | found but does not meet the 3+3 rule: anti-Fya, anti-Jka | anti-Fya: fewer than 3 nonreactive Fya-negative cells (2); 3+3 needs selected Fya-negative cells (panel limitation) anti-Jka: fewer than 3 nonreactive Jka-negative cells (2); 3+3 needs selected Jka-negative cells (panel limitation) |
| B8-R11 | Random: anti-E | A C | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B8-R12 | Random: anti-D | C | anti-D | Correct | anti-D 1.00, anti-C 0.58 | anti-C, anti-D | Warm, HTLA |  |  |
| B8-R13 | Random: anti-K + anti-Fya + anti-E | C D | anti-K, anti-Fya, anti-E | Correct | anti-Fya 1.00, anti-K 0.99, anti-E 0.98, anti-N 0.70 | anti-E, anti-Fya, anti-K, anti-N | Warm |  |  |
| B8-R14 | Random: anti-Jka | D | anti-Jka | Correct | anti-Jka 1.00, anti-S 0.66 | anti-Jka, anti-S | Warm |  |  |
| B8-R15 | Random: anti-E + anti-K | B | anti-E, anti-K | Partial | anti-E 0.99, anti-K 0.95, anti-S 0.94 | anti-E | none | found but does not meet the 3+3 rule: anti-K | anti-K: only 2 K+ cell(s) on the panel(s); 3+3 needs selected K+ cells (panel limitation, flagged Incomplete as it should be) |
| B8-R16 | Random: anti-K + anti-E | B C | anti-K, anti-E | Correct | anti-E 1.00, anti-K 1.00 | anti-E, anti-K | none |  |  |
| B8-R17 | Random: anti-c | C | anti-c | Correct | anti-c 1.00, anti-f 0.75 | anti-c, anti-f | Warm, HTLA |  |  |
| B8-R18 | Random: anti-c + anti-Cw | A C | anti-c, anti-Cw | Partial | anti-c 0.95, anti-Cw 0.95, anti-S 0.57, anti-f 0.56 | anti-c, anti-f | Warm | found but does not meet the 3+3 rule: anti-Cw | anti-Cw: only 2 Cw+ cell(s) on the panel(s); 3+3 needs selected Cw+ cells (panel limitation, flagged Incomplete as it should be) |
| B8-R19 | Random: anti-Fya + anti-Fyb | B | anti-Fya, anti-Fyb | Miss | anti-Xga 0.86, anti-N 0.76, anti-Fyb 0.68 | none | Warm, HTLA, Panreactive, HighPrevalence | not suspected: anti-Fya | anti-Fya: the leading suspect anti-Xga is not present (its antigen tracks the true ones), so the second pass set aside the wrong cells anti-Fyb: fewer than 3 nonreactive Fyb-negative cells (1); 3+3 needs selected Fyb-negative cells (panel limitation) anti-N: N is on 8 of 10 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage anti-Xga: Xga is on 8 of 10 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage |
| B8-R20 | Random: anti-K + anti-E + anti-Fyb | A B | anti-K, anti-E, anti-Fyb | Correct | anti-Fyb 1.00, anti-E 0.97, anti-K 0.54 | anti-E, anti-Fyb, anti-K | Warm |  |  |
| B8-R21 | Random: anti-D | B D | anti-D | Correct | anti-D 1.00, anti-C 0.67 | anti-C, anti-D | Warm |  |  |
| B8-R22 | Random: anti-Jka | B D | anti-Jka | Correct | anti-Jka 1.00, anti-S 0.84, anti-K 0.52 | anti-Jka, anti-K, anti-S | Warm |  |  |
| B8-R23 | Random: anti-E + anti-Fya | C | anti-E, anti-Fya | Correct | anti-Fya 1.00, anti-E 0.96 | anti-E, anti-Fya | Warm |  |  |
| B8-R24 | Random: anti-D + anti-Jka + anti-M | A | anti-D, anti-Jka, anti-M | Partial | anti-D 0.52, anti-Jka 0.52, anti-M 0.52 | none | none | found but does not meet the 3+3 rule: anti-D, anti-Jka, anti-M | anti-D: fewer than 3 nonreactive D-negative cells (0); 3+3 needs selected D-negative cells (panel limitation) anti-Jka: fewer than 3 nonreactive Jka-negative cells (0); 3+3 needs selected Jka-negative cells (panel limitation) anti-M: fewer than 3 nonreactive M-negative cells (0); 3+3 needs selected M-negative cells (panel limitation) |
| B8-R25 | Random: anti-e + anti-K | C | anti-e, anti-K | Partial | anti-e 0.92, anti-K 0.83, anti-C 0.53, anti-f 0.52 | none | Warm | found but does not meet the 3+3 rule: anti-e, anti-K | anti-e: fewer than 3 nonreactive e-negative cells (2); 3+3 needs selected e-negative cells (panel limitation) anti-K: fewer than 3 nonreactive K-negative cells (2); 3+3 needs selected K-negative cells (panel limitation) |
| B8-R26 | Random: anti-Fya | A | anti-Fya | Correct | anti-Fya 1.00, anti-C 0.58 | anti-C, anti-Fya | Warm |  |  |
| B8-R27 | Random: anti-e + anti-Cw | B D | anti-e, anti-Cw | Miss | anti-e 1.00, anti-C 0.53, anti-f 0.52 | anti-C, anti-e, anti-f | Warm | not suspected: anti-Cw | anti-Cw: masked; every Cw+ cell also carries e, so its reactivity is fully explained by the other antibody (needs Cw+ cells negative for e, or patient phenotype) |
| B8-R28 | Random: anti-P1 + anti-E | A C | anti-P1, anti-E | Correct | anti-P1 1.00, anti-E 0.90, anti-Leb 0.88 | anti-E, anti-Leb, anti-P1 | Cold |  |  |
| B8-R29 | Random: anti-K | B C | anti-K | Correct | anti-K 1.00 | anti-K | none |  |  |
| B8-R30 | Random: anti-Jka | B C | anti-Jka | Correct | anti-Jka 1.00, anti-S 0.85, anti-K 0.55 | anti-Jka, anti-K, anti-S | Warm |  |  |
| B8-R31 | Random: anti-E + anti-C | D | anti-E, anti-C | Correct | anti-E 0.99, anti-C 0.99 | anti-C, anti-E | Warm |  |  |
| B8-R32 | Random: anti-Jka | C D | anti-Jka | Correct | anti-Jka 1.00, anti-S 0.73, anti-K 0.50 | anti-Jka, anti-K, anti-S | Warm |  |  |
| B8-R33 | Random: anti-D + anti-E | A B | anti-D, anti-E | Correct | anti-D 1.00, anti-E 1.00, anti-C 0.57 | anti-C, anti-D, anti-E | Warm |  |  |
| B8-R34 | Random: anti-K | D | anti-K | Correct | anti-K 1.00 | anti-K | none |  |  |
| B8-R35 | Random: anti-Fyb + anti-E + anti-Jka | B D | anti-Fyb, anti-E, anti-Jka | Miss | anti-Fyb 1.00, anti-Jka 1.00, anti-S 0.76, anti-Lea 0.55 | anti-Fyb, anti-Jka, anti-Lea, anti-S | Warm | not suspected: anti-E | anti-E: masked; every E+ cell also carries Fyb/Jka, so its reactivity is fully explained by the other antibody (needs E+ cells negative for Fyb/Jka, or patient phenotype) |
| B8-R36 | Random: anti-K | A C | anti-K | Correct | anti-K 1.00 | anti-K | none |  |  |
| B8-R37 | Random: anti-C | B | anti-C | Correct | anti-C 1.00, anti-Cw 0.53 | anti-C | none |  |  |
| B8-R38 | Random: anti-M | B C | anti-M | Correct | anti-M 1.00 | anti-M | Cold |  |  |
| B8-R39 | Random: anti-Fya + anti-D + anti-K | A B | anti-Fya, anti-D, anti-K | Correct | anti-K 0.97, anti-Fya 0.90, anti-D 0.88 | anti-D, anti-Fya, anti-K | Warm |  |  |
| B8-R40 | Random: anti-C + anti-Kpa | B D | anti-C, anti-Kpa | Partial | anti-Kpa 0.97, anti-C 0.95, anti-Cw 0.55 | anti-C | none | found but does not meet the 3+3 rule: anti-Kpa | anti-Kpa: only 1 Kpa+ cell(s) on the panel(s); 3+3 needs selected Kpa+ cells (panel limitation, flagged Incomplete as it should be) |
| B8-R41 | Random: anti-c | C | anti-c | Correct | anti-c 1.00, anti-f 0.75 | anti-c, anti-f | Warm |  |  |
| B8-R42 | Random: anti-Jka | A D | anti-Jka | Correct | anti-Jka 1.00 | anti-Jka | Warm, HTLA |  |  |
| B8-R43 | Random: anti-P1 + anti-Lea + anti-D | A B | anti-P1, anti-Lea, anti-D | Miss | anti-c 0.52, anti-D 0.52, anti-Lea 0.52 | none | MixedPhase | not suspected: anti-P1 | anti-P1: 5 reactive P1-negative cells come from Lea/D; after anti-D was set aside the 12 remaining cells did not single out P1 (8 carry it alone) anti-Lea: fewer than 3 nonreactive Lea-negative cells (0); 3+3 needs selected Lea-negative cells (panel limitation) anti-D: fewer than 3 nonreactive D-negative cells (0); 3+3 needs selected D-negative cells (panel limitation) |
| B8-R44 | Random: anti-E | B D | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B8-R45 | Random: anti-c | A D | anti-c | Correct | anti-c 1.00, anti-E 0.54, anti-f 0.53 | anti-c, anti-E, anti-f | Warm, HTLA |  |  |
| B8W-R01 | Random weak: anti-E | C D | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B8W-R02 | Random weak: anti-Fya + anti-C + anti-E | B | anti-Fya, anti-C, anti-E | Miss | anti-Fya 1.00, anti-C 0.95 | anti-C, anti-Fya | Warm | not suspected: anti-E | anti-E: 5 reactive E-negative cells come from Fya/C; after anti-Fya was set aside the 6 remaining cells did not single out E (2 carry it alone) |
| B8W-R03 | Random weak: anti-D | D | anti-D | Correct | anti-D 1.00, anti-C 0.63 | anti-C, anti-D | Warm, HTLA |  |  |
| B8W-R04 | Random weak: anti-c | D | anti-c | Correct | anti-c 1.00, anti-f 0.90 | anti-c, anti-f | Warm |  |  |
| B8W-R05 | Random weak: anti-c + anti-E | A B | anti-c, anti-E | Correct | anti-c 1.00, anti-E 0.54, anti-f 0.53 | anti-c, anti-E, anti-f | Warm |  |  |
| B8W-R06 | Random weak: anti-K | B D | anti-K | Correct | anti-K 1.00 | anti-K | none |  |  |
| B8W-R07 | Random weak: anti-Fya + anti-M | A | anti-Fya, anti-M | Partial | anti-M 0.95, anti-Fya 0.92, anti-C 0.53 | none | none | found but does not meet the 3+3 rule: anti-Fya, anti-M | anti-Fya: fewer than 3 nonreactive Fya-negative cells (2); 3+3 needs selected Fya-negative cells (panel limitation) anti-M: fewer than 3 nonreactive M-negative cells (2); 3+3 needs selected M-negative cells (panel limitation) |
| B8W-R08 | Random weak: anti-E + anti-S | B D | anti-E, anti-S | Correct | anti-S 1.00, anti-E 0.92, anti-K 0.64 | anti-E, anti-K, anti-S | Warm |  |  |
| B8W-R09 | Random weak: anti-c + anti-P1 | D | anti-c, anti-P1 | Partial | anti-c 0.83, anti-M 0.74, anti-P1 0.73, anti-Jka 0.67, anti-f 0.66 | none | MixedPhase | ranked above the true antibody: anti-M; found but does not meet the 3+3 rule: anti-c, anti-P1 | anti-c: fewer than 3 nonreactive c-negative cells (1); 3+3 needs selected c-negative cells (panel limitation) anti-P1: fewer than 3 nonreactive P1-negative cells (1); 3+3 needs selected P1-negative cells (panel limitation) anti-M: M is on 10 of 13 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage |
| B8W-R10 | Random weak: anti-s | A D | anti-s | Correct | anti-s 1.00, anti-E 0.54 | anti-E, anti-s | Warm |  |  |
| B8W-R11 | Random weak: anti-P1 | A B | anti-P1 | Correct | anti-P1 1.00, anti-Leb 0.94, anti-E 0.59 | anti-E, anti-Leb, anti-P1 | Cold |  |  |
| B8W-R12 | Random weak: anti-c + anti-Fya | A | anti-c, anti-Fya | Partial | anti-c 0.70, anti-Fya 0.52, anti-S 0.51 | none | Warm, HTLA | found but does not meet the 3+3 rule: anti-c, anti-Fya | anti-c: fewer than 3 nonreactive c-negative cells (1); 3+3 needs selected c-negative cells (panel limitation) anti-Fya: fewer than 3 nonreactive Fya-negative cells (1); 3+3 needs selected Fya-negative cells (panel limitation) |
| B8W-R13 | Random weak: anti-E + anti-K + anti-c | D | anti-E, anti-K, anti-c | Partial | anti-c 0.91, anti-K 0.83, anti-E 0.52, anti-M 0.51 | anti-E, anti-K | Warm | found but does not meet the 3+3 rule: anti-c | anti-c: fewer than 3 nonreactive c-negative cells (2); 3+3 needs selected c-negative cells (panel limitation) |
| B8W-R14 | Random weak: anti-c + anti-Fya + anti-E | A | anti-c, anti-Fya, anti-E | Miss | anti-Jkb 0.71, anti-Fya 0.65, anti-D 0.55 | none | Warm, HTLA, Panreactive, HighPrevalence, PossibleFalsePositive | not suspected: anti-c, anti-E | anti-c: the leading suspect anti-Jkb is not present (its antigen tracks the true ones), so the second pass set aside the wrong cells anti-E: masked; every E+ cell also carries c/Fya, so its reactivity is fully explained by the other antibody (needs E+ cells negative for c/Fya, or patient phenotype) anti-Fya: fewer than 3 nonreactive Fya-negative cells (1); 3+3 needs selected Fya-negative cells (panel limitation) anti-Jkb: Jkb is on 7 of 10 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage |
| B8W-R15 | Random weak: anti-e | C D | anti-e | Correct | anti-e 1.00, anti-C 0.68, anti-f 0.67 | anti-C, anti-e, anti-f | Warm, HTLA |  |  |
| B8W-R16 | Random weak: anti-Jka + anti-E + anti-M | C | anti-Jka, anti-E, anti-M | Partial | anti-M 0.95, anti-Jka 0.83, anti-E 0.53, anti-S 0.52 | none | none | found but does not meet the 3+3 rule: anti-Jka, anti-E, anti-M | anti-Jka: fewer than 3 nonreactive Jka-negative cells (2); 3+3 needs selected Jka-negative cells (panel limitation) anti-E: fewer than 3 nonreactive E-negative cells (2); 3+3 needs selected E-negative cells (panel limitation) anti-M: fewer than 3 nonreactive M-negative cells (2); 3+3 needs selected M-negative cells (panel limitation) |
| B8W-R17 | Random weak: anti-e + anti-Jka | D | anti-e, anti-Jka | Partial | anti-e 0.90, anti-Xga 0.74, anti-Jka 0.68, anti-f 0.67, anti-Fya 0.52 | none | Warm, Panreactive, HighPrevalence | ranked above the true antibody: anti-Xga; found but does not meet the 3+3 rule: anti-e, anti-Jka | anti-e: fewer than 3 nonreactive e-negative cells (1); 3+3 needs selected e-negative cells (panel limitation) anti-Jka: fewer than 3 nonreactive Jka-negative cells (1); 3+3 needs selected Jka-negative cells (panel limitation) anti-Xga: Xga is on 10 of 13 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage |
| B8W-R18 | Random weak: anti-K + anti-Lea | A | anti-K, anti-Lea | Partial | anti-Lea 1.00, anti-K 0.81, anti-Kpa 0.53 | anti-Lea | none | found but does not meet the 3+3 rule: anti-K | anti-K: only 2 K+ cell(s) on the panel(s); 3+3 needs selected K+ cells (panel limitation, flagged Incomplete as it should be) |
| B8W-R19 | Random weak: anti-e + anti-M | A | anti-e, anti-M | Partial | anti-e 0.96, anti-M 0.67, anti-Fya 0.57, anti-f 0.56 | none | MixedPhase | found but does not meet the 3+3 rule: anti-e, anti-M | anti-e: fewer than 3 nonreactive e-negative cells (1); 3+3 needs selected e-negative cells (panel limitation) anti-M: fewer than 3 nonreactive M-negative cells (1); 3+3 needs selected M-negative cells (panel limitation) |
| B8W-R20 | Random weak: anti-Lea + anti-K | A D | anti-Lea, anti-K | Correct | anti-K 1.00, anti-Lea 1.00 | anti-K, anti-Lea | none |  |  |
| B8W-R21 | Random weak: anti-S + anti-E + anti-Lea | A B | anti-S, anti-E, anti-Lea | Correct | anti-E 1.00, anti-Lea 1.00, anti-S 0.91 | anti-E, anti-Lea, anti-S | none |  |  |
| B8W-R22 | Random weak: anti-K | B | anti-K | Correct | anti-K 0.99, anti-E 0.51 | anti-K | LowFrequency |  |  |
| B8W-R23 | Random weak: anti-K | D | anti-K | Correct | anti-K 1.00 | anti-K | none |  |  |
| B8W-R24 | Random weak: anti-E + anti-M | A D | anti-E, anti-M | Correct | anti-M 1.00, anti-E 0.98 | anti-E, anti-M | Cold |  |  |
| B8W-R25 | Random weak: anti-c | B C | anti-c | Correct | anti-c 1.00, anti-f 0.88 | anti-c, anti-f | Warm, HTLA |  |  |
| B8W-R26 | Random weak: anti-E | B D | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B8W-R27 | Random weak: anti-C + anti-D | A | anti-C, anti-D | Correct | anti-D 0.99, anti-C 0.98 | anti-C, anti-D | Warm |  |  |
| B8W-R28 | Random weak: anti-Jka | B C | anti-Jka | Correct | anti-Jka 1.00 | anti-Jka | none |  |  |
| B8W-R29 | Random weak: anti-E + anti-Jka + anti-K | D | anti-E, anti-Jka, anti-K | Correct | anti-Jka 1.00, anti-K 0.91, anti-E 0.90, anti-S 0.55 | anti-E, anti-Jka, anti-K, anti-S | Warm, HTLA |  |  |
| B8W-R30 | Random weak: anti-M + anti-K + anti-e | A | anti-M, anti-K, anti-e | Partial | anti-e 0.96, anti-K 0.52, anti-M 0.51, anti-Fya 0.50, anti-f 0.49 | none | Warm | found but does not meet the 3+3 rule: anti-M, anti-K, anti-e | anti-M: fewer than 3 nonreactive M-negative cells (1); 3+3 needs selected M-negative cells (panel limitation) anti-K: only 2 K+ cell(s) on the panel(s); 3+3 needs selected K+ cells (panel limitation, flagged Incomplete as it should be) anti-e: fewer than 3 nonreactive e-negative cells (1); 3+3 needs selected e-negative cells (panel limitation) |
| B8W-R31 | Random weak: anti-C + anti-e | A | anti-C, anti-e | Miss | anti-e 0.97, anti-f 0.67, anti-M 0.67, anti-Fya 0.57 | none | Warm, HTLA, Panreactive, HighPrevalence | not suspected: anti-C | anti-C: masked; every C+ cell also carries e, so its reactivity is fully explained by the other antibody (needs C+ cells negative for e, or patient phenotype) anti-e: fewer than 3 nonreactive e-negative cells (1); 3+3 needs selected e-negative cells (panel limitation) |
| B8W-R32 | Random weak: anti-Kpa | C D | anti-Kpa | Partial | anti-Kpa 0.98 | none | LowFrequency | found but does not meet the 3+3 rule: anti-Kpa | anti-Kpa: only 1 Kpa+ cell(s) on the panel(s); 3+3 needs selected Kpa+ cells (panel limitation, flagged Incomplete as it should be) |
| B8W-R33 | Random weak: anti-M | B D | anti-M | Correct | anti-M 1.00 | anti-M | Cold |  |  |
| B8W-R34 | Random weak: anti-Lea + anti-E + anti-c | B | anti-Lea, anti-E, anti-c | Miss | anti-c 0.86, anti-Lea 0.52, anti-Jka 0.51, anti-M 0.50, anti-S 0.49, anti-f 0.48 | none | Warm, HTLA | not suspected: anti-E | anti-E: masked; every E+ cell also carries Lea/c, so its reactivity is fully explained by the other antibody (needs E+ cells negative for Lea/c, or patient phenotype) anti-Lea: fewer than 3 nonreactive Lea-negative cells (1); 3+3 needs selected Lea-negative cells (panel limitation) anti-c: fewer than 3 nonreactive c-negative cells (1); 3+3 needs selected c-negative cells (panel limitation) |
| B8W-R35 | Random weak: anti-P1 + anti-K | C D | anti-P1, anti-K | Correct | anti-P1 1.00, anti-K 0.88, anti-f 0.78 | anti-f, anti-K, anti-P1 | Cold |  |  |
| B8W-R36 | Random weak: anti-K + anti-Cw | D | anti-K, anti-Cw | Partial | anti-Cw 0.95, anti-K 0.91 | anti-K | none | found but does not meet the 3+3 rule: anti-Cw | anti-Cw: only 1 Cw+ cell(s) on the panel(s); 3+3 needs selected Cw+ cells (panel limitation, flagged Incomplete as it should be) |
| B8W-R37 | Random weak: anti-s + anti-M + anti-c | B D | anti-s, anti-M, anti-c | Partial | anti-M 1.00, anti-s 0.84 | anti-M | MixedPhase, HTLA | missing from the main list, found only in the phase-specific probabilities: anti-c (AHG 0.85) | anti-c: 5 reactive c-negative cells come from s/M; after anti-M was set aside the 8 remaining cells did not single out c (2 carry it alone) anti-s: fewer than 3 nonreactive s-negative cells (1); 3+3 needs selected s-negative cells (panel limitation) |
| B8W-R38 | Random weak: anti-D + anti-E | A B | anti-D, anti-E | Partial | anti-D 1.00, anti-C 0.69, anti-E 0.59, anti-Cw 0.50 | anti-C, anti-D, anti-E | none | ranked above the true antibody: anti-C | anti-C: C is on 5 of 10 reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage |
| B8W-R39 | Random weak: anti-s | C D | anti-s | Correct | anti-s 1.00, anti-K 0.60, anti-E 0.55 | anti-E, anti-K, anti-s | Warm, HTLA |  |  |
| B8W-R40 | Random weak: anti-E | B C | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B8W-R41 | Random weak: anti-C | B D | anti-C | Correct | anti-C 1.00, anti-Cw 0.58 | anti-C | none |  |  |
| B8W-R42 | Random weak: anti-E | C | anti-E | Correct | anti-E 1.00 | anti-E | none |  |  |
| B8W-R43 | Random weak: anti-D | A | anti-D | Correct | anti-D 1.00, anti-C 0.70 | anti-C, anti-D | none |  |  |
| B8W-R44 | Random weak: anti-K | A D | anti-K | Correct | anti-K 1.00 | anti-K | none |  |  |
| B8W-R45 | Random weak: anti-K + anti-E | B | anti-K, anti-E | Partial | anti-K 1.00, anti-E 0.52 | anti-K | LowFrequency | found but does not meet the 3+3 rule: anti-E | anti-E: 3 E+ / 8 E- cells; reactive E+ cells partly counted against it by another antibody |
| B9-01 | Warm autoantibody + anti-E, autoadsorbed | A A:AutoAdsorb C:AutoAdsorb | anti-E, Autoantibody pattern | Correct | anti-E 1.00 | anti-E | Warm, Panreactive, Autoantibody |  |  |
| B9-02 | Warm autoantibody + anti-Jka + anti-K, autoadsorbed | A A:AutoAdsorb D:AutoAdsorb | anti-Jka, anti-K, Autoantibody pattern | Correct | anti-Jka 1.00, anti-K 0.95 | anti-Jka, anti-K | Warm, Panreactive, Autoantibody |  |  |
| B9-03 | Warm autoantibody + anti-c, no adsorption yet | A C | anti-c, Autoantibody pattern | Partial | none | none | Warm, Panreactive, Autoantibody | not named, but the Autoantibody pattern was reported: anti-c | anti-c: masked by a warm autoantibody reacting with every cell; an adsorbed (or prewarmed) aliquot is needed to see it |
| B9-04 | Passive anti-D after RhIG | A D | anti-D | Correct | anti-D 1.00, anti-C 0.74, anti-Jsa 0.55 | anti-C, anti-D, anti-Jsa | Warm, HTLA |  |  |
| B9-05 | Passive anti-D after RhIG + anti-C | A C | anti-D, anti-C | Correct | anti-D 1.00, anti-C 1.00 | anti-C, anti-D | Warm |  |  |
| B9-06 | HTLA, ficin-sensitive (Ch/Rg-like) | A A:Ficin | HTLA pattern | Correct | none | none | Warm, HTLA, EnzymeDestroyed |  |  |
| B9-07 | HTLA + anti-Jkb | A D | anti-Jkb, HTLA pattern | Partial | anti-Jkb 1.00, anti-Leb 0.87, anti-Fya 0.79, anti-Fyb 0.57, anti-N 0.51 | none | Warm, Panreactive, HighPrevalence, HTLA | found but does not meet the 3+3 rule: anti-Jkb | anti-Jkb: fewer than 3 nonreactive Jkb-negative cells (0); 3+3 needs selected Jkb-negative cells (panel limitation) |
| B9-08 | Daratumumab panreactivity, no DTT run yet | A | DttDestroyed pattern | Miss | anti-Jsb 0.50, anti-k 0.50, anti-Kpb 0.50, anti-Lub 0.50 | none | Warm, Panreactive, HighPrevalence, AntiCD38 | DttDestroyed pattern not reported | Reported patterns: Warm, Panreactive, HighPrevalence, AntiCD38; the DttDestroyed classifier did not fire for this reaction picture |
| B9-09 | Daratumumab + anti-Fya, DTT | A A:DTT | anti-Fya, DttDestroyed pattern | Correct | anti-Fya 1.00, anti-C 0.50 | anti-C, anti-Fya | Warm, AntiCD38, DttDestroyed |  |  |
| B9-10 | Daratumumab + anti-K, DTT | C C:DTT | anti-K, DttDestroyed pattern | Partial | none | none | Warm, AntiCD38, DttDestroyed | not named, but the DttDestroyed pattern was reported: anti-K | anti-K: masked by a daratumumab (anti-CD38) reacting with every cell; only the DTT-treated run shows it, and the analyzer still scores it on the panreactive untreated run |
