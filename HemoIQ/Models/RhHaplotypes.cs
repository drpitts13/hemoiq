using System;
using System.Collections.Generic;

namespace HemoIQ.Models
{
    /// <summary>How a panel cell carries an antigen (round 3 #5).</summary>
    public enum CellZygosity
    {
        /// <summary>The antigen is not typed on the cell (blank or NT).</summary>
        NotTyped,
        /// <summary>Typed negative.</summary>
        Negative,
        /// <summary>Positive with a double dose: ++, the antithetical partner typed negative, or the Rh phenotype.</summary>
        Homozygous,
        /// <summary>Positive with the antithetical partner also positive.</summary>
        Heterozygous,
        /// <summary>Positive, but the dose cannot be told: the partner is not typed and nothing else settles it.</summary>
        PositiveUnknown,
        /// <summary>Positive for an antigen without dosage (no antithetical partner), for example D.</summary>
        PositiveNoDosage,
    }

    /// <summary>
    /// Reads the C/c and E/e zygosity of a reagent cell from its printed Rh phenotype (round 3 #5):
    /// R1R1 is C+c− e+E−, R2R2 is c+C− E+e−, R1r is C+c+ e+E−. Antigram Rh phenotypes are the most
    /// probable genotype from the donor's typing, which is how they are used on the bench.
    /// </summary>
    public static class RhHaplotypes
    {
        /// <summary>Haplotype shorthand → (carries C, carries E). The rest is c and e.</summary>
        private static readonly (string Token, bool C, bool E)[] Haplotypes =
        {
            // Longest tokens first, so "R1w" is read before "R1" and "r''" before "r'".
            ("R1w", true, false), ("Rz", true, true), ("RZ", true, true), ("Ry", true, true), ("ry", true, true), ("RY", true, true),
            ("R0", false, false), ("Ro", false, false), ("R1", true, false), ("R2", false, true),
            ("r''", false, true), ("r\"", false, true), ("r'", true, false), ("r", false, false),
        };

        /// <summary>
        /// True when the phenotype says the cell is homozygous for <paramref name="antigen"/> (C, c, E or e),
        /// false when it says heterozygous or negative, null when the antigen is not C/c/E/e or the
        /// phenotype cannot be read as two haplotypes.
        /// </summary>
        public static bool? IsHomozygous(string? rhPhenotype, string antigen)
        {
            var dose = Dose(rhPhenotype, antigen);
            return dose == null ? null : dose == 2;
        }

        /// <summary>How many of the two haplotypes carry the antigen (0, 1 or 2), or null when unreadable.</summary>
        public static int? Dose(string? rhPhenotype, string antigen)
        {
            if (antigen is not ("C" or "c" or "E" or "e")) return null;
            var haplotypes = Parse(rhPhenotype);
            if (haplotypes == null) return null;
            int dose = 0;
            foreach (var (c, e) in haplotypes)
            {
                bool carries = antigen switch
                {
                    "C" => c,
                    "c" => !c,
                    "E" => e,
                    _ => !e,
                };
                if (carries) dose++;
            }
            return dose;
        }

        /// <summary>The two haplotypes as (C, E) pairs, or null when the text is not exactly two known haplotypes.</summary>
        public static List<(bool C, bool E)>? Parse(string? rhPhenotype)
        {
            if (string.IsNullOrWhiteSpace(rhPhenotype)) return null;
            var text = rhPhenotype.Replace(" ", "", StringComparison.Ordinal)
                .Replace("/", "", StringComparison.Ordinal)
                .Replace("\u2032", "'", StringComparison.Ordinal)   // prime
                .Replace("\u2033", "\"", StringComparison.Ordinal)  // double prime
                .Replace("\u2019", "'", StringComparison.Ordinal);
            var found = new List<(bool, bool)>();
            int i = 0;
            while (i < text.Length)
            {
                bool matched = false;
                foreach (var (token, c, e) in Haplotypes)
                {
                    if (string.CompareOrdinal(text, i, token, 0, token.Length) != 0) continue;
                    found.Add((c, e));
                    i += token.Length;
                    matched = true;
                    break;
                }
                if (!matched) return null;
                // A trailing variant mark such as V or (w) does not change C/c or E/e.
                while (i < text.Length && text[i] is 'V' or 'v' or 'w' or '(' or ')') i++;
            }
            return found.Count == 2 ? found : null;
        }
    }
}
