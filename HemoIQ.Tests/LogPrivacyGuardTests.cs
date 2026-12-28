using System.Text;
using System.Text.RegularExpressions;

namespace HemoIQ.Tests;

/// <summary>
/// No PHI in the application log (#47). Every log call in HemoIQ/ (AppLog.Debug/Info/Warn/Error and
/// ILogger.LogXxx) is scanned: the code it logs (interpolation holes and concatenated expressions, not the
/// literal text) must not name a patient field: MRN, patient, name parts, birth date, SSN, accession,
/// phenotype, genotype, comment or notes. Log a count, an id the audit trail can resolve (an HL7 control id,
/// a migration number) or a status instead.
/// </summary>
public class LogPrivacyGuardTests
{
    private static readonly string[] PatientFields =
    {
        "mrn", "patient", "firstname", "lastname", "middlename", "dateofbirth", "birthdate", "dob", "ssn",
        "accession", "phenotype", "genotype", "comment", "notes",
    };

    private static readonly Regex LogCall = new(
        @"\bAppLog\.(?:Debug|Info|Warn|Error)\s*\(|\.Log(?:Trace|Debug|Information|Warning|Error|Critical)\s*\(",
        RegexOptions.Compiled);

    private static readonly Regex Identifier = new(@"[A-Za-z_][A-Za-z0-9_]*", RegexOptions.Compiled);

    /// <summary>The argument text of the call starting at <paramref name="open"/> (just after its '(').</summary>
    internal static string Arguments(string text, int open)
    {
        var depth = 1;
        var i = open;
        var inString = false;
        var verbatim = false;
        while (i < text.Length && depth > 0)
        {
            var c = text[i];
            if (inString)
            {
                if (c == '\\' && !verbatim) i++;
                else if (c == '"') inString = false;
            }
            else if (c == '"')
            {
                inString = true;
                verbatim = i > 0 && text[i - 1] == '@';
            }
            else if (c == '(') depth++;
            else if (c == ')') depth--;
            i++;
        }
        return text[open..Math.Max(open, i - 1)];
    }

    /// <summary>The code of the arguments: literal text removed, interpolation holes kept.</summary>
    internal static string CodeOnly(string args)
    {
        var sb = new StringBuilder();
        var i = 0;
        while (i < args.Length)
        {
            var c = args[i];
            if (c != '"')
            {
                sb.Append(c);
                i++;
                continue;
            }
            var interpolated = i > 0 && (args[i - 1] == '$' || i > 1 && args[i - 2] == '$');
            var verbatim = i > 0 && (args[i - 1] == '@' || i > 1 && args[i - 2] == '@');
            i++;
            var hole = 0;
            while (i < args.Length)
            {
                var d = args[i];
                if (hole > 0)
                {
                    if (d == '{') hole++;
                    else if (d == '}') hole--;
                    if (hole > 0) sb.Append(d);
                    else sb.Append(' ');
                    i++;
                    continue;
                }
                if (d == '\\' && !verbatim) { i += 2; continue; }
                if (interpolated && d == '{')
                {
                    if (i + 1 < args.Length && args[i + 1] == '{') { i += 2; continue; }
                    hole = 1;
                    i++;
                    continue;
                }
                if (d == '"') { i++; break; }
                i++;
            }
            sb.Append(' ');
        }
        return sb.ToString();
    }

    internal static List<string> PatientFieldsIn(string code) =>
        Identifier.Matches(code).Select(m => m.Value.ToLowerInvariant())
            .Where(id => PatientFields.Any(f => id.Contains(f, StringComparison.Ordinal)))
            .Distinct(StringComparer.Ordinal).ToList();

    [Fact]
    public void LogCalls_DoNotWritePatientFields()
    {
        var root = Path.Combine(ValidationAndOperationsTests.RepoRoot(), "HemoIQ");
        var sep = Path.DirectorySeparatorChar;
        var found = new List<string>();
        var calls = 0;
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{sep}obj{sep}", StringComparison.Ordinal) || file.Contains($"{sep}bin{sep}", StringComparison.Ordinal)) continue;
            var text = File.ReadAllText(file);
            foreach (Match m in LogCall.Matches(text))
            {
                calls++;
                var args = Arguments(text, m.Index + m.Length);
                var fields = PatientFieldsIn(CodeOnly(args));
                if (fields.Count > 0)
                    found.Add($"{Path.GetFileName(file)}: {m.Value}{args.Trim()}) logs {string.Join(", ", fields)}");
            }
        }
        Assert.True(calls > 20, $"Only {calls} log calls found: the scan is broken.");
        Assert.True(found.Count == 0, "Log calls that write patient data (log a count or an id instead):\n" + string.Join("\n", found));
    }

    [Fact]
    public void Guard_DetectsPatientFields_ButNotLiteralText()
    {
        static List<string> Scan(string call)
        {
            var m = LogCall.Match(call);
            return PatientFieldsIn(CodeOnly(Arguments(call, m.Index + m.Length)));
        }
        Assert.Equal(new[] { "mrn" }, Scan("AppLog.Info($\"Saved {mrn} now\");"));
        Assert.Equal(new[] { "patientname" }, Scan("AppLog.Error(\"x \" + patientName, ex);"));
        Assert.Equal(new[] { "accession" }, Scan("_log.LogWarning(\"Specimen {Id}\", specimen.Accession);"));
        Assert.Empty(Scan("AppLog.Info(\"The patient MRN is not logged\");"));
        Assert.Empty(Scan("AppLog.Info($\"HL7 message {controlId} written ({fileName})\");"));
        Assert.Empty(Scan("AppLog.Info($\"{{literal braces}} {count} item(s)\");"));
    }
}
