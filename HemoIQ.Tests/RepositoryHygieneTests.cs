namespace HemoIQ.Tests;

/// <summary>
/// Keeps closed anomalies closed: UA-01 (unused MathNet.Numerics SOUP) and UA-02 (Finder-style
/// "* 2.cs" duplicates), and keeps the build strict (warnings are errors).
/// </summary>
public class RepositoryHygieneTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HemoIQ", "HemoIQ.csproj")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    [Fact]
    public void No_finder_style_duplicate_source_files()
    {
        var root = RepoRoot();
        var duplicates = new[] { "HemoIQ", "HemoIQ.Tests" }
            .SelectMany(p => Directory.EnumerateFiles(Path.Combine(root, p), "* 2.*", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                     && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .ToList();
        Assert.True(duplicates.Count == 0, "Duplicate files: " + string.Join(", ", duplicates));
    }

    [Fact]
    public void Unused_MathNet_package_is_not_referenced()
    {
        var csproj = File.ReadAllText(Path.Combine(RepoRoot(), "HemoIQ", "HemoIQ.csproj"));
        Assert.DoesNotContain("MathNet", csproj);
    }

    [Fact]
    public void Build_treats_warnings_as_errors()
    {
        var props = File.ReadAllText(Path.Combine(RepoRoot(), "Directory.Build.props"));
        Assert.Contains("<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", props);
        Assert.Contains("<Nullable>enable</Nullable>", props);
    }
}
