using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace HemoIQ.Services
{
    /// <summary>
    /// A named investigation search. <see cref="LastDays"/> keeps a rolling window ("last 30 days")
    /// instead of fixed dates; otherwise <see cref="From"/> / <see cref="To"/> (yyyy-MM-dd) apply.
    /// </summary>
    public sealed record SavedSearch(string Name, string Query, int? LastDays = null, string? From = null, string? To = null)
    {
        public (DateTime? From, DateTime? To) DateRange(DateTime today)
        {
            if (LastDays is int days and > 0) return (today.Date.AddDays(-days), today.Date);
            return (Parse(From), Parse(To));
        }

        private static DateTime? Parse(string? d) =>
            DateTime.TryParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var v) ? v : null;

        public override string ToString() => Name;
    }

    /// <summary>A named Worklist view: which categories are shown and the Find text.</summary>
    public sealed record SavedWorklistView(string Name, string[] Categories, string Filter = "")
    {
        public override string ToString() => Name;
    }

    /// <summary>
    /// Saved searches and Worklist views for each HemoIQ login, in saved-views.json beside the
    /// settings. These are personal shortcuts, not laboratory records, so they are not audited.
    /// A missing or unreadable file means no saved views; it is never a reason to fail.
    /// </summary>
    public static class SavedViews
    {
        public const int MaxNameLength = 60;
        public const int MaxPerUser = 50;

        private sealed class UserViews
        {
            public List<SavedSearch> Searches { get; set; } = new();
            public List<SavedWorklistView> WorklistViews { get; set; } = new();
        }

        private sealed class FileModel
        {
            public int Version { get; set; } = 1;
            public Dictionary<string, UserViews> Users { get; set; } = new();
        }

        private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

        public static string DefaultPath => Path.Combine(AppDataPaths.Root, "saved-views.json");

        private static string Key(string login) => (login ?? "").Trim().ToLowerInvariant();

        private static FileModel Load(string path)
        {
            try
            {
                if (File.Exists(path))
                    return JsonSerializer.Deserialize<FileModel>(File.ReadAllText(path), Json) ?? new FileModel();
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                AppLog.Info($"Saved views file unreadable, starting empty: {ex.Message}");
            }
            return new FileModel();
        }

        private static void Save(FileModel model, string path)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(model, Json));
            File.Move(tmp, path, overwrite: true);
        }

        private static UserViews For(FileModel model, string login)
        {
            if (!model.Users.TryGetValue(Key(login), out var views))
                model.Users[Key(login)] = views = new UserViews();
            return views;
        }

        /// <summary>Trimmed name; throws <see cref="ArgumentException"/> when blank or too long.</summary>
        public static string ValidateName(string? name)
        {
            var n = (name ?? "").Trim();
            if (n.Length == 0) throw new ArgumentException("Enter a name.");
            if (n.Length > MaxNameLength) throw new ArgumentException($"The name is longer than {MaxNameLength} characters.");
            return n;
        }

        public static List<SavedSearch> Searches(string login, string? path = null) =>
            For(Load(path ?? DefaultPath), login).Searches.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        /// <summary>Adds the search, replacing one with the same name (names ignore case).</summary>
        public static void SaveSearch(string login, SavedSearch search, string? path = null)
        {
            path ??= DefaultPath;
            var name = ValidateName(search.Name);
            if (search.LastDays is < 1 or > 3650) throw new ArgumentException("Last days must be 1–3650.");
            var model = Load(path);
            var list = For(model, login).Searches;
            list.RemoveAll(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
            if (list.Count >= MaxPerUser) throw new ArgumentException($"At most {MaxPerUser} saved searches; delete one first.");
            list.Add(search with { Name = name, Query = (search.Query ?? "").Trim() });
            Save(model, path);
        }

        public static bool DeleteSearch(string login, string name, string? path = null)
        {
            path ??= DefaultPath;
            var model = Load(path);
            var removed = For(model, login).Searches.RemoveAll(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed) Save(model, path);
            return removed;
        }

        public static List<SavedWorklistView> WorklistViews(string login, string? path = null) =>
            For(Load(path ?? DefaultPath), login).WorklistViews.OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        public static void SaveWorklistView(string login, SavedWorklistView view, string? path = null)
        {
            path ??= DefaultPath;
            var name = ValidateName(view.Name);
            var categories = (view.Categories ?? Array.Empty<string>())
                .Where(c => Array.IndexOf(Models.LabSettings.WorklistCategories, c) >= 0)
                .Distinct(StringComparer.Ordinal).ToArray();
            if (categories.Length == 0) throw new ArgumentException("A Worklist view needs at least one category.");
            var model = Load(path);
            var list = For(model, login).WorklistViews;
            list.RemoveAll(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
            if (list.Count >= MaxPerUser) throw new ArgumentException($"At most {MaxPerUser} saved Worklist views; delete one first.");
            list.Add(new SavedWorklistView(name, categories, (view.Filter ?? "").Trim()));
            Save(model, path);
        }

        public static bool DeleteWorklistView(string login, string name, string? path = null)
        {
            path ??= DefaultPath;
            var model = Load(path);
            var removed = For(model, login).WorklistViews.RemoveAll(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed) Save(model, path);
            return removed;
        }
    }
}
