# Antigen-negative unit calculator

**Tools → Antigen-Negative Unit Calculator…**, or **Antigen-negative units…** above Final ID on the Suspected Antibodies tab (filled in with the Final ID), estimates how many donor units must be screened to find units negative for every antigen the antibodies recognize.

- **Antibodies** — for example anti-K; anti-E. Names are case-sensitive (anti-K is not anti-k).
- **Compatible units needed** — how many antigen-negative units are wanted (1 to 100).

For each donor population in the data table (White and Black donors) the result shows each antigen's antigen-negative frequency, their product (the expected share of compatible units), the expected number of units to screen (units needed ÷ share, rounded up), and the number of units that gives a 95% chance of finding enough.

Example: anti-K and anti-E. In White donors 91% are K− and 70% are E−, so about 64% of units are K− E−; about 4 units are screened to find 2.

What the figures do and do not mean:

- The product assumes the antigens are inherited independently. Antigens of the same blood group system (for example C and E, or Fya and Fyb) are inherited together, and the calculator says so; use a haplotype or phenotype frequency table for them.
- An antigen without a figure in the table is shown as **unknown**, and the combined frequency is then unknown. Nothing is guessed.
- When fewer than 1 in 100 donors are compatible, request the units from the blood supplier or a rare donor program.
- The frequencies come from the embedded table antigen-frequencies.json, which names its source. Local donor populations differ.

This is a planning estimate for the blood supplier request. It is not a crossmatch, does not select units, and is not a diagnosis.
