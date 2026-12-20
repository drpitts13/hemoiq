using System.Text.RegularExpressions;

namespace HemoIQ.Tests;

/// <summary>
/// Guards simultaneous use of a shared database: every DatabaseService method that records a change
/// to an investigation (an audit entry for a specimen) must first call GuardSpecimenWrite, directly
/// or through EnsureSpecimenUnlocked, so another workstation's hold and newer changes are respected.
/// A new writer that skips it fails here.
/// </summary>
public class SpecimenWriteGuardTests
{
    private static readonly (string Method, string Reason)[] Reviewed =
    {
        ("AddSpecimen", "creates the investigation; the primary key refuses a second one with the same accession"),
        ("AppendAudit", "writes the audit entry itself"),
    };

    private static List<string> UnguardedSpecimenWriters()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HemoIQ", "HemoIQ.csproj")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var src = File.ReadAllText(Path.Combine(dir!.FullName, "HemoIQ", "Data", "DatabaseService.cs"));
        var methods = Regex.Split(src, @"\n(?=        (?:public|private|internal)[^\n]*\()");
        var result = new List<string>();
        foreach (var body in methods)
        {
            var m = Regex.Match(body, @"^\s*public[^\n(]*?(\w+)\s*\(");
            if (!m.Success) continue;
            if (!Regex.IsMatch(body, @"AppendAudit\(""\w+"",\s*""specimen""")) continue;
            if (body.Contains("GuardSpecimenWrite(") || body.Contains("EnsureSpecimenUnlocked(")) continue;
            result.Add(m.Groups[1].Value);
        }
        return result;
    }

    [Fact]
    public void EverySpecimenWriter_ChecksForOtherWorkstations()
    {
        var unguarded = UnguardedSpecimenWriters().Where(n => Reviewed.All(r => r.Method != n)).ToList();
        Assert.True(unguarded.Count == 0,
            "These DatabaseService methods change an investigation without GuardSpecimenWrite, so on a shared " +
            "database they could overwrite another workstation's work: " + string.Join(", ", unguarded));
    }

    [Fact]
    public void ReviewedList_HasNoStaleEntries()
    {
        var current = UnguardedSpecimenWriters();
        var stale = Reviewed.Where(r => r.Method != "AppendAudit" && !current.Contains(r.Method)).Select(r => r.Method).ToList();
        Assert.True(stale.Count == 0, "Remove reviewed entries that are now guarded or gone: " + string.Join(", ", stale));
    }
}
