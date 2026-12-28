using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace HemoIQ.Services.Logging
{
    /// <summary>
    /// The minimum level the file sink writes (#47). One instance per process, held by <see cref="AppLog"/>;
    /// the level follows the workstation's Preferences (<see cref="Models.LabSettings.LogLevel"/>).
    /// </summary>
    public sealed class LogLevelSwitch
    {
        private volatile int _level = (int)LogLevel.Information;

        public LogLevel MinimumLevel
        {
            get => (LogLevel)_level;
            set => _level = (int)value;
        }

        /// <summary>The levels offered in Preferences, quietest last.</summary>
        public static IReadOnlyList<string> Names { get; } = new[] { "Debug", "Information", "Warning", "Error" };

        /// <summary>A Preferences value as a level; Information for anything unknown.</summary>
        public static LogLevel Parse(string? name) =>
            Enum.TryParse<LogLevel>(name?.Trim(), ignoreCase: true, out var level) && Names.Contains(level.ToString(), StringComparer.Ordinal)
                ? level : LogLevel.Information;

        public static string Normalize(string? name) => Parse(name).ToString();
    }

    /// <summary>
    /// A rolling file sink for Microsoft.Extensions.Logging (#47), written here rather than taken from a
    /// logging package. One file per day (<c>hemoiq-yyyyMMdd.log</c>); a file that reaches
    /// <see cref="MaxFileBytes"/> rolls over to <c>hemoiq-yyyyMMdd.1.log</c>, <c>.2.log</c> …; only the newest
    /// <see cref="MaxFiles"/> files are kept. Each line holds the time, level, software version, category,
    /// message and, for a structured message, its named values as JSON.
    /// <para>
    /// Never write patient data: no MRN, name, birth date, accession, grade, comment or note
    /// (LogPrivacyGuardTests scans every log call). Writing never throws: logging must not break clinical work.
    /// </para>
    /// </summary>
    public sealed class RollingFileLoggerProvider : ILoggerProvider
    {
        public const string FilePrefix = "hemoiq-";
        public const long DefaultMaxFileBytes = 5L * 1024 * 1024;
        public const int DefaultMaxFiles = 30;

        private readonly Func<string> _directory;
        private readonly LogLevelSwitch _level;
        private readonly Func<DateTime> _clock;
        private readonly object _gate = new();

        /// <param name="directory">Resolved at each write, so a data-folder override made at startup is honoured.</param>
        public RollingFileLoggerProvider(Func<string> directory, LogLevelSwitch level, Func<DateTime>? clock = null,
            long maxFileBytes = DefaultMaxFileBytes, int maxFiles = DefaultMaxFiles)
        {
            _directory = directory ?? throw new ArgumentNullException(nameof(directory));
            _level = level ?? throw new ArgumentNullException(nameof(level));
            _clock = clock ?? (() => DateTime.Now);
            MaxFileBytes = Math.Max(1024, maxFileBytes);
            MaxFiles = Math.Max(1, maxFiles);
        }

        public long MaxFileBytes { get; }

        public int MaxFiles { get; }

        public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

        public void Dispose()
        {
            // Every write opens and closes the file: nothing to flush.
        }

        /// <summary>The log files in <paramref name="directory"/>, newest first (this sink's and the earlier app-*.log).</summary>
        public static IReadOnlyList<FileInfo> LogFiles(string directory)
        {
            if (!Directory.Exists(directory)) return Array.Empty<FileInfo>();
            return new DirectoryInfo(directory).EnumerateFiles("*.log")
                .Where(f => f.Name.StartsWith(FilePrefix, StringComparison.OrdinalIgnoreCase) ||
                            f.Name.StartsWith("app-", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        internal void Write(LogLevel level, string category, string message, Exception? exception,
            IReadOnlyList<KeyValuePair<string, object?>>? values)
        {
            if (level == LogLevel.None || level < _level.MinimumLevel) return;
            try
            {
                var now = _clock();
                var line = Format(now, level, category, message, exception, values);
                lock (_gate)
                {
                    var dir = _directory();
                    Directory.CreateDirectory(dir);
                    var path = CurrentFile(dir, now, Encoding.UTF8.GetByteCount(line));
                    File.AppendAllText(path, line, Encoding.UTF8);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
                                           or System.Security.SecurityException)
            {
                // Logging must never break clinical workflow.
            }
        }

        /// <summary>One log line (with a trailing newline).</summary>
        public static string Format(DateTime time, LogLevel level, string category, string message, Exception? exception,
            IReadOnlyList<KeyValuePair<string, object?>>? values)
        {
            var sb = new StringBuilder();
            sb.Append(time.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture))
              .Append(" [").Append(Abbreviation(level)).Append("] v").Append(SoftwareIdentity.Version)
              .Append(' ').Append(category).Append(": ")
              .Append(OneLine(message));
            var named = values?.Where(v => v.Key != "{OriginalFormat}").ToList();
            if (named is { Count: > 0 })
            {
                var dict = new SortedDictionary<string, string?>(StringComparer.Ordinal);
                foreach (var (k, v) in named)
                    dict[k] = v is IFormattable f ? f.ToString(null, CultureInfo.InvariantCulture) : v?.ToString();
                sb.Append(' ').Append(JsonSerializer.Serialize(dict));
            }
            if (exception != null)
                sb.Append(" | ").Append(exception.GetType().Name).Append(": ").Append(OneLine(exception.Message));
            sb.Append(Environment.NewLine);
            return sb.ToString();
        }

        private static string OneLine(string text) => text.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);

        private static string Abbreviation(LogLevel level) => level switch
        {
            LogLevel.Trace => "TRC",
            LogLevel.Debug => "DBG",
            LogLevel.Information => "INF",
            LogLevel.Warning => "WRN",
            LogLevel.Error => "ERR",
            LogLevel.Critical => "CRT",
            _ => "---",
        };

        /// <summary>The file to append to: today's, or the next roll-over when it would pass the size limit.</summary>
        private string CurrentFile(string dir, DateTime now, int nextBytes)
        {
            var stem = FilePrefix + now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            var path = Path.Combine(dir, stem + ".log");
            var index = 0;
            while (File.Exists(path) && new FileInfo(path).Length + nextBytes > MaxFileBytes)
            {
                index++;
                path = Path.Combine(dir, stem + "." + index.ToString(CultureInfo.InvariantCulture) + ".log");
            }
            if (!File.Exists(path)) Prune(dir);
            return path;
        }

        /// <summary>Keeps the newest <see cref="MaxFiles"/> - 1 files before a new one is started.</summary>
        private void Prune(string dir)
        {
            foreach (var old in LogFiles(dir).Skip(MaxFiles - 1))
            {
                try
                {
                    old.Delete();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Another process has it open; try again at the next roll-over.
                }
            }
        }

        private sealed class FileLogger : ILogger
        {
            private readonly RollingFileLoggerProvider _owner;
            private readonly string _category;

            public FileLogger(RollingFileLoggerProvider owner, string category)
            {
                _owner = owner;
                _category = category;
            }

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && logLevel >= _owner._level.MinimumLevel;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (!IsEnabled(logLevel)) return;
                ArgumentNullException.ThrowIfNull(formatter);
                _owner.Write(logLevel, _category, formatter(state, exception), exception,
                    state as IReadOnlyList<KeyValuePair<string, object?>>);
            }
        }
    }
}
