using System.Collections.Generic;

namespace HemoIQ.Models
{
    public class PanelCell
    {
        public int Id { get; set; }
        public int PanelId { get; set; }
        public string CellNumber { get; set; } = string.Empty;
        public string? DonorId { get; set; }
        public string? RhPhenotype { get; set; }
        public string? SpecialTypes { get; set; }

        /// <summary>
        /// The row version read with the cell (migration 9); saving edited typing checks it so a change
        /// made meanwhile at another workstation is not overwritten. Null when not read from the database.
        /// </summary>
        public long? RowVersion { get; set; }

        // Antigen values keyed by antigen name (e.g. "D", "C", "c", ...)
        public Dictionary<string, string> Antigens { get; set; } = new();

        public string GetAntigen(string antigen) =>
            TryGetTyped(antigen, out var v)
                ? (AntigenConstants.IsExplicitHomozygousValue(v) ? "+" : v)
                : "-";

        /// <summary>
        /// Value for a printed antigram. An untyped or NT cell prints NT.
        /// A typed minus stays minus. Explicit ++ still prints as +.
        /// </summary>
        public string PrintedAntigen(string antigen) =>
            HasTypedAntigen(antigen) ? GetAntigen(antigen) : AntigenConstants.AntigenNotTested;

        public string? GetTypedValue(string antigen) =>
            TryGetTyped(antigen, out var v) ? v : null;

        /// <summary>
        /// True when this cell has a typed +/−/++ value for the antigen.
        /// Missing, blank, or NT is not the same as antigen-negative.
        /// </summary>
        public bool HasTypedAntigen(string antigen) => TryGetTyped(antigen, out _);

        public bool IsAntigenPositive(string antigen) =>
            TryGetTyped(antigen, out var v) && AntigenConstants.IsAntigenPositiveValue(v);

        public bool IsExplicitlyHomozygous(string antigen) =>
            TryGetTyped(antigen, out var v) && AntigenConstants.IsExplicitHomozygousValue(v);

        /// <summary>
        /// Homozygous when the source marked ++ (whether or not the partner is typed), when the
        /// antithetical partner is typed negative, or, for C/c and E/e with the partner not typed,
        /// when the cell's Rh phenotype says so (R1R1 is C+c−, so homozygous for C and e).
        /// An untyped partner is not treated as negative otherwise. A typed partner + overrides a
        /// ++ mark or the phenotype (conflict — not homozygous).
        /// </summary>
        public bool IsHomozygousFor(string antigen)
        {
            if (!IsAntigenPositive(antigen)) return false;
            AntigenConstants.AntitheticalPairs.TryGetValue(antigen, out var partner);
            if (partner != null && HasTypedAntigen(partner) && GetAntigen(partner) == "+")
                return false;
            if (IsExplicitlyHomozygous(antigen)) return true;
            if (partner == null) return false;
            if (HasTypedAntigen(partner)) return GetAntigen(partner) == "-";
            return RhHaplotypes.IsHomozygous(RhPhenotype, antigen) == true;
        }

        /// <summary>
        /// How the cell carries the antigen (round 3 #5): not typed, negative, homozygous,
        /// heterozygous, positive of unknown dose (partner not typed and no ++ or Rh phenotype),
        /// or positive for an antigen without dosage.
        /// </summary>
        public CellZygosity Zygosity(string antigen)
        {
            if (!HasTypedAntigen(antigen)) return CellZygosity.NotTyped;
            if (!IsAntigenPositive(antigen)) return CellZygosity.Negative;
            if (!AntigenConstants.AntitheticalPairs.TryGetValue(antigen, out var partner))
                return CellZygosity.PositiveNoDosage;
            if (IsHomozygousFor(antigen)) return CellZygosity.Homozygous;
            if (HasTypedAntigen(partner) && GetAntigen(partner) == "+") return CellZygosity.Heterozygous;
            return RhHaplotypes.IsHomozygous(RhPhenotype, antigen) == false && RhHaplotypes.Dose(RhPhenotype, antigen) == 1
                ? CellZygosity.Heterozygous
                : CellZygosity.PositiveUnknown;
        }

        /// <summary>True when the cell is positive for the antigen and for its antithetical partner (typed, or by the Rh phenotype).</summary>
        public bool IsHeterozygousFor(string antigen) => Zygosity(antigen) == CellZygosity.Heterozygous;

        public void SetAntigen(string antigen, string value) =>
            Antigens[antigen] = value;

        /// <summary>
        /// Antigens to show when an all-NT column should be omitted.
        /// A column stays when any cell is typed +, ++, or −. Blank and NT
        /// do not keep it. An empty cell list keeps the full order.
        /// The stored panel order is not changed.
        /// </summary>
        public static IReadOnlyList<string> AntigensTypedOnAnyCell(
            IReadOnlyList<string> order,
            IReadOnlyList<PanelCell> cells)
        {
            if (cells.Count == 0)
                return new List<string>(order);
            var typed = new List<string>();
            foreach (var ag in order)
            {
                foreach (var cell in cells)
                {
                    if (!cell.HasTypedAntigen(ag)) continue;
                    typed.Add(ag);
                    break;
                }
            }
            return typed;
        }

        private bool TryGetTyped(string antigen, out string value)
        {
            if (Antigens.TryGetValue(antigen, out var v) && AntigenConstants.IsTypedAntigenValue(v))
            {
                value = v;
                return true;
            }
            value = "";
            return false;
        }
    }
}
