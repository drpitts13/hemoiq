namespace HemoIQ.Tests.Infrastructure;

/// <summary>
/// Source text of <c>DatabaseService</c>, a partial class split across
/// HemoIQ/Data/DatabaseService*.cs. Guard tests that scan its methods read every part, so a
/// method moved to (or added in) any part file is still checked.
/// </summary>
public static class DatabaseServiceSource
{
    public static string DataDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HemoIQ", "HemoIQ.csproj")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "HemoIQ", "Data");
    }

    /// <summary>The part files, main file first, then the others in name order.</summary>
    public static IReadOnlyList<string> Files()
    {
        var files = Directory.GetFiles(DataDirectory(), "DatabaseService*.cs")
            .OrderBy(f => Path.GetFileName(f) == "DatabaseService.cs" ? 0 : 1)
            .ThenBy(f => Path.GetFileName(f), StringComparer.Ordinal)
            .ToList();
        Assert.Contains(files, f => Path.GetFileName(f) == "DatabaseService.cs");
        return files;
    }

    /// <summary>All part files joined with a newline, so each file's first member still starts on a new line.</summary>
    public static string ReadAll() => Join(Files().Select(File.ReadAllText));

    public static string Join(IEnumerable<string> parts) => string.Join("\n", parts);
}
