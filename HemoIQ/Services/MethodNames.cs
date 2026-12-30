using System;
using System.Collections.Generic;
using System.Linq;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>One built-in test phase or treatment that a laboratory may call by its own name.</summary>
    public sealed record MethodKind(string Key, string DefaultName, string Meaning, params string[] Aliases);

    /// <summary>
    /// The laboratory's own names for the built-in phases and treatments ("LISS-IAT" for AHG, "Ficin
    /// panel" for ficin-treated cells). Each name is a label for exactly one built-in kind: grades are
    /// stored under the built-in phase and runs keep the built-in treatment, so the analysis reads them
    /// exactly as before. Stored in <see cref="LabSettings.MethodNames"/> as "name = key" pairs.
    /// </summary>
    public sealed class MethodNames
    {
        public const int MaxNameLength = 24;

        /// <summary>The built-in kinds a name can be given to.</summary>
        public static readonly IReadOnlyList<MethodKind> Kinds = new[]
        {
            new MethodKind("IS", "IS", "immediate-spin phase"),
            new MethodKind("C37", "37°C", "37 °C incubation phase", "37C", "37", "37°C"),
            new MethodKind("AHG", "AHG", "antiglobulin (IAT) phase", "IAT"),
            new MethodKind("CC", "CC", "check-cell control (not a reactivity phase)"),
            new MethodKind("RT", "RT", "room-temperature phase (extra phase column)"),
            new MethodKind("PEG", "PEG", "PEG IAT (extra phase column, IAT-like)"),
            new MethodKind("Gel", "Gel", "gel IAT (extra phase column, IAT-like)"),
            new MethodKind("Solid", "Solid", "solid-phase IAT (extra phase column, IAT-like)"),
            new MethodKind(nameof(CellTreatment.Ficin), "Ficin-treated", "ficin (enzyme) treated cells", "Enzyme"),
            new MethodKind(nameof(CellTreatment.Papain), "Papain-treated", "papain (enzyme) treated cells"),
            new MethodKind(nameof(CellTreatment.DTT), "DTT-treated", "DTT-treated cells"),
            new MethodKind(nameof(SerumTreatment.Prewarmed), "Prewarmed serum", "prewarm technique", "Prewarm"),
            new MethodKind(nameof(SerumTreatment.AlloAdsorptionR1R1), "Absorbed: R1R1", "alloadsorption with R1R1 cells"),
            new MethodKind(nameof(SerumTreatment.AlloAdsorptionR2R2), "Absorbed: R2R2", "alloadsorption with R2R2 cells"),
            new MethodKind(nameof(SerumTreatment.AlloAdsorptionRr), "Absorbed: rr", "alloadsorption with rr cells"),
            new MethodKind(nameof(SerumTreatment.AutoAdsorption), "Autoadsorbed", "autoadsorption"),
            new MethodKind(nameof(SerumTreatment.AlloAdsorption), "Absorbed: phenotyped cells", "alloadsorption with cells of a recorded phenotype"),
        };

        public static MethodNames None { get; } = new(new Dictionary<string, string>());

        private readonly Dictionary<string, string> _byKey;

        /// <summary>Custom name by built-in key (keys match ignoring case).</summary>
        public IReadOnlyDictionary<string, string> ByKey => _byKey;

        private MethodNames(IDictionary<string, string> byKey)
        {
            _byKey = new Dictionary<string, string>(byKey, StringComparer.OrdinalIgnoreCase);
        }

        public static MethodNames FromSettings(LabSettings settings) =>
            TryCreate(settings.MethodNames, out var names, out _) ? names : Lenient(settings.MethodNames);

        /// <summary>The built-in kind for a key or alias ("37C", "IAT", "Prewarm"), or null.</summary>
        public static MethodKind? FindKind(string? keyOrAlias)
        {
            if (string.IsNullOrWhiteSpace(keyOrAlias)) return null;
            var t = keyOrAlias.Trim();
            return Kinds.FirstOrDefault(k =>
                string.Equals(k.Key, t, StringComparison.OrdinalIgnoreCase) ||
                k.Aliases.Any(a => string.Equals(a, t, StringComparison.OrdinalIgnoreCase)));
        }

        /// <summary>The name to show for a built-in key: the lab's name, else the usual one, else the key itself (custom extra phases).</summary>
        public string Label(string key)
        {
            if (_byKey.TryGetValue(key, out var custom)) return custom;
            return FindKind(key)?.DefaultName ?? key;
        }

        /// <summary>"LISS-IAT (AHG)" when the lab renamed it, otherwise the usual name.</summary>
        public string LabelWithKey(string key)
        {
            if (!_byKey.TryGetValue(key, out var custom)) return Label(key);
            return $"{custom} ({FindKind(key)?.DefaultName ?? key})";
        }

        /// <summary>The built-in key a displayed name stands for, or null.</summary>
        public string? KeyFor(string? label)
        {
            if (string.IsNullOrWhiteSpace(label)) return null;
            var t = label.Trim();
            var custom = _byKey.FirstOrDefault(kv => string.Equals(kv.Value, t, StringComparison.OrdinalIgnoreCase));
            if (custom.Key != null) return FindKind(custom.Key)?.Key ?? custom.Key;
            var kind = FindKind(t) ?? Kinds.FirstOrDefault(k => string.Equals(k.DefaultName, t, StringComparison.OrdinalIgnoreCase));
            return kind?.Key;
        }

        public static string Format(IEnumerable<KeyValuePair<string, string>> byKey) =>
            string.Join("; ", byKey.Select(kv => $"{kv.Value} = {kv.Key}"));

        /// <summary>
        /// Validates "name = key" pairs (semicolons or new lines between them). Refuses an unknown key, a name
        /// used for two kinds, two names for one kind, and a name that is already another kind's key, alias or
        /// usual name (for example "AHG = IS"), because the name would then mean two things.
        /// </summary>
        public static bool TryCreate(string? text, out MethodNames names, out List<string> problems)
        {
            problems = new List<string>();
            var byKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, target, problem) in GradeScale.ParsePairs(text, MaxNameLength))
            {
                if (problem != null) { problems.Add(problem); continue; }
                var kind = FindKind(target);
                if (kind == null)
                {
                    problems.Add($"\"{name}\": \"{target}\" is not a built-in phase or treatment ({string.Join(", ", Kinds.Select(k => k.Key))}).");
                    continue;
                }
                var clash = Kinds.FirstOrDefault(k => k.Key != kind.Key &&
                    (string.Equals(k.Key, name, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(k.DefaultName, name, StringComparison.OrdinalIgnoreCase) ||
                     k.Aliases.Any(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase))));
                if (clash != null)
                {
                    problems.Add($"\"{name}\" already means {clash.DefaultName} ({clash.Meaning}); it cannot also name {kind.DefaultName}.");
                    continue;
                }
                if (byName.TryGetValue(name, out var otherKey))
                {
                    if (!string.Equals(otherKey, kind.Key, StringComparison.Ordinal))
                        problems.Add($"\"{name}\" is given to both {DefaultLabel(otherKey)} and {kind.DefaultName}.");
                    continue;
                }
                if (byKey.TryGetValue(kind.Key, out var otherName))
                {
                    problems.Add($"{kind.DefaultName} has two names, \"{otherName}\" and \"{name}\"; give it one.");
                    continue;
                }
                byKey[kind.Key] = name;
                byName[name] = kind.Key;
            }
            names = problems.Count == 0 ? new MethodNames(byKey) : None;
            return problems.Count == 0;
        }

        private static string DefaultLabel(string key) => FindKind(key)?.DefaultName ?? key;

        private static MethodNames Lenient(string? text)
        {
            var byKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in (text ?? "").Split(new[] { ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (TryCreate(entry, out var one, out _))
                    foreach (var (k, v) in one.ByKey)
                        if (!byKey.ContainsKey(k) && !byKey.Values.Contains(v, StringComparer.OrdinalIgnoreCase))
                            byKey[k] = v;
            }
            return new MethodNames(byKey);
        }
    }
}
