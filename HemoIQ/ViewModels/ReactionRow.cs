using System;
using System.Collections.Generic;
using System.Linq;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    public class ReactionRow : BaseViewModel
    {
        private readonly IReadOnlyDictionary<string, string> _antigens;
        private readonly IReadOnlyList<Rule> _rules;
        private readonly RunContext _ctx;
        private readonly Action? _onGradeChanged;

        public string CellNumber { get; }
        public IReadOnlyDictionary<string, string> AntigenValues => _antigens;

        public string DisplayAntigen(string antigen) =>
            AntigramDisplay.Format(_antigens, antigen, AppSettings.Current.ShowAntigramDosage);

        public string AntigenNote(string antigen) =>
            AntigramDisplay.Explain(CellNumber, _antigens, antigen);

        private string _IS;
        public string IS
        {
            get => _IS;
            set { if (SetField(ref _IS, value)) NotifyRuleout(); }
        }

        private string _C37;
        public string C37
        {
            get => _C37;
            set { if (SetField(ref _C37, value)) NotifyRuleout(); }
        }

        private string _AHG;
        public string AHG
        {
            get => _AHG;
            set { if (SetField(ref _AHG, value)) NotifyRuleout(); }
        }

        private string _CC;
        public string CC
        {
            get => _CC;
            set { if (SetField(ref _CC, value)) NotifyRuleout(); }
        }

        /// <summary>
        /// True when all interpretable phases are non-reactive.
        /// CC is a check-cell control, not a reactivity phase.
        /// </summary>
        public Dictionary<string, BindableGrade> Extra { get; } = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyDictionary<string, string> ExtraPhaseValues =>
            Extra.ToDictionary(kv => kv.Key, kv => kv.Value.Value, StringComparer.OrdinalIgnoreCase);

        public bool IsNegative =>
            ReactionGrade.IsNegative(AHG) && ReactionGrade.IsAbsent(IS) && ReactionGrade.IsAbsent(C37)
            && Extra.Values.All(g => ReactionGrade.IsAbsent(g.Value));

        public bool IsReactive =>
            ReactionGrade.IsPositive(IS) || ReactionGrade.IsPositive(C37) || ReactionGrade.IsPositive(AHG)
            || Extra.Values.Any(g => ReactionGrade.IsPositive(g.Value));

        /// <summary>
        /// Antigen names on this row whose + boxes should show a rule-out slash.
        /// Empty unless the cell is negative (AC is never slashed).
        /// </summary>
        public IReadOnlyList<string> SlashedAntigens
        {
            get
            {
                if (CellNumber == "AC" || !IsNegative) return Array.Empty<string>();
                var list = new List<string>();
                foreach (var ag in AntigenConstants.GetAnalyzedAntigens(
                             _antigens.Keys.Where(AntigenConstants.IsWarehouse)))
                {
                    if (!_antigens.TryGetValue(ag, out var v) || v != "+") continue;
                    if (_ctx.GetAntigenEffect(ag) == AntigenEffect.Destroyed) continue;
                    if (CanRuleOut(ag)) list.Add(ag);
                }
                return list;
            }
        }

        public string RuledOutNote =>
            SlashedAntigens.Count == 0
                ? string.Empty
                : string.Join(", ", SlashedAntigens.Select(ag => $"anti-{ag}"));

        public bool HasRuleout => SlashedAntigens.Count > 0;

        public bool HasEnteredGrade =>
            IsGradeEntered(IS) || IsGradeEntered(C37) || IsGradeEntered(AHG)
            || Extra.Values.Any(g => IsGradeEntered(g.Value));

        public bool IsIncomplete => !HasEnteredGrade;

        public static bool IsGradeEntered(string? v) =>
            !string.IsNullOrEmpty(v) && v != "NT";

        public static (string IS, string C37, string AHG, string CC) FillNegativeDefaults(
            string? isPhase, string? c37, string? ahg, string? cc)
        {
            var nis = IsGradeEntered(isPhase) ? isPhase! : "0";
            var nc37 = IsGradeEntered(c37) ? c37! : "0";
            var nahg = IsGradeEntered(ahg) ? ahg! : "0";
            var ncc = IsGradeEntered(cc) ? cc! : (ReactionGrade.IsNegative(nahg) ? "2+" : "NT");
            return (nis, nc37, nahg, ncc);
        }

        public bool FillRemainingNegatives()
        {
            var filled = FillNegativeDefaults(IS, C37, AHG, CC);
            var changed = filled.IS != IS || filled.C37 != C37 || filled.AHG != AHG || filled.CC != CC;
            IS = filled.IS;
            C37 = filled.C37;
            AHG = filled.AHG;
            CC = filled.CC;
            foreach (var grade in Extra.Values)
            {
                if (!IsGradeEntered(grade.Value))
                {
                    grade.Value = "0";
                    changed = true;
                }
            }
            return changed;
        }

        public bool IsCcInvalid =>
            ReactionGrade.IsNegative(AHG) && !ReactionGrade.IsPositive(CC);

        public ReactionRow(PanelCell cell, Reaction? existing, IReadOnlyList<Rule> rules, RunContext ctx,
            Action? onGradeChanged = null)
        {
            CellNumber = cell.CellNumber;
            _antigens = cell.Antigens;
            _rules = rules;
            _ctx = ctx;
            _onGradeChanged = onGradeChanged;
            _IS  = existing?.IS  ?? "NT";
            _C37 = existing?.C37 ?? "NT";
            _AHG = existing?.AHG ?? "NT";
            _CC  = existing?.CC  ?? "NT";
            foreach (var phase in ExtraPhaseParser.Parse(AppSettings.Current.ExtraPhases))
            {
                var stored = "NT";
                existing?.ExtraPhases.TryGetValue(phase, out stored);
                Extra[phase] = new BindableGrade(stored ?? "NT", NotifyRuleout);
            }
            if (existing != null)
            {
                foreach (var (phase, value) in existing.ExtraPhases)
                {
                    if (Extra.ContainsKey(phase)) continue;
                    Extra[phase] = new BindableGrade(value, NotifyRuleout);
                }
            }
        }

        private void NotifyRuleout()
        {
            OnPropertyChanged(nameof(IsNegative));
            OnPropertyChanged(nameof(SlashedAntigens));
            OnPropertyChanged(nameof(RuledOutNote));
            OnPropertyChanged(nameof(HasRuleout));
            OnPropertyChanged(nameof(IsCcInvalid));
            OnPropertyChanged(nameof(HasEnteredGrade));
            OnPropertyChanged(nameof(IsIncomplete));
            _onGradeChanged?.Invoke();
        }

        private bool CanRuleOut(string antigen)
        {
            if (!AntigenConstants.AntitheticalPairs.TryGetValue(antigen, out var antithetical))
                return true;
            if (!_antigens.ContainsKey(antithetical))
                return false;
            var antitheticalVal = _antigens.TryGetValue(antithetical, out var av) ? av : "-";
            if (antitheticalVal == "-") return true;
            return RuleoutPolicy.HeterozygousAllowed(antigen, _rules);
        }

    }

    public class BindableGrade : BaseViewModel
    {
        private string _value;
        private readonly Action? _changed;

        public BindableGrade(string value, Action? changed = null)
        {
            _value = value;
            _changed = changed;
        }

        public string Value
        {
            get => _value;
            set
            {
                if (SetField(ref _value, value))
                    _changed?.Invoke();
            }
        }
    }
}
