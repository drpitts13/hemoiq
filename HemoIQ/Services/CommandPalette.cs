using System;
using System.Collections.Generic;
using System.Linq;

namespace HemoIQ.Services
{
    /// <summary>One entry of the Ctrl+K command palette (#33).</summary>
    public sealed class PaletteCommand
    {
        public PaletteCommand(string title, string category, Action execute, Func<bool>? canExecute = null,
            IEnumerable<string>? keywords = null, string? shortcut = null, Func<string?>? disabledReason = null)
        {
            Title = string.IsNullOrWhiteSpace(title) ? throw new ArgumentException("A command needs a title.", nameof(title)) : title.Trim();
            Category = category ?? "";
            Execute = execute ?? throw new ArgumentNullException(nameof(execute));
            CanExecute = canExecute ?? (() => true);
            Keywords = (keywords ?? Array.Empty<string>()).Where(k => !string.IsNullOrWhiteSpace(k)).ToList();
            Shortcut = shortcut;
            DisabledReason = disabledReason;
        }

        public string Title { get; }
        /// <summary>Menu, Tab, Go to, Recent specimen, Help…</summary>
        public string Category { get; }
        public IReadOnlyList<string> Keywords { get; }
        public string? Shortcut { get; }
        public Action Execute { get; }
        public Func<bool> CanExecute { get; }
        /// <summary>Why the command is unavailable (for example a missing permission), shown when it is greyed out.</summary>
        public Func<string?>? DisabledReason { get; }
    }

    /// <summary>A command that matched a query, with its score and whether it can run now.</summary>
    public sealed record PaletteMatch(PaletteCommand Command, int Score, bool Enabled, string? DisabledReason)
    {
        public string Title => Command.Title;
        public string Category => Command.Category;
        public string Shortcut => Command.Shortcut ?? "";
        public string Detail => Enabled ? Category : $"{Category}: {DisabledReason ?? "not available now"}";
    }

    /// <summary>
    /// Fuzzy matching for the command palette. Every word of the query must match the title or a
    /// keyword, as a prefix, a substring or (scored lower) a subsequence of letters. Case is
    /// ignored: these are command names, not antigen names.
    /// </summary>
    public static class FuzzyMatcher
    {
        public const int PrefixScore = 100;
        public const int WordStartScore = 80;
        public const int SubstringScore = 60;
        public const int SubsequenceMax = 40;

        /// <summary>The score of one query word against <paramref name="text"/>, or null when it does not match.</summary>
        public static int? WordScore(string word, string text)
        {
            if (string.IsNullOrEmpty(word)) return 0;
            if (string.IsNullOrEmpty(text)) return null;
            var w = word.ToLowerInvariant();
            var t = text.ToLowerInvariant();
            if (t.StartsWith(w, StringComparison.Ordinal)) return PrefixScore + (t.Length == w.Length ? 10 : 0);
            var at = t.IndexOf(w, StringComparison.Ordinal);
            if (at >= 0)
            {
                for (var i = at; i >= 0; i = t.IndexOf(w, i + 1, StringComparison.Ordinal))
                    if (i == 0 || !char.IsLetterOrDigit(t[i - 1])) return WordStartScore;
                return SubstringScore;
            }
            return Subsequence(w, t);
        }

        /// <summary>Letters of the word in order (for example "prf" in "Preferences"); closer and word-start letters score higher.</summary>
        private static int? Subsequence(string w, string t)
        {
            var score = SubsequenceMax;
            var last = -1;
            foreach (var c in w)
            {
                var i = t.IndexOf(c, last + 1);
                if (i < 0) return null;
                var gap = i - last - 1;
                if (last >= 0) score -= Math.Min(gap, 6);
                if (i == 0 || !char.IsLetterOrDigit(t[i - 1])) score += 2;
                last = i;
            }
            return Math.Max(1, Math.Min(SubsequenceMax, score));
        }

        /// <summary>
        /// The score of a whole query against a title and keywords: the sum over its words of the
        /// best match, keywords counting 70%. Null when any word matches nothing. An empty query
        /// matches with score 0.
        /// </summary>
        public static int? Score(string? query, string title, IEnumerable<string>? keywords = null)
        {
            var words = (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return 0;
            var keys = (keywords ?? Array.Empty<string>()).ToList();
            var total = 0;
            foreach (var word in words)
            {
                int? best = null;
                // Each word of the title is tried too, so "audit" finds "View the Audit Log".
                foreach (var part in new[] { title }.Concat(TitleWords(title)))
                    if (WordScore(word, part) is int s && (best == null || s > best)) best = s;
                foreach (var key in keys)
                    if (WordScore(word, key) is int s && (best == null || s * 7 / 10 > best)) best = s * 7 / 10;
                if (best == null) return null;
                total += best.Value;
            }
            // A query that is the whole title is the best match.
            if (string.Equals(query!.Trim(), title, StringComparison.OrdinalIgnoreCase)) total += 50;
            return total;
        }

        private static IEnumerable<string> TitleWords(string title) =>
            title.Split([' ', '-', '_', '.', '/', '(', ')', '…'], StringSplitOptions.RemoveEmptyEntries).Skip(1);
    }

    /// <summary>
    /// The command palette's registry: commands added by the main window (menu commands, tab
    /// switches, help topics, recent specimens) plus entries made from the query itself (Go to).
    /// Searching ranks by <see cref="FuzzyMatcher"/>; commands that cannot run now are listed after
    /// those that can, greyed out with the reason.
    /// </summary>
    public sealed class CommandRegistry
    {
        private readonly List<PaletteCommand> _commands = new();
        private readonly List<Func<string, IEnumerable<(PaletteCommand Command, int Score)>>> _providers = new();

        public IReadOnlyList<PaletteCommand> All => _commands;

        public void Add(PaletteCommand command) => _commands.Add(command ?? throw new ArgumentNullException(nameof(command)));

        /// <summary>Adds entries built from the query (for example "Go to 2026-001"), with their own score.</summary>
        public void AddProvider(Func<string, IEnumerable<(PaletteCommand Command, int Score)>> provider) =>
            _providers.Add(provider ?? throw new ArgumentNullException(nameof(provider)));

        public void Clear()
        {
            _commands.Clear();
            _providers.Clear();
        }

        /// <summary>Removes the commands of one category (for example recent specimens before re-adding them).</summary>
        public void RemoveCategory(string category) => _commands.RemoveAll(c => c.Category == category);

        public IReadOnlyList<PaletteMatch> Search(string? query, int max = 50, bool includeDisabled = true)
        {
            var q = (query ?? "").Trim();
            var found = new List<(PaletteMatch Match, int Order)>();
            var order = 0;
            foreach (var provider in _providers)
                foreach (var (command, score) in provider(q))
                    found.Add((Evaluate(command, score), order++));
            foreach (var command in _commands)
            {
                var score = FuzzyMatcher.Score(q, command.Title, command.Keywords.Append(command.Category));
                if (score is int s) found.Add((Evaluate(command, s), order++));
            }
            return found
                .Where(f => includeDisabled || f.Match.Enabled)
                .OrderByDescending(f => f.Match.Enabled)
                .ThenByDescending(f => f.Match.Score)
                .ThenBy(f => q.Length == 0 ? 0 : f.Match.Title.Length)
                .ThenBy(f => f.Order)
                .Take(Math.Max(1, max))
                .Select(f => f.Match)
                .ToList();
        }

        private static PaletteMatch Evaluate(PaletteCommand command, int score)
        {
            bool enabled;
            try { enabled = command.CanExecute(); }
            catch (InvalidOperationException) { enabled = false; }
            return new PaletteMatch(command, score, enabled, enabled ? null : command.DisabledReason?.Invoke());
        }

        /// <summary>Runs a match when it can run now. Returns false (and runs nothing) for a disabled one.</summary>
        public static bool Run(PaletteMatch match)
        {
            if (!match.Command.CanExecute()) return false;
            match.Command.Execute();
            return true;
        }
    }
}
