namespace HemoIQ.Services.Analysis;

/// <summary>
/// Antigens that usually travel together on panel cells (round 3 #15), so an antibody to one makes
/// the other look as good: C and e with D on R1 (DCe), c and E with D on R2 (DcE), c with e on r (ce),
/// f with c and e, M with S and N with s (MNS haplotypes), and P1, Xga and Leb, which are on most
/// cells of a panel and follow nearly any antibody. A linked antigen whose reactive cells the true
/// antibody already explains adds nothing, and the solver ranks it below the antibodies that are
/// explained only by chance, with an "explained by" note. Antigen names are case-sensitive.
/// </summary>
public static class HaplotypeLinkage
{
    /// <summary>Linked pairs (either order) and the haplotype that links them.</summary>
    private static readonly (string A, string B, string Haplotype)[] Pairs =
    {
        ("D", "C", "R1 (DCe)"), ("D", "e", "R1 (DCe)"), ("C", "e", "R1 (DCe)"),
        ("D", "c", "R2 (DcE)"), ("D", "E", "R2 (DcE)"), ("c", "E", "R2 (DcE)"),
        ("c", "e", "r (ce)"), ("f", "c", "r (ce)"), ("f", "e", "r (ce)"),
        ("M", "S", "MS"), ("N", "s", "Ns"),
    };

    /// <summary>Antigens on most panel cells, which ride along with nearly any antibody's pattern.</summary>
    public static readonly IReadOnlySet<string> Passengers = new HashSet<string>(StringComparer.Ordinal) { "P1", "Xga", "Leb" };

    /// <summary>True when <paramref name="antigen"/> usually travels with <paramref name="explainer"/> on panel cells.</summary>
    public static bool Linked(string antigen, string explainer) =>
        !string.Equals(antigen, explainer, StringComparison.Ordinal)
        && (Passengers.Contains(antigen) || Haplotype(antigen, explainer) != null);

    /// <summary>The haplotype linking the two antigens, or null.</summary>
    public static string? Haplotype(string a, string b)
    {
        foreach (var (x, y, h) in Pairs)
            if ((string.Equals(x, a, StringComparison.Ordinal) && string.Equals(y, b, StringComparison.Ordinal))
                || (string.Equals(x, b, StringComparison.Ordinal) && string.Equals(y, a, StringComparison.Ordinal)))
                return h;
        return null;
    }

    /// <summary>"C travels with D on the R1 (DCe) haplotype" or "P1 is on most panel cells".</summary>
    public static string Describe(string antigen, string explainer) =>
        Haplotype(antigen, explainer) is string h
            ? $"{antigen} travels with {explainer} on the {h} haplotype"
            : $"{antigen} is on most panel cells and follows the {explainer} pattern";
}
