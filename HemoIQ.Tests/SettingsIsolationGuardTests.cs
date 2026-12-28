using System.Reflection;
using System.Text.RegularExpressions;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.AntibodyStudy;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>
/// The lab settings are one process-wide object (<see cref="AppSettings.Current"/>) that the
/// analyzer reads. A test that changes them while another test analyzes in parallel changes that
/// analysis: the antibody study once failed its persistence check ("STUDY-B8-R04: analysis after
/// reopen differs from the first analysis") because LabUxFeatureTests toggled
/// DefaultMinRuleoutCount between the study's storing analysis and its re-analysis. Every test
/// that writes the settings therefore belongs to the PersistentDatabase collection, which never
/// runs in parallel with anything else.
/// </summary>
[Collection(PersistentDatabaseCollection.Name)]
public class SettingsIsolationGuardTests
{
    private static readonly Regex SettingsWrite = new(
        @"AppSettings\.(?:Instance\.)?Current(?:\.\w+)?\s*=(?![=>])", RegexOptions.Compiled);

    private static readonly Regex ClassDeclaration = new(
        @"^\s*(?:public |internal )?(?:sealed |static |abstract )*(?:partial )?class (\w+)", RegexOptions.Compiled);

    [Fact]
    public void PersistentDatabaseCollection_NeverRunsInParallel()
    {
        var definition = typeof(PersistentDatabaseCollection).GetCustomAttribute<CollectionDefinitionAttribute>();
        Assert.NotNull(definition);
        Assert.True(definition!.DisableParallelization,
            "The PersistentDatabase collection holds the tests that change AppSettings.Current; it must not run in parallel with the analyzer tests.");
    }

    [Fact]
    public void TestsThatChangeLabSettings_AreInThePersistentDatabaseCollection()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HemoIQ.Tests", "HemoIQ.Tests.csproj")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var root = Path.Combine(dir!.FullName, "HemoIQ.Tests");
        var sep = Path.DirectorySeparatorChar;
        var offenders = new List<string>();
        int writes = 0;
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{sep}bin{sep}") || file.Contains($"{sep}obj{sep}")) continue;
            var lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (!SettingsWrite.IsMatch(lines[i])) continue;
                writes++;
                int c = i;
                while (c >= 0 && !ClassDeclaration.IsMatch(lines[c])) c--;
                var inCollection = c > 0 && Enumerable.Range(Math.Max(0, c - 4), c - Math.Max(0, c - 4))
                    .Any(j => lines[j].Contains("[Collection(\"PersistentDatabase\")]", StringComparison.Ordinal)
                              || lines[j].Contains("[Collection(PersistentDatabaseCollection.Name)]", StringComparison.Ordinal));
                if (!inCollection)
                    offenders.Add($"{Path.GetFileName(file)}:{i + 1} ({(c >= 0 ? ClassDeclaration.Match(lines[c]).Groups[1].Value : "?")})");
            }
        }
        Assert.True(writes > 0, "The scan found no settings writes; the pattern is out of date.");
        Assert.True(offenders.Count == 0,
            "These tests change AppSettings.Current outside the PersistentDatabase collection, so they race the analyzer tests: "
            + string.Join(", ", offenders));
    }

    private static string Signature(AnalysisResult r) =>
        "suspected [" + string.Join(", ", r.Suspected.Keys.OrderBy(a => a, StringComparer.Ordinal)) + "] ruled out [" +
        string.Join(", ", r.RuledOut.Keys.OrderBy(a => a, StringComparer.Ordinal)) + "]";

    [Fact]
    public void StudyB8R04_ReanalysisMatchesTheStoredAnalysis_AndDependsOnTheRuleoutSetting()
    {
        using var iso = new IsolatedDatabase();
        var scenario = StudyScenarios.All.Single(s => s.Id == "B8-R04");
        AntibodyStudyRunner.BuildDatabase(iso.Db, new[] { scenario });
        var sid = AntibodyStudyRunner.SpecimenId(scenario);

        // The storing analysis and a later one (which can read what the first stored) agree.
        var first = iso.Analyzer.AnalyzeSpecimen(sid);
        var again = new AntibodyAnalyzer(iso.Db).AnalyzeSpecimen(sid, updateDb: false);
        Assert.Equal(Signature(first), Signature(again));
        Assert.Equal(new[] { "anti-Fya" }, first.Suspected.Keys.ToArray());

        // Why the settings writers must not run beside the study: one changed preference changes the answer.
        var previous = AppSettings.Current.DefaultMinRuleoutCount;
        try
        {
            AppSettings.Current.DefaultMinRuleoutCount = previous == 3 ? 1 : 3;
            var changed = iso.Analyzer.AnalyzeSpecimen(sid, updateDb: false);
            Assert.NotEqual(Signature(first), Signature(changed));
        }
        finally
        {
            AppSettings.Current.DefaultMinRuleoutCount = previous;
        }
        Assert.Equal(Signature(first), Signature(iso.Analyzer.AnalyzeSpecimen(sid, updateDb: false)));
    }
}
