using System;
using System.Collections.Generic;
using System.IO;

namespace HemoIQ.Services
{
    /// <summary>What the command line asks HemoIQ to do instead of, or as well as, opening the main window.</summary>
    public enum LaunchMode
    {
        /// <summary>The normal application on the workstation's database.</summary>
        Normal,
        /// <summary>
        /// UI automation (#44): the main window on a throwaway SQLite database named with <c>--database</c>;
        /// settings, logs and drafts live beside it, and first-run prompts are suppressed.
        /// </summary>
        UiTest,
        /// <summary><c>--self-test</c> (#45, #46): run the built-in self-test on an in-memory database and exit 0 (passed) or 1.</summary>
        SelfTest,
        /// <summary><c>--validation-report &lt;folder&gt;</c> (#45): write the IQ/OQ evidence bundle and exit 0 (passed) or 1.</summary>
        ValidationReport,
        /// <summary><c>--export &lt;kind&gt; ...</c> (#33): write an export file from the configured database (read-only) and exit; parsed by <see cref="Exports.ExportCommandLine"/>.</summary>
        Export,
    }

    /// <summary>
    /// The parsed command line (#44, #45, #46). Immutable; registered in <see cref="AppServices"/> so the
    /// main window can tell a UI-automation run from a laboratory one.
    /// <list type="bullet">
    /// <item><c>--ui-test --database &lt;file&gt;</c>: refuses to run without an explicit database path and refuses any
    /// path inside the user's own data folder (%AppData%\HemoIQ), so automation can never open laboratory data.</item>
    /// <item><c>--self-test [result file]</c>: exit code 0 when every check passed, 1 otherwise.</item>
    /// <item><c>--validation-report &lt;folder&gt; [--manifest &lt;release-manifest.json&gt;] [--skip-study]</c>.</item>
    /// <item><c>--export &lt;kind&gt; --from --to --out</c> (#33): its own arguments are parsed by <see cref="Exports.ExportCommandLine"/>.</item>
    /// </list>
    /// </summary>
    public sealed class LaunchOptions
    {
        public const string DatabaseFlag = "--database";
        public const string UiTestFlag = "--ui-test";
        public const string SelfTestFlag = "--self-test";
        public const string ValidationReportFlag = "--validation-report";
        public const string ManifestFlag = "--manifest";
        public const string SkipStudyFlag = "--skip-study";

        /// <summary>The options of a normal start.</summary>
        public static LaunchOptions Normal { get; } = new(LaunchMode.Normal, null, null, null, false);

        private LaunchOptions(LaunchMode mode, string? databasePath, string? outputPath, string? manifestPath, bool skipStudy)
        {
            Mode = mode;
            DatabasePath = databasePath;
            OutputPath = outputPath;
            ManifestPath = manifestPath;
            SkipStudy = skipStudy;
        }

        public LaunchMode Mode { get; }

        /// <summary>The throwaway database of a UI-test run (a full path); null otherwise.</summary>
        public string? DatabasePath { get; }

        /// <summary>The self-test result file or the validation-report folder (a full path), when given.</summary>
        public string? OutputPath { get; }

        /// <summary>A release-manifest.json to check in the validation report; when null, one beside the program is used if present.</summary>
        public string? ManifestPath { get; }

        /// <summary>Leave the antibody study out of the self-test (quicker; the report says it was not run).</summary>
        public bool SkipStudy { get; }

        public bool IsUiTest => Mode == LaunchMode.UiTest;

        /// <summary>
        /// The folder used as the HemoIQ data folder in a UI-test run: the database's own folder, so
        /// settings.json, logs, drafts and backups stay beside the throwaway database.
        /// </summary>
        public string? SandboxRoot => IsUiTest ? Path.GetDirectoryName(DatabasePath) : null;

        /// <summary>
        /// Parses the command line. Returns false with a message when the arguments are refused (the
        /// application then exits with code 2 and opens nothing). Unknown arguments are ignored, as before.
        /// </summary>
        /// <param name="userDataRoot">The real per-user data folder (%AppData%\HemoIQ) that a UI test must never use.</param>
        public static bool TryParse(IReadOnlyList<string> args, string userDataRoot, out LaunchOptions options, out string? error)
        {
            ArgumentNullException.ThrowIfNull(args);
            options = Normal;
            error = null;
            string? database = null, output = null, manifest = null;
            bool uiTest = false, selfTest = false, report = false, skipStudy = false, databaseGiven = false;
            for (var i = 0; i < args.Count; i++)
            {
                var a = args[i];
                string? NextValue() => i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : null;
                if (Is(a, DatabaseFlag)) { databaseGiven = true; database = NextValue(); }
                else if (Is(a, UiTestFlag)) uiTest = true;
                else if (Is(a, SelfTestFlag)) { selfTest = true; output = NextValue() ?? output; }
                else if (Is(a, ValidationReportFlag)) { report = true; output = NextValue(); if (output == null) { error = "--validation-report needs the folder to write the report to."; return false; } }
                else if (Is(a, ManifestFlag)) { manifest = NextValue(); if (manifest == null) { error = "--manifest needs the path of release-manifest.json."; return false; } }
                else if (Is(a, SkipStudyFlag)) skipStudy = true;
            }

            var export = Exports.ExportCommandLine.IsExportCommand(args);
            var modes = (uiTest ? 1 : 0) + (selfTest ? 1 : 0) + (report ? 1 : 0) + (export ? 1 : 0);
            if (modes > 1)
            {
                error = "Use only one of --ui-test, --self-test, --validation-report and --export.";
                return false;
            }
            if (databaseGiven && !uiTest)
            {
                error = "--database is only accepted together with --ui-test.";
                return false;
            }
            if (uiTest)
            {
                if (string.IsNullOrWhiteSpace(database))
                {
                    error = "--ui-test needs an explicit throwaway database: --ui-test --database <path to a .db file>.";
                    return false;
                }
                string full;
                try
                {
                    full = Path.GetFullPath(database);
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    error = $"--database: '{database}' is not a valid path ({ex.Message}).";
                    return false;
                }
                if (IsInside(full, userDataRoot))
                {
                    error = $"--ui-test refuses a database in the HemoIQ data folder ({userDataRoot}). Use a temporary folder.";
                    return false;
                }
                if (Path.GetDirectoryName(full) is not { Length: > 0 } dir || IsSameOrRoot(dir))
                {
                    error = "--ui-test needs the database in its own folder (not a drive root).";
                    return false;
                }
                options = new LaunchOptions(LaunchMode.UiTest, full, null, null, false);
                return true;
            }
            if (selfTest)
            {
                options = new LaunchOptions(LaunchMode.SelfTest, null, output == null ? null : Path.GetFullPath(output), null, skipStudy);
                return true;
            }
            if (export)
            {
                options = new LaunchOptions(LaunchMode.Export, null, null, null, false);
                return true;
            }
            if (report)
            {
                options = new LaunchOptions(LaunchMode.ValidationReport, null, Path.GetFullPath(output!),
                    manifest == null ? null : Path.GetFullPath(manifest), skipStudy);
                return true;
            }
            return true;
        }

        private static bool Is(string arg, string flag) => string.Equals(arg, flag, StringComparison.OrdinalIgnoreCase);

        private static bool IsSameOrRoot(string dir) => string.Equals(Path.GetPathRoot(dir), dir, StringComparison.OrdinalIgnoreCase);

        /// <summary>True when <paramref name="path"/> is <paramref name="folder"/> or inside it (file names compared ignoring case, as Windows does).</summary>
        public static bool IsInside(string path, string folder)
        {
            if (string.IsNullOrWhiteSpace(folder)) return false;
            var p = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var f = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(p, f, StringComparison.OrdinalIgnoreCase) ||
                   p.StartsWith(f + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
    }
}
