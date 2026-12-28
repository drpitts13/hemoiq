using System;
using System.IO;
using System.Text.Json;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>
    /// The workstation's lab settings (settings.json): the current values, a change notification,
    /// and loading and saving. Classes that take an <see cref="ISettingsProvider"/> read it instead of
    /// the <see cref="AppSettings"/> facade.
    /// </summary>
    public interface ISettingsProvider
    {
        LabSettings Current { get; set; }

        event EventHandler? Changed;

        void RaiseChanged();

        /// <summary>Reads the settings file; keeps defaults when it is missing or corrupt. Raises <see cref="Changed"/>.</summary>
        void Load(string? path = null);

        /// <summary>Clamps and writes the current settings. Raises <see cref="Changed"/>.</summary>
        void Save(string? path = null);
    }

    /// <summary>File-backed settings. The application uses one instance, <see cref="AppSettings.Instance"/>.</summary>
    public sealed class SettingsProvider : ISettingsProvider
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        private volatile LabSettings _current = LabSettings.CreateDefault();

        public LabSettings Current
        {
            get => _current;
            set => _current = value ?? throw new ArgumentNullException(nameof(value));
        }

        public event EventHandler? Changed;

        public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

        public static string DefaultPath => Path.Combine(AppDataPaths.Root, "settings.json");

        public void Load(string? path = null)
        {
            path ??= DefaultPath;
            try
            {
                if (File.Exists(path))
                {
                    var json = File.ReadAllText(path);
                    var loaded = JsonSerializer.Deserialize<LabSettings>(json, JsonOptions);
                    if (loaded != null)
                    {
                        loaded.Clamp();
                        Current = loaded;
                        RaiseChanged();
                        return;
                    }
                }
            }
            catch
            {
                // Keep defaults if the file is missing or corrupt.
            }

            Current = LabSettings.CreateDefault();
            RaiseChanged();
        }

        public void Save(string? path = null)
        {
            path ??= DefaultPath;
            var settings = Current;
            settings.Clamp();
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonSerializer.Serialize(settings, JsonOptions));
            RaiseChanged();
        }
    }

    /// <summary>
    /// Static facade over the workstation's one <see cref="ISettingsProvider"/>.
    /// It stays because about 150 call sites read <c>AppSettings.Current</c>, including the analyzer
    /// (<see cref="AntibodyAnalyzer"/>) and model and view code that has no constructor to inject into.
    /// It holds no state of its own: <see cref="Instance"/> is fixed for the life of the process
    /// (settings belong to the workstation, one settings.json), and <see cref="AppServices"/> registers
    /// that same instance as <see cref="ISettingsProvider"/>, so injected and static readers always agree.
    /// New code should take an <see cref="ISettingsProvider"/>.
    /// </summary>
    public static class AppSettings
    {
        public static ISettingsProvider Instance { get; } = new SettingsProvider();

        public static LabSettings Current
        {
            get => Instance.Current;
            set => Instance.Current = value;
        }

        public static event EventHandler? Changed
        {
            add => Instance.Changed += value;
            remove => Instance.Changed -= value;
        }

        public static void RaiseChanged() => Instance.RaiseChanged();
    }

    /// <summary>
    /// A stamp of the settings file's content (#22), so a Preferences save can tell that another
    /// HemoIQ window on this workstation (or a Preferences import) saved the file after the dialog
    /// opened, and refuse instead of overwriting that change.
    /// </summary>
    public static class SettingsFileStamp
    {
        public const string ConflictMessage =
            "Preferences were saved by another HemoIQ window on this workstation after you opened this dialog. " +
            "Your changes were not saved, so that change is not overwritten. The saved Preferences were reloaded; " +
            "open Preferences again and make your change.";

        /// <summary>SHA-256 of the file's bytes, or "missing" when there is no file (or it cannot be read).</summary>
        public static string Of(string path)
        {
            try
            {
                return File.Exists(path)
                    ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)))
                    : "missing";
            }
            catch (IOException)
            {
                return "missing";
            }
            catch (UnauthorizedAccessException)
            {
                return "missing";
            }
        }
    }

    /// <summary>Static facade for loading and saving <see cref="AppSettings.Instance"/>; see <see cref="SettingsProvider"/>.</summary>
    public static class SettingsService
    {
        public static string DefaultPath => SettingsProvider.DefaultPath;

        public static void Load(string? path = null) => AppSettings.Instance.Load(path);

        public static void Save(string? path = null) => AppSettings.Instance.Save(path);
    }
}
