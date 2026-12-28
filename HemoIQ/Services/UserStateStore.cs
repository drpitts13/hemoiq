using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace HemoIQ.Services
{
    /// <summary>
    /// Per-user state on this workstation, in user-state.json beside the settings: the screen layout
    /// each login left (round 2 #43: grid columns, splitter positions, last tabs, grid zoom, window
    /// bounds) and the notifications each login dismissed (#42). These are personal conveniences, not
    /// laboratory records or lab settings: they are not audited, not exported with Preferences, and a
    /// missing or unreadable file only means defaults. Thread-safe; layout changes are kept in memory
    /// until <see cref="Save"/>, dismissals are written at once.
    /// </summary>
    public sealed class UserStateStore
    {
        /// <summary>At most this many dismissed notifications are remembered per login (oldest dropped).</summary>
        public const int MaxDismissedPerUser = 500;

        private sealed class UserState
        {
            public Dictionary<string, string> Layout { get; set; } = new(StringComparer.Ordinal);
            public List<string> Dismissed { get; set; } = new();
        }

        private sealed class FileModel
        {
            public int Version { get; set; } = 1;
            public Dictionary<string, UserState> Users { get; set; } = new(StringComparer.Ordinal);
        }

        private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

        private readonly string _path;
        private readonly object _gate = new();
        private FileModel? _model;
        private bool _dirty;

        public UserStateStore(string? path = null)
        {
            _path = path ?? DefaultPath;
        }

        public static string DefaultPath => Path.Combine(AppDataPaths.Root, "user-state.json");

        public string FilePath => _path;

        private static string Key(string? login) => (login ?? "").Trim().ToLowerInvariant();

        private FileModel Model()
        {
            if (_model != null) return _model;
            try
            {
                if (File.Exists(_path))
                {
                    var loaded = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(_path), Json);
                    if (loaded != null)
                    {
                        // Keys compare ordinally whatever the file held.
                        loaded.Users = new Dictionary<string, UserState>(loaded.Users ?? new(), StringComparer.Ordinal);
                        foreach (var u in loaded.Users.Values)
                        {
                            u.Layout = new Dictionary<string, string>(u.Layout ?? new(), StringComparer.Ordinal);
                            u.Dismissed ??= new List<string>();
                        }
                        return _model = loaded;
                    }
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                AppLog.Info($"User state file unreadable, starting with defaults: {ex.Message}");
            }
            return _model = new FileModel();
        }

        private UserState For(string? login)
        {
            var model = Model();
            var key = Key(login);
            if (!model.Users.TryGetValue(key, out var state))
                model.Users[key] = state = new UserState();
            return state;
        }

        // ── Layout (#43) ────────────────────────────────────────────────────

        public string? GetLayout(string? login, string key)
        {
            lock (_gate)
                return For(login).Layout.TryGetValue(key, out var value) ? value : null;
        }

        /// <summary>Remembers a layout value (null forgets it). Kept in memory until <see cref="Save"/>.</summary>
        public void SetLayout(string? login, string key, string? value)
        {
            if (string.IsNullOrWhiteSpace(key)) return;
            lock (_gate)
            {
                var layout = For(login).Layout;
                if (value == null)
                {
                    if (layout.Remove(key)) _dirty = true;
                }
                else if (!layout.TryGetValue(key, out var old) || old != value)
                {
                    layout[key] = value;
                    _dirty = true;
                }
            }
        }

        /// <summary>The layout keys remembered for the login.</summary>
        public IReadOnlyList<string> LayoutKeys(string? login)
        {
            lock (_gate)
                return For(login).Layout.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        }

        /// <summary>Forgets every layout value of the login (Reset Layout) and writes the file.</summary>
        public void ResetLayout(string? login)
        {
            lock (_gate)
            {
                For(login).Layout.Clear();
                _dirty = true;
            }
            Save();
        }

        // ── Dismissed notifications (#42) ───────────────────────────────────

        public IReadOnlyCollection<string> Dismissed(string? login)
        {
            lock (_gate)
                return For(login).Dismissed.ToHashSet(StringComparer.Ordinal);
        }

        /// <summary>Dismisses a notification for this login only, and writes the file.</summary>
        public void Dismiss(string? login, string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return;
            lock (_gate)
            {
                var list = For(login).Dismissed;
                if (list.Contains(id, StringComparer.Ordinal)) return;
                list.Add(id);
                if (list.Count > MaxDismissedPerUser) list.RemoveRange(0, list.Count - MaxDismissedPerUser);
                _dirty = true;
            }
            Save();
        }

        /// <summary>Shows every dismissed notification again for this login.</summary>
        public void ClearDismissed(string? login)
        {
            lock (_gate)
            {
                For(login).Dismissed.Clear();
                _dirty = true;
            }
            Save();
        }

        /// <summary>Writes the file when something changed. A write failure is logged, never thrown.</summary>
        public void Save()
        {
            string json;
            lock (_gate)
            {
                if (!_dirty || _model == null) return;
                json = JsonSerializer.Serialize(_model, Json);
                _dirty = false;
            }
            try
            {
                var dir = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var tmp = _path + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, _path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Info($"User state not saved: {ex.Message}");
            }
        }
    }

    /// <summary>The layout memory of the signed-in user: a <see cref="UserStateStore"/> seen through the session's login.</summary>
    public sealed class UserLayout
    {
        private readonly UserStateStore _store;
        private readonly Func<string> _login;

        public UserLayout(UserStateStore store, Func<string> login)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _login = login ?? throw new ArgumentNullException(nameof(login));
        }

        public string Login => _login();

        public string? Get(string key) => _store.GetLayout(_login(), key);

        public void Set(string key, string? value) => _store.SetLayout(_login(), key, value);

        public void Save() => _store.Save();

        /// <summary>Forgets the user's layout; <see cref="ResetRequested"/> lets open screens go back to their defaults.</summary>
        public void Reset()
        {
            _store.ResetLayout(_login());
            ResetRequested?.Invoke(this, EventArgs.Empty);
        }

        public event EventHandler? ResetRequested;
    }
}
