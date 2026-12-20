using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    public static class AppSettings
    {
        public static LabSettings Current { get; set; } = LabSettings.CreateDefault();

        public static event EventHandler? Changed;

        public static void RaiseChanged() => Changed?.Invoke(null, EventArgs.Empty);
    }

    public static class SettingsService
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        public static string DefaultPath =>
            Path.Combine(AppDataPaths.Root, "settings.json");

        public static void Load(string? path = null)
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
                        AppSettings.Current = loaded;
                        AppSettings.RaiseChanged();
                        return;
                    }
                }
            }
            catch
            {
                // Keep defaults if the file is missing or corrupt.
            }

            AppSettings.Current = LabSettings.CreateDefault();
            AppSettings.RaiseChanged();
        }

        public static void Save(string? path = null)
        {
            path ??= DefaultPath;
            AppSettings.Current.Clamp();
            SaveShared();
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonSerializer.Serialize(AppSettings.Current, JsonOptions));
            AppSettings.RaiseChanged();
        }

        // ── Shared database ───────────────────────────────────────────────────
        //
        // On a shared SQL Server database every workstation must analyze with the same rule-out
        // counts, thresholds and phases, so the lab-wide Preferences live in the database. Display
        // choices that belong to one workstation or person stay in its settings.json.

        /// <summary>Preferences that stay on each workstation; everything else is lab-wide on a shared database.</summary>
        public static readonly IReadOnlySet<string> WorkstationOnly = new HashSet<string>(StringComparer.Ordinal)
        {
            nameof(LabSettings.ShowInactiveByDefault),
            nameof(LabSettings.HideRuledOutAntigenColumns),
            nameof(LabSettings.ShowAntigramDosage),
            nameof(LabSettings.DefaultIdentifiedBy),
            nameof(LabSettings.MaxDatabaseSizeMb),
            nameof(LabSettings.WorklistShowIncomplete),
            nameof(LabSettings.WorklistShowStale),
            nameof(LabSettings.WorklistShowExpiring),
            nameof(LabSettings.WorklistShowExpired),
            nameof(LabSettings.WorklistShowReview),
            nameof(LabSettings.IntendedUseAcknowledged),
        };

        private static DatabaseService? _shared;
        private static long _sharedVersion;
        private static string? _sharedJsonAsLoaded;

        /// <summary>True when lab-wide Preferences come from a shared database.</summary>
        public static bool UsesSharedDatabase => _shared != null;

        /// <summary>
        /// Uses the shared database for lab-wide Preferences when <paramref name="db"/> is SQL Server.
        /// The first workstation to connect stores its own lab-wide values; the others adopt them.
        /// </summary>
        public static void UseSharedDatabase(DatabaseService? db)
        {
            _shared = db != null && db.IsSqlServer ? db : null;
            _sharedVersion = 0;
            _sharedJsonAsLoaded = null;
            if (_shared == null) return;
            if (!RefreshShared(raiseChanged: true))
                SaveShared();
        }

        /// <summary>
        /// Adopts lab-wide Preferences another workstation saved since they were last read. Returns
        /// false when the shared database has none yet.
        /// </summary>
        public static bool RefreshShared(bool raiseChanged = false)
        {
            if (_shared == null) return true;
            var record = _shared.GetSharedSettings();
            if (record == null) return false;
            if (record.Version == _sharedVersion) return true;
            AppSettings.Current = Merge(AppSettings.Current, record.SettingsJson);
            _sharedVersion = record.Version;
            _sharedJsonAsLoaded = LabWideJson(AppSettings.Current);
            if (raiseChanged) AppSettings.RaiseChanged();
            return true;
        }

        private static void SaveShared()
        {
            if (_shared == null) return;
            var current = LabWideJson(AppSettings.Current);
            if (_sharedVersion != 0 && string.Equals(current, _sharedJsonAsLoaded, StringComparison.Ordinal))
                return; // only workstation choices changed
            if (_shared.TrySaveSharedSettings(_sharedVersion, current))
            {
                _sharedVersion = _sharedVersion == 0 ? 1 : _sharedVersion + 1;
                _sharedJsonAsLoaded = current;
                return;
            }

            // Another workstation saved first. Show its values rather than overwrite them.
            var theirs = _shared.GetSharedSettings();
            _sharedVersion = 0;
            RefreshShared(raiseChanged: true);
            throw new InvalidOperationException(
                $"Preferences were changed by {theirs?.UpdatedBy ?? "another user"} on another workstation" +
                (DateTime.TryParse(theirs?.UpdatedAtUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out var at)
                    ? $" at {at.ToLocalTime():HH:mm}" : "") +
                ". Their values are now shown and yours were not saved. Make your change again if it is still needed.");
        }

        private static JsonObject ToJson(LabSettings settings) =>
            JsonSerializer.SerializeToNode(settings, JsonOptions)!.AsObject();

        /// <summary>Settable Preferences. Computed properties (for example worklist labels) are serialized too, but are not settings.</summary>
        private static readonly HashSet<string> Settable = typeof(LabSettings).GetProperties()
            .Where(p => p.CanRead && p.SetMethod?.IsPublic == true)
            .Select(p => p.Name)
            .ToHashSet(StringComparer.Ordinal);

        /// <summary>The lab-wide part of the Preferences, as stored in the shared database.</summary>
        public static string LabWideJson(LabSettings settings)
        {
            var o = ToJson(settings);
            foreach (var key in o.Select(kv => kv.Key).ToList())
                if (WorkstationOnly.Contains(key) || !Settable.Contains(key))
                    o.Remove(key);
            return o.ToJsonString();
        }

        /// <summary>This workstation's choices, with every lab-wide value taken from <paramref name="sharedJson"/>.</summary>
        public static LabSettings Merge(LabSettings local, string sharedJson)
        {
            var merged = ToJson(local);
            if (JsonNode.Parse(sharedJson) is JsonObject shared)
                foreach (var (key, value) in shared.ToList())
                    if (!WorkstationOnly.Contains(key) && Settable.Contains(key))
                        merged[key] = value?.DeepClone();
            var result = merged.Deserialize<LabSettings>(JsonOptions) ?? LabSettings.CreateDefault();
            result.Clamp();
            return result;
        }
    }
}
