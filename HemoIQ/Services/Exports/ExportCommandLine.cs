using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace HemoIQ.Services.Exports
{
    /// <summary>A parsed <c>HemoIQ.exe --export</c> command.</summary>
    public sealed record ExportCommand(DataExportKind Kind, DateTime From, DateTime To, string OutPath);

    /// <summary>
    /// Parses <c>HemoIQ.exe --export &lt;identifications|turnaround|prevalence&gt; [--from DATE] [--to DATE] --out PATH</c> (#33).
    /// DATE is yyyy-MM-dd, <c>today</c>, <c>yesterday</c> or <c>-N</c> (N days ago); both default to yesterday,
    /// so a nightly Windows Task Scheduler job needs only the kind and the output path. PATH ends in .csv or .xlsx.
    /// </summary>
    public static class ExportCommandLine
    {
        public const string Flag = "--export";

        public const string Usage =
            "Usage: HemoIQ.exe --export <identifications|turnaround|prevalence> [--from DATE] [--to DATE] --out PATH\n" +
            "  DATE: yyyy-MM-dd, today, yesterday or -N (N days ago); both default to yesterday.\n" +
            "  PATH: a .csv or .xlsx file; the folder must exist. An existing file is replaced.\n" +
            "The configured database is opened read-only. Exit codes: 0 written, 1 bad arguments, 2 export failed, 3 database not opened.";

        public static bool IsExportCommand(IReadOnlyList<string> args) =>
            args.Any(a => string.Equals(a, Flag, StringComparison.OrdinalIgnoreCase));

        public static bool TryParse(IReadOnlyList<string> args, DateTime today, out ExportCommand? command, out string error)
        {
            command = null;
            error = string.Empty;
            string? kindText = null, fromText = null, toText = null, outPath = null;
            for (var i = 0; i < args.Count; i++)
            {
                var a = args[i];
                string? Next()
                {
                    if (i + 1 >= args.Count || args[i + 1].StartsWith("--", StringComparison.Ordinal)) return null;
                    return args[++i];
                }
                switch (a.ToLowerInvariant())
                {
                    case Flag:
                        kindText = Next();
                        if (kindText == null) { error = "--export needs a kind: identifications, turnaround or prevalence."; return false; }
                        break;
                    case "--from":
                        fromText = Next();
                        if (fromText == null) { error = "--from needs a date."; return false; }
                        break;
                    case "--to":
                        toText = Next();
                        if (toText == null) { error = "--to needs a date."; return false; }
                        break;
                    case "--out":
                        outPath = Next();
                        if (outPath == null) { error = "--out needs a file path."; return false; }
                        break;
                    default:
                        error = $"Unknown argument \"{a}\".";
                        return false;
                }
            }
            if (kindText == null) { error = "--export is missing."; return false; }
            if (!DataExportService.TryParseKind(kindText, out var kind))
            {
                error = $"\"{kindText}\" is not an export kind (identifications, turnaround or prevalence).";
                return false;
            }
            var yesterday = today.Date.AddDays(-1);
            if (!TryDate(fromText, today, yesterday, out var from)) { error = $"--from \"{fromText}\" is not a date (yyyy-MM-dd, today, yesterday or -N)."; return false; }
            if (!TryDate(toText, today, yesterday, out var to)) { error = $"--to \"{toText}\" is not a date (yyyy-MM-dd, today, yesterday or -N)."; return false; }
            if (to < from) { error = "--to is before --from."; return false; }
            if (string.IsNullOrWhiteSpace(outPath)) { error = "--out is missing."; return false; }
            var ext = Path.GetExtension(outPath);
            if (!string.Equals(ext, ".csv", StringComparison.OrdinalIgnoreCase) && !string.Equals(ext, ".xlsx", StringComparison.OrdinalIgnoreCase))
            {
                error = "--out must end in .csv or .xlsx.";
                return false;
            }
            command = new ExportCommand(kind, from, to, outPath);
            return true;
        }

        /// <summary>
        /// Runs a parsed command: opens the database with <paramref name="openReadOnly"/>, checks that the
        /// Windows login is a registered HemoIQ user (once users are registered), refuses the training
        /// workspace, writes the file and returns the exit code. Messages go to <paramref name="output"/>.
        /// The database is read-only, so the export is recorded in the application log, not the audit trail.
        /// </summary>
        public static int Execute(ExportCommand command, Func<Data.DatabaseService> openReadOnly, TextWriter output, DateTime now)
        {
            ArgumentNullException.ThrowIfNull(command);
            ArgumentNullException.ThrowIfNull(openReadOnly);
            ArgumentNullException.ThrowIfNull(output);
            Data.DatabaseService db;
            try
            {
                db = openReadOnly();
            }
            catch (Exception ex) when (ex is System.Data.Common.DbException or InvalidOperationException or ArgumentException or IOException)
            {
                output.WriteLine("The HemoIQ database could not be opened: " + ex.Message);
                AppLog.Error("Command-line export: database not opened", ex);
                return 3;
            }
            using (db)
            {
                try
                {
                    if (!db.IsReadOnly)
                        throw new InvalidOperationException("Exports open the database read-only.");
                    if (AccessControl.RegistryEnabled(db) && AccessControl.CurrentUser(db) is not { Active: true })
                        throw new UnauthorizedAccessException($"{AccessControl.CurrentLogin(db)} is not a registered HemoIQ user.");
                    var rows = DataExportService.Write(db, command.Kind, command.From, command.To, command.OutPath, now);
                    var message = $"{DataExportService.KindName(command.Kind)} {command.From:yyyy-MM-dd} to {command.To:yyyy-MM-dd}: " +
                                  $"{rows} row(s) written to {Path.GetFullPath(command.OutPath)}.";
                    output.WriteLine(message);
                    AppLog.Info($"Command-line export by {AccessControl.CurrentLogin(db)} from {db.DatabaseDisplayName}: " +
                                DataExportService.AuditJson(command.Kind, command.From, command.To, Path.GetFileName(command.OutPath), rows));
                    return 0;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                               or ArgumentException or System.Data.Common.DbException)
                {
                    output.WriteLine("Export failed: " + ex.Message);
                    AppLog.Error("Command-line export failed", ex);
                    return 2;
                }
            }
        }

        private static bool TryDate(string? text, DateTime today, DateTime fallback, out DateTime value)
        {
            value = fallback;
            if (text == null) return true;
            var t = text.Trim().ToLowerInvariant();
            if (t == "today") { value = today.Date; return true; }
            if (t == "yesterday") { value = today.Date.AddDays(-1); return true; }
            if (t.StartsWith('-') && int.TryParse(t[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n <= 3650)
            {
                value = today.Date.AddDays(-n);
                return true;
            }
            return DateTime.TryParseExact(t, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
        }
    }
}
