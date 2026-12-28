using System.IO;
using System.Text;

namespace HemoIQ.Validation.Study;

/// <summary>
/// The committed study baseline (study-baseline.txt beside this file): the verdict of every
/// scenario when the baseline was last accepted. The study test fails when the correct count
/// drops below the baseline, or when a scenario that was Correct is no longer Correct.
/// Improvements pass; accept them by regenerating the file with
/// <c>HEMOIQ_STUDY_WRITE_BASELINE=1 dotnet test --filter FullyQualifiedName~AntibodyStudyTests</c>.
/// The file is also embedded in the application (<see cref="Embedded"/>), so the built-in
/// self-test (#45, #46) checks the installed program against the same baseline.
/// </summary>
public static class StudyBaseline
{
    public const string FileName = "study-baseline.txt";
    public const string WriteVariable = "HEMOIQ_STUDY_WRITE_BASELINE";

    /// <summary>The manifest resource name of the embedded copy (HemoIQ.csproj).</summary>
    public const string ResourceName = "HemoIQ.Validation.Study.study-baseline.txt";

    /// <summary>The baseline embedded in this build of the application.</summary>
    public static Dictionary<string, StudyVerdict> Embedded()
    {
        using var stream = typeof(StudyBaseline).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("The study baseline is not embedded (" + ResourceName + ").");
        using var reader = new StreamReader(stream);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line) lines.Add(line);
        return Parse(lines);
    }

    public static string DefaultPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HemoIQ", "HemoIQ.csproj")))
            dir = dir.Parent;
        if (dir == null) throw new InvalidOperationException("Repository root not found above " + AppContext.BaseDirectory);
        return Path.Combine(dir.FullName, "HemoIQ", "Validation", "Study", FileName);
    }

    /// <summary>Reads "ID Verdict" lines; blank lines and lines starting with # are ignored.</summary>
    public static Dictionary<string, StudyVerdict> Parse(IEnumerable<string> lines)
    {
        var map = new Dictionary<string, StudyVerdict>(StringComparer.Ordinal);
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 || !Enum.TryParse<StudyVerdict>(parts[1], out var verdict))
                throw new FormatException($"Bad baseline line: \"{raw}\" (expected \"ID Verdict\").");
            map[parts[0]] = verdict;
        }
        return map;
    }

    public static string Format(IReadOnlyList<StudyOutcome> outcomes)
    {
        var sb = new StringBuilder();
        int correct = outcomes.Count(o => o.Verdict == StudyVerdict.Correct);
        sb.AppendLine("# HemoIQ antibody identification study: accepted verdict per scenario.");
        sb.AppendLine($"# {correct} correct, {outcomes.Count(o => o.Verdict == StudyVerdict.Partial)} partial, " +
                      $"{outcomes.Count(o => o.Verdict == StudyVerdict.Miss)} missed of {outcomes.Count}.");
        sb.AppendLine($"# The study test fails if the correct count drops below {correct} or a Correct scenario regresses.");
        sb.AppendLine($"# Regenerate after an accepted change: {WriteVariable}=1 dotnet test --filter FullyQualifiedName~AntibodyStudyTests");
        foreach (var o in outcomes)
            sb.AppendLine($"{o.Scenario.Id} {o.Verdict}");
        return sb.ToString();
    }

    /// <summary>
    /// The regressions against the baseline: fewer correct scenarios than the baseline, and every
    /// baseline-Correct scenario that is now Partial, Miss or missing. Empty when the gate passes.
    /// </summary>
    public static List<string> Regressions(IReadOnlyDictionary<string, StudyVerdict> baseline, IReadOnlyList<StudyOutcome> outcomes)
    {
        var problems = new List<string>();
        int baselineCorrect = baseline.Count(kv => kv.Value == StudyVerdict.Correct);
        int correct = outcomes.Count(o => o.Verdict == StudyVerdict.Correct);
        if (correct < baselineCorrect)
            problems.Add($"Correct scenarios dropped from {baselineCorrect} (baseline) to {correct}.");
        var now = outcomes.ToDictionary(o => o.Scenario.Id, StringComparer.Ordinal);
        foreach (var (id, verdict) in baseline.Where(kv => kv.Value == StudyVerdict.Correct).OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (!now.TryGetValue(id, out var o))
                problems.Add($"{id}: Correct in the baseline but no longer in the study.");
            else if (o.Verdict != StudyVerdict.Correct)
                problems.Add($"{id} ({o.Scenario.Title}): Correct in the baseline, now {o.Verdict}: {string.Join("; ", o.Problems)}");
        }
        return problems;
    }
}
