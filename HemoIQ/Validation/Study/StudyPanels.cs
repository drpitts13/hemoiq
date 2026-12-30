using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.Validation.Study;

/// <summary>
/// Commercial-style reagent red cell panels for the antibody identification study.
/// The cells follow the layout of 11-cell commercial panels (R1wR1, R1R1, R2R2, r'r, r"r,
/// several rr, an R0r Black donor, and a D+ E+ cell), with genetically consistent
/// phenotypes: Rh antigens come from the two haplotypes, Fy(a-b-) and Le(a-b-) appear on
/// the R0 donor, and every common antigen has homozygous positive and negative cells.
/// They are realistic constructions, not copies of a vendor's lot sheet.
/// </summary>
public static class StudyPanels
{
    public sealed record CellSpec(string Haplotypes, string Others);

    /// <summary>A panel. <paramref name="ExpiredDaysAgo"/>: the lot expired this many days before the study is built (round 3 #30); null is in date.</summary>
    public sealed record PanelSpec(string Key, string Name, string Lot, string Vendor, CellSpec[] Cells, int? ExpiredDaysAgo = null);

    // Haplotype → antigens it carries. f (ce) is carried by R0 and r.
    private static readonly Dictionary<string, string[]> Haplotype = new()
    {
        ["R1"] = new[] { "D", "C", "e" },
        ["R1w"] = new[] { "D", "C", "e", "Cw" },
        ["R2"] = new[] { "D", "c", "E" },
        ["R0"] = new[] { "D", "c", "e", "f" },
        ["R0V"] = new[] { "D", "c", "e", "f", "V" },
        ["Rz"] = new[] { "D", "C", "E" },
        ["r"] = new[] { "c", "e", "f" },
        ["rV"] = new[] { "c", "e", "f", "V" },
        ["r'"] = new[] { "C", "e" },
        ["r\""] = new[] { "c", "E" },
    };

    /// <summary>High-incidence antigens assumed positive unless the cell lists "-name".</summary>
    private static readonly string[] HighIncidenceDefaults = { "k", "Kpb", "Jsb", "Lub" };

    public static readonly PanelSpec PanelA = new("A",
        "Study Panel A (11-cell, Resolve-style)", "STUDY-A-0425", "Commercial-style", new[]
        {
            new CellSpec("R1w R1", "Jka Fya Leb M S Xga P1"),
            new CellSpec("R1 R1", "K Jkb Fya Fyb Lea M N s"),
            new CellSpec("R2 R2", "Jka Jkb Fyb Leb N s Xga P1"),
            new CellSpec("r' r", "Jka Fyb Leb M N S s Xga P1"),
            new CellSpec("r\" r", "Jkb Fya Leb M s P1"),
            new CellSpec("r r", "K Jka Fyb Lea N S Xga"),
            new CellSpec("r r", "Jkb Fya Fyb Leb M S Lua Xga P1"),
            new CellSpec("r r", "Jka Jkb Fya Leb N s P1"),
            new CellSpec("R0V r", "Jsa Jka M N s Xga P1"),
            new CellSpec("r r", "Kpa Jkb Fyb Lea M N S s Xga"),
            new CellSpec("R1 R2", "Jka Jkb Fya Fyb Leb N s Xga P1"),
        });

    public static readonly PanelSpec PanelB = new("B",
        "Study Panel B (11-cell, Panocell-style)", "STUDY-B-0713", "Commercial-style", new[]
        {
            new CellSpec("R1w R1", "Jkb Fyb Leb N s Xga P1"),
            new CellSpec("R1 R1", "Jka Fya Lea M S Xga"),
            new CellSpec("R2 R2", "K Jka Fya Fyb Leb M N S s P1"),
            new CellSpec("r' r", "Jkb Fya Leb N s Xga P1"),
            new CellSpec("r\" r", "Jka Jkb Fyb Lea M N S Xga P1"),
            new CellSpec("r r", "Jkb Fya Leb M s Xga P1"),
            new CellSpec("r r", "K Jka Jkb Fyb Leb N S s P1"),
            new CellSpec("r r", "Jka Fyb Lea M N s Xga"),
            new CellSpec("R0 r", "Jka Jkb Leb M S s P1"),
            new CellSpec("r r", "Jkb Fya Fyb Leb M N s Lua Xga P1"),
            new CellSpec("R2 r", "Jka Fyb Leb N S Xga P1"),
        });

    /// <summary>
    /// A second-tier panel of the kind reference labs keep for separation: an E+c- cell (R1Rz),
    /// three c- and three e- cells, four K+ cells including a K+k- (KK) cell, and an R0 Fy(a-b-) cell.
    /// </summary>
    public static readonly PanelSpec PanelC = new("C",
        "Study Panel C (11-cell, selected-cell style)", "STUDY-C-0902", "Commercial-style", new[]
        {
            new CellSpec("R1 Rz", "K Jka Fya Leb M S s P1"),
            new CellSpec("R1 R1", "K Jkb Fyb Leb N s Xga P1"),
            new CellSpec("R1w R1", "Jka Fya Fyb Lea M N S Xga"),
            new CellSpec("R2 R2", "K Jka Jkb Fya Leb M s P1"),
            new CellSpec("R2 R2", "Jkb Fyb Lea N S s Xga P1"),
            new CellSpec("r\" r\"", "Jka Fya Leb M N s Xga"),
            new CellSpec("r r", "Jka Fyb Leb M S P1"),
            new CellSpec("r r", "Jkb Fya Leb N s Xga P1"),
            new CellSpec("r' r", "Jka Jkb Fyb Lea M N s Xga P1"),
            new CellSpec("R0V r", "Jsa Jkb M s P1"),
            new CellSpec("r r", "-k K Jka Fya Fyb Leb N S s Xga P1"),
        });

    /// <summary>A 14-cell panel (extended commercial style) with two Fy(a-b-) Js(a+) R0 donors, Kp(a+) and Lu(a+) cells.</summary>
    public static readonly PanelSpec PanelD = new("D",
        "Study Panel D (14-cell, extended)", "STUDY-D-1118", "Commercial-style", new[]
        {
            new CellSpec("R1w R1", "Jka Fyb Lea M N s Lua P1"),
            new CellSpec("R1 R1", "K Jka Jkb Fya Leb M S s Xga P1"),
            new CellSpec("R1 R1", "Jkb Fya Fyb Leb N s Xga"),
            new CellSpec("R2 R2", "Jka Fya Lea M S s Xga P1"),
            new CellSpec("R2 R2", "K Jkb Fyb Leb M N s P1"),
            new CellSpec("r' r", "Jka Jkb Fya Leb N S Xga P1"),
            new CellSpec("r\" r", "Kpa Jka Fyb Leb M s Xga P1"),
            new CellSpec("r r", "Jkb Fya Fyb Lea M N S s P1"),
            new CellSpec("r r", "K Jka Fya Leb N s Xga"),
            new CellSpec("r r", "Jka Jkb Fyb Leb M S Xga P1"),
            new CellSpec("R0 r", "Jsa Jkb Leb M N s P1"),
            new CellSpec("R0V R0", "Jsa Jka M s Xga P1"),
            new CellSpec("r r", "Jkb Fya Leb M s Lua Xga P1"),
            new CellSpec("R1 r", "K Jka Fyb Lea N S s Xga P1"),
        });

    public static readonly PanelSpec[] All = { PanelA, PanelB, PanelC, PanelD };

    /// <summary>
    /// An earlier lot of the panel-A layout, past its expiry date and still used for testing (round 3 #30):
    /// the reagent-expiry rule-out quality check. Its donors are other donors than panel A's. Created in the
    /// study database only when a scenario uses it, so the four standard panels stay as they were.
    /// </summary>
    public static readonly PanelSpec PanelAX = new("AX",
        "Study Panel AX (11-cell, expired lot)", "STUDY-AX-0324", "Commercial-style", PanelA.Cells, ExpiredDaysAgo: 12);

    /// <summary>Panels created only when a scenario's runs refer to them.</summary>
    public static readonly PanelSpec[] Extra = { PanelAX };

    /// <summary>The standard or extra panel with this key.</summary>
    public static PanelSpec Find(string key) =>
        All.Concat(Extra).FirstOrDefault(p => p.Key == key) ?? throw new ArgumentException("Unknown study panel " + key);

    /// <summary>The antigen values (+ / -) of one cell over the 28 standard antigens.</summary>
    public static Dictionary<string, string> Antigens(CellSpec cell)
    {
        var positive = new HashSet<string>(StringComparer.Ordinal);
        foreach (var hap in cell.Haplotypes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            positive.UnionWith(Haplotype[hap]);
        var tokens = cell.Others.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var ag in HighIncidenceDefaults)
        {
            if (!tokens.Contains("-" + ag)) positive.Add(ag);
        }
        foreach (var t in tokens.Where(t => !t.StartsWith('-')))
            positive.Add(t);
        foreach (var t in tokens.Where(t => t.StartsWith('-')))
            positive.Remove(t[1..]);
        return AntigenConstants.Antigens.ToDictionary(ag => ag, ag => positive.Contains(ag) ? "+" : "-");
    }

    public static string RhShorthand(CellSpec cell) => cell.Haplotypes.Replace(" ", "");

    /// <summary>Creates the panel in the database and returns its id.</summary>
    public static int Create(DatabaseService db, PanelSpec spec)
    {
        var expiration = DateTime.Now.AddDays(spec.ExpiredDaysAgo is int ago ? -ago : 120).ToString("yyyy-MM-dd");
        var panelId = db.AddPanel(spec.Name, spec.Lot, spec.Vendor, spec.Cells.Length, expiration,
            includeAc: true, startCell: 1);
        var cells = db.GetPanelCells(panelId).Where(c => c.CellNumber != "AC").ToList();
        for (int i = 0; i < spec.Cells.Length; i++)
        {
            foreach (var (ag, value) in Antigens(spec.Cells[i]))
                db.UpdatePanelCellAntigen(cells[i].Id, ag, value);
            db.UpdatePanelCellMetadata(cells[i].Id, $"{spec.Key}{i + 1:00}", RhShorthand(spec.Cells[i]), null);
        }
        return panelId;
    }
}
