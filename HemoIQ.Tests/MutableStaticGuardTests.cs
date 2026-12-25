using System.Text.RegularExpressions;

namespace HemoIQ.Tests;

/// <summary>
/// "No new mutable statics" (docs/developer-conventions.md). State that changes at run time
/// belongs to an instance registered in the composition root (HemoIQ/AppServices.cs), so tests
/// running in parallel each get their own. A static field that is not readonly, or a static
/// property with a setter, fails this test unless it is on the reviewed list below.
/// </summary>
public class MutableStaticGuardTests
{
    /// <summary>Reviewed exceptions: file name and member name, with the reason.</summary>
    private static readonly Dictionary<string, string> Reviewed = new(StringComparer.Ordinal)
    {
        // The one Help window of the application: UI state on the dispatcher thread, never read by
        // analysis or the database.
        ["HelpService.cs:_window"] = "single Help window",
        // Test seam: set once by the test assembly's module initializer, before anything resolves a
        // path, so tests never touch the user's %AppData%\HemoIQ.
        ["AppDataPaths.cs:RootOverride"] = "test data root",
    };

    private static readonly Regex MutableField = new(
        @"^\s*(?:(?:public|private|internal|protected|new|volatile)\s+)*static\s+(?:volatile\s+)?" +
        @"(?!readonly\b|class\b|partial\b|async\b|extern\b|void\b|event\b|implicit\b|explicit\b|operator\b)" +
        @"[\w<>\[\]?,. ]+?\s+(?<name>\w+)\s*(?:=(?!>)|;)",
        RegexOptions.Multiline);

    private static readonly Regex SettableProperty = new(
        @"^\s*(?:(?:public|private|internal|protected|new)\s+)*static\s+[\w<>\[\]?,. ]+?\s+(?<name>\w+)\s*\{\s*get;\s*(?:private\s+|internal\s+|protected\s+)?(?:set|init);",
        RegexOptions.Multiline);

    [Fact]
    public void ApplicationCode_HasNoUnreviewedMutableStatics()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HemoIQ", "HemoIQ.csproj")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var root = Path.Combine(dir!.FullName, "HemoIQ");
        var sep = Path.DirectorySeparatorChar;

        var found = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{sep}obj{sep}", StringComparison.Ordinal) ||
                file.Contains($"{sep}bin{sep}", StringComparison.Ordinal))
                continue;
            var text = File.ReadAllText(file);
            foreach (Match m in MutableField.Matches(text).Concat(SettableProperty.Matches(text)))
            {
                var key = $"{Path.GetFileName(file)}:{m.Groups["name"].Value}";
                if (!Reviewed.ContainsKey(key))
                    found.Add($"{key}  ({m.Value.Trim()})");
            }
        }

        Assert.True(found.Count == 0,
            "Mutable static state found. Put it on an instance registered in AppServices instead " +
            "(see docs/developer-conventions.md), or add a reviewed entry with a reason:\n" +
            string.Join("\n", found));
    }

    [Fact]
    public void Guard_DetectsAMutableStatic()
    {
        Assert.Matches(MutableField, "    public static string CurrentLogin;");
        Assert.Matches(MutableField, "        private static int _count = 0;");
        Assert.Matches(SettableProperty, "        public static string CurrentLogin { get; set; } = \"\";");
        Assert.DoesNotMatch(MutableField, "        private static readonly object Gate = new();");
        Assert.DoesNotMatch(MutableField, "        public static string Name => \"x\";");
        Assert.DoesNotMatch(SettableProperty, "        public static ISettingsProvider Instance { get; } = new SettingsProvider();");
    }
}
