using System;
using System.IO;
using HemoIQ.Data;

namespace HemoIQ.Services
{
    /// <summary>
    /// <c>HemoIQ.exe --move-to-sqlserver "connection string" [--from file.db] [--test]
    /// [--use-on-this-workstation] [--report report.txt]</c>: the Tools → Move Database to SQL Server
    /// move, for IT to run without the window. Returns the process exit code: 0 moved (or tested) and
    /// checked, 1 failed (nothing saved), 2 the command line is wrong.
    /// </summary>
    public static class MoveToSqlServerCommand
    {
        /// <summary>Writes each step as it happens, on the calling thread (Progress&lt;T&gt; would post it later).</summary>
        private sealed class LineProgress(TextWriter output) : IProgress<string>
        {
            public void Report(string value) => output.WriteLine(value);
        }

        public const string Switch = "--move-to-sqlserver";

        public static bool Requested(string[] args) =>
            Array.FindIndex(args, a => a.Equals(Switch, StringComparison.OrdinalIgnoreCase)) >= 0;

        public static int Run(string[] args, TextWriter output)
        {
            string? connection = null, from = null, reportPath = null;
            bool test = false, use = false;
            for (var i = 0; i < args.Length; i++)
            {
                string? Next() => i + 1 < args.Length ? args[++i] : null;
                switch (args[i].ToLowerInvariant())
                {
                    case Switch: connection = Next(); break;
                    case "--from": from = Next(); break;
                    case "--report": reportPath = Next(); break;
                    case "--test": test = true; break;
                    case "--use-on-this-workstation": use = true; break;
                }
            }

            from ??= DatabaseService.DefaultDbPath();
            reportPath ??= Path.Combine(Path.GetDirectoryName(Path.GetFullPath(from)) ?? ".",
                $"HemoIQ-move-to-sqlserver-{DateTime.Now:yyyyMMdd-HHmmss}.txt");

            int Finish(int code, string text)
            {
                output.WriteLine(text);
                try
                {
                    File.WriteAllText(reportPath, text + Environment.NewLine);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    output.WriteLine($"Could not write the report to {reportPath}: {ex.Message}");
                }
                return code;
            }

            if (string.IsNullOrWhiteSpace(connection) || connection.StartsWith("--", StringComparison.Ordinal))
                return Finish(2, $"Give the SQL Server connection string after {Switch}, for example:\n" +
                                 $"  HemoIQ.exe {Switch} \"Server=bloodbank-sql;Database=HemoIQ;Integrated Security=True;Encrypt=True\" --test");
            if (use && test)
                return Finish(2, "--use-on-this-workstation cannot be combined with --test: a test move saves nothing to use.");

            try
            {
                var target = DatabaseTarget.ForSqlServer(connection);
                if (!File.Exists(from))
                    return Finish(1, $"The SQLite database {from} does not exist. Name it with --from.");

                // The move needs an administrator of the database being moved, as in the window.
                using (var source = new DatabaseService(from))
                    AccessControl.Demand(source, Permission.MoveDatabase);

                SettingsService.Load();
                var report = SqlServerMigration.Run(from, target, commit: !test,
                    SettingsService.LabWideJson(AppSettings.Current), AccessControl.CurrentLogin,
                    new LineProgress(output));
                var text = report.ToText();
                if (use)
                    text += $"{Environment.NewLine}This workstation now uses the SQL Server database " +
                            $"({DatabaseTarget.SaveSqlServerConfiguration(connection)}).";
                AppLog.Info($"Database move ({(test ? "test" : "committed")}) to {target.Describe()}: {report.TotalRows} rows.");
                return Finish(0, text);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Microsoft.Data.SqlClient.SqlException
                                           or IOException or UnauthorizedAccessException or ArgumentException)
            {
                AppLog.Error("Database move failed", ex);
                return Finish(1, "The move did not complete. Nothing was saved in SQL Server." + Environment.NewLine + ex.Message);
            }
        }
    }
}
