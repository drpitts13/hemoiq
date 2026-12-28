using System;
using System.IO;
using HemoIQ.Services.Logging;
using Microsoft.Extensions.Logging;

namespace HemoIQ.Services
{
    /// <summary>
    /// Local application log (#47): Microsoft.Extensions.Logging with HemoIQ's own rolling file sink
    /// (<see cref="RollingFileLoggerProvider"/>) in the data folder's <c>logs</c> folder. <see cref="Info"/>,
    /// <see cref="Warn"/> and <see cref="Error"/> stay for the existing call sites; new code may take an
    /// <see cref="ILogger{T}"/> from the composition root (<see cref="AppServices"/> registers <see cref="Factory"/>).
    /// <para>
    /// Do not write PHI: no MRN, patient name, birth date, accession, grade, comment or note.
    /// LogPrivacyGuardTests scans every log call for patient fields.
    /// </para>
    /// </summary>
    public static class AppLog
    {
        public const string DefaultCategory = "HemoIQ";

        public static string LogDirectory =>
            Path.Combine(AppDataPaths.Root, "logs");

        /// <summary>The level the file sink writes; follows Preferences (<see cref="Models.LabSettings.LogLevel"/>).</summary>
        public static LogLevelSwitch Level { get; } = new();

        /// <summary>The process's logger factory (one rolling file sink).</summary>
        public static ILoggerFactory Factory { get; } = LoggerFactory.Create(builder => builder
            .SetMinimumLevel(LogLevel.Trace)
            .AddProvider(new RollingFileLoggerProvider(() => LogDirectory, Level)));

        private static readonly ILogger Default = Factory.CreateLogger(DefaultCategory);

        /// <summary>A logger for a category (the class name).</summary>
        public static ILogger For<T>() => Factory.CreateLogger<T>();

        /// <summary>Applies the Preferences log level ("Debug", "Information", "Warning" or "Error").</summary>
        public static void ApplyLevel(string? name) => Level.MinimumLevel = LogLevelSwitch.Parse(name);

        public static void Debug(string message) => Write(LogLevel.Debug, message, null);

        public static void Info(string message) => Write(LogLevel.Information, message, null);

        public static void Warn(string message, Exception? ex = null) => Write(LogLevel.Warning, message, ex);

        public static void Error(string message, Exception? ex = null) => Write(LogLevel.Error, message, ex);

        private static void Write(LogLevel level, string message, Exception? ex)
        {
            try
            {
                // The message is already text: log it as is, not as a message template.
                Default.Log(level, default, message, ex, static (m, _) => m);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // Logging must never break clinical workflow.
            }
        }
    }
}
