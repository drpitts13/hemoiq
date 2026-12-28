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
        private readonly Action<ReactionRow, GradeEdit>? _onEdit;

        public string CellNumber { get; }
        public IReadOnlyDictionary<string, string> AntigenValues => _antigens;

        public string DisplayAntigen(string antigen) =>
            AntigramDisplay.Format(_antigens, antigen, AppSettings.Current.ShowAntigramDosage);

        public string AntigenNote(string antigen) =>
            AntigramDisplay.Explain(CellNumber, _antigens, antigen);

        /// <summary>Supplies the Explain Analysis text for (antigen, cell number) (round 2 #39); set by the Reactions view model.</summary>
        public Func<string, string, string?>? WhyProvider { get; set; }

        /// <summary>Why the analysis ruled this antigen out on this cell, from Explain Analysis; null without a saved analysis.</summary>
        public string? WhyRuledOut(string antigen) => WhyProvider?.Invoke(antigen, CellNumber);

        private string _IS;
        public string IS
        {
            get => _IS;
            set
            {
                var before = _IS;
                if (SetField(ref _IS, value)) { ReportEdit("IS", before, value); NotifyRuleout(); }
            }
        }

        private string _C37;
        public string C37
        {
            get => _C37;
            set
            {
                var before = _C37;
                if (SetField(ref _C37, value)) { ReportEdit("C37", before, value); NotifyRuleout(); }
            }
        }

        private string _AHG;
        public string AHG
        {
            get => _AHG;
            set
            {
                var before = _AHG;
                if (SetField(ref _AHG, value)) { ReportEdit("AHG", before, value); NotifyRuleout(); }
            }
        }

        private string _CC;
        public string CC
        {
            get => _CC;
            set
            {
                var before = _CC;
                if (SetField(ref _CC, value)) { ReportEdit("CC", before, value); NotifyRuleout(); }
            }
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
            Action? onGradeChanged = null, Action<ReactionRow, GradeEdit>? onEdit = null)
        {
            CellNumber = cell.CellNumber;
            _antigens = cell.Antigens;
            _rules = rules;
            _ctx = ctx;
            _onGradeChanged = onGradeChanged;
            _onEdit = onEdit;
            _IS  = existing?.IS  ?? "NT";
            _C37 = existing?.C37 ?? "NT";
            _AHG = existing?.AHG ?? "NT";
            _CC  = existing?.CC  ?? "NT";
            foreach (var phase in ExtraPhaseParser.Parse(AppSettings.Current.ExtraPhases))
            {
                var stored = "NT";
                existing?.ExtraPhases.TryGetValue(phase, out stored);
                var key = phase;
                Extra[phase] = new BindableGrade(stored ?? "NT", NotifyRuleout, (b, a) => ReportEdit(key, b, a));
            }
            if (existing != null)
            {
                foreach (var (phase, value) in existing.ExtraPhases)
                {
                    if (Extra.ContainsKey(phase)) continue;
                    var key = phase;
                    Extra[phase] = new BindableGrade(value, NotifyRuleout, (b, a) => ReportEdit(key, b, a));
                }
            }
        }

        private void ReportEdit(string phase, string before, string after) =>
            _onEdit?.Invoke(this, new GradeEdit(CellNumber, phase, before, after));

        /// <summary>Phase keys on this row in grid order: IS, C37, AHG, the extra phases, then CC.</summary>
        public IReadOnlyList<string> PhaseKeys =>
            new[] { "IS", "C37", "AHG" }.Concat(Extra.Keys).Append("CC").ToList();

        /// <summary>The grade in a phase (IS, C37, AHG, CC or an extra phase name); NT for a phase not on the row.</summary>
        public string GetGrade(string phase) => phase switch
        {
            "IS" => IS,
            "C37" => C37,
            "AHG" => AHG,
            "CC" => CC,
            _ => Extra.TryGetValue(phase, out var g) ? g.Value : ReactionGrade.NotTested,
        };

        /// <summary>Sets a phase's grade. False when the phase is not on this row.</summary>
        public bool SetGrade(string phase, string grade)
        {
            switch (phase)
            {
                case "IS": IS = grade; return true;
                case "C37": C37 = grade; return true;
                case "AHG": AHG = grade; return true;
                case "CC": CC = grade; return true;
                default:
                    if (!Extra.TryGetValue(phase, out var g)) return false;
                    g.Value = grade;
                    return true;
            }
        }

        /// <summary>Sets every phase to NT. True when anything changed.</summary>
        public bool ClearGrades()
        {
            var changed = false;
            foreach (var phase in PhaseKeys)
            {
                if (GetGrade(phase) == ReactionGrade.NotTested) continue;
                SetGrade(phase, ReactionGrade.NotTested);
                changed = true;
            }
            return changed;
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
        private readonly Action<string, string>? _edited;

        public BindableGrade(string value, Action? changed = null, Action<string, string>? edited = null)
        {
            _value = value;
            _changed = changed;
            _edited = edited;
        }

        public string Value
        {
            get => _value;
            set
            {
                var before = _value;
                if (SetField(ref _value, value))
                {
                    _edited?.Invoke(before, value);
                    _changed?.Invoke();
                }
            }
        }
    }
}
