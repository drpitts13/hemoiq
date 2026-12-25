using System;
using System.Collections.Generic;
using System.Linq;

namespace HemoIQ.Models
{
    /// <summary>
    /// A selected cell kept outside a full panel: a single vial or a few vials of one donor's cells, often a
    /// rare phenotype (Jk(a-b-), Lu(b-), K+k-, Kp(b-), Vel-). Tracked in the selected-cell inventory with its
    /// antigen profile, source and lot, expiry, vial count, storage location and status.
    /// </summary>
    public class SelectedCellVial
    {
        public const string Active = "active";
        public const string UsedUp = "used_up";
        public const string Expired = "expired";

        public static readonly IReadOnlyList<string> Statuses = new[] { Active, UsedUp, Expired };

        public int Id { get; set; }
        /// <summary>The name on the vial, e.g. "Jk(a-b-) donor 4471".</summary>
        public string CellLabel { get; set; } = string.Empty;
        public string? Source { get; set; }
        public string? LotNumber { get; set; }
        public string? ExpirationDate { get; set; }
        public int VialCount { get; set; } = 1;
        public string? Location { get; set; }
        public string Status { get; set; } = Active;
        /// <summary>Typed antigens (case-sensitive names): "+", "++", "-" or NT.</summary>
        public Dictionary<string, string> Antigens { get; set; } = new(StringComparer.Ordinal);
        public string? SpecialTypes { get; set; }
        public string? Notes { get; set; }
        public string CreatedAt { get; set; } = string.Empty;

        public bool IsExpired => ExpirationStatus.IsExpired(ExpirationDate, DateTime.Today);

        /// <summary>Active, in date and with at least one vial: can be offered for testing.</summary>
        public bool IsInStock => Status == Active && VialCount > 0 && !IsExpired;

        /// <summary>Status as shown: an active vial past its date shows as Expired, one with no vials as Used up.</summary>
        public string StatusDisplay =>
            Status == UsedUp || (Status == Active && VialCount <= 0) ? "Used up"
            : Status == Expired || IsExpired ? "Expired"
            : "Active";

        /// <summary>"Jka- Jkb- K+ k-" in antigen order: the typed antigens, for lists and searches.</summary>
        public string ProfileDisplay => string.Join(" ", AntigenConstants.AllKnownAntigens
            .Where(ag => Antigens.TryGetValue(ag, out var v) && AntigenConstants.IsTypedAntigenValue(v))
            .Select(ag => ag + (Antigens[ag] == "-" ? "-" : Antigens[ag] == "++" ? "++" : "+")));

        /// <summary>The vial as a one-cell panel, so the selected-cell recommender can score it like any inventory cell.</summary>
        public PanelCell ToPanelCell() => new()
        {
            Id = Id,
            PanelId = -Id,
            CellNumber = CellLabel,
            SpecialTypes = SpecialTypes,
            Antigens = new Dictionary<string, string>(Antigens, StringComparer.Ordinal),
        };

        /// <summary>A stand-in panel named for the vial (negative id: never a stored panel).</summary>
        public Panel ToPanel() => new()
        {
            PanelId = -Id,
            Name = "Selected cell inventory" + (string.IsNullOrWhiteSpace(Source) ? "" : $" ({Source})"),
            LotNumber = LotNumber,
            Vendor = Source,
            NumCells = 1,
            ExpirationDate = ExpirationDate,
            ProductLine = "Selected cell",
            IsActive = Status == Active,
        };
    }
}
