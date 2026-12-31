using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Resources;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    /// <summary>A cell-count choice for the per-analysis rule: null keeps the lab's N.</summary>
    public sealed record RuleCellCountChoice(int? Count, string Display)
    {
        public override string ToString() => Display;
    }

    /// <summary>A method choice for the per-analysis rule: null keeps the lab's method.</summary>
    public sealed record RuleMethodChoice(string? Mode, string Display)
    {
        public override string ToString() => Display;
    }

    /// <summary>
    /// The identification rule row of the Analysis tab (round 3 #31): states the rule the shown analysis
    /// used (the lab's, or this specimen's override with who set it and why), and lets staff who may record
    /// results set a different N, method or both for this analysis only, with a reason, or return it to the
    /// lab default. The lab-wide rule in Preferences never changes. A confirmed or cancelled investigation is
    /// locked: the confirmation must be cleared with a reason first, as for any other change.
    /// </summary>
    public sealed class RuleOverrideViewModel : BaseViewModel
    {
        private readonly DatabaseService _db;
        private readonly Func<Specimen?> _specimen;
        private readonly ISessionContext _session;
        private readonly Action _changed;

        public RuleOverrideViewModel(DatabaseService db, Func<Specimen?> specimen, ISessionContext session, Action changed)
        {
            _db = db;
            _specimen = specimen;
            _session = session;
            _changed = changed;
            ApplyCommand = new RelayCommand(Apply, () => _session.CanRecord && CanEdit);
            ClearCommand = new RelayCommand(Clear, () => _session.CanRecord && CanEdit && HasSavedOverride);
            BuildChoices();
        }

        public ICommand ApplyCommand { get; }
        public ICommand ClearCommand { get; }

        private IReadOnlyList<RuleCellCountChoice> _cellCountChoices = Array.Empty<RuleCellCountChoice>();
        public IReadOnlyList<RuleCellCountChoice> CellCountChoices
        {
            get => _cellCountChoices;
            private set => SetField(ref _cellCountChoices, value);
        }

        private IReadOnlyList<RuleMethodChoice> _methodChoices = Array.Empty<RuleMethodChoice>();
        public IReadOnlyList<RuleMethodChoice> MethodChoices
        {
            get => _methodChoices;
            private set => SetField(ref _methodChoices, value);
        }

        private RuleCellCountChoice? _selectedCellCount;
        public RuleCellCountChoice? SelectedCellCount
        {
            get => _selectedCellCount;
            set => SetField(ref _selectedCellCount, value);
        }

        private RuleMethodChoice? _selectedMethod;
        public RuleMethodChoice? SelectedMethod
        {
            get => _selectedMethod;
            set => SetField(ref _selectedMethod, value);
        }

        private string _reason = string.Empty;
        /// <summary>Why the rule is set or cleared for this analysis. Required for both.</summary>
        public string Reason
        {
            get => _reason;
            set => SetField(ref _reason, value ?? string.Empty);
        }

        private string _bannerText = string.Empty;
        /// <summary>The rule the shown analysis used, with the override's who, when and why; empty with no result.</summary>
        public string BannerText
        {
            get => _bannerText;
            private set
            {
                if (SetField(ref _bannerText, value)) OnPropertyChanged(nameof(HasBanner));
            }
        }

        public bool HasBanner => BannerText.Length > 0;

        private bool _isOverridden;
        /// <summary>True when the shown analysis used a rule other than the lab's.</summary>
        public bool IsOverridden
        {
            get => _isOverridden;
            private set => SetField(ref _isOverridden, value);
        }

        private bool _hasSavedOverride;
        /// <summary>True when the selected specimen has an override saved (it applies from the next analysis).</summary>
        public bool HasSavedOverride
        {
            get => _hasSavedOverride;
            private set => SetField(ref _hasSavedOverride, value);
        }

        private string _savedText = string.Empty;
        /// <summary>The saved override in words, or that the analysis uses the lab default.</summary>
        public string SavedText
        {
            get => _savedText;
            private set => SetField(ref _savedText, value);
        }

        private string _statusText = string.Empty;
        /// <summary>The outcome of the last change, or why it was refused.</summary>
        public string StatusText
        {
            get => _statusText;
            private set => SetField(ref _statusText, value);
        }

        private bool _isLocked;
        /// <summary>True when the investigation is confirmed or cancelled, so the rule cannot change.</summary>
        public bool IsLocked
        {
            get => _isLocked;
            private set => SetField(ref _isLocked, value);
        }

        /// <summary>A specimen is selected, the session may record results, and the investigation is not locked.</summary>
        public bool CanEdit => _specimen() != null && _session.CanRecord && !IsLocked;

        /// <summary>Reads the selected specimen's saved override and puts its values in the choices.</summary>
        public void Load(Specimen? specimen)
        {
            BuildChoices();
            StatusText = string.Empty;
            Reason = string.Empty;
            IsLocked = IsLockedNow(specimen);
            IdentificationRuleOverride? saved = null;
            if (specimen != null)
            {
                try { saved = _db.GetIdentificationRuleOverride(specimen.AccessionNumber); }
                catch (System.Data.Common.DbException) { saved = null; }
            }
            HasSavedOverride = saved != null;
            SelectedCellCount = CellCountChoices.FirstOrDefault(c => c.Count == saved?.CellCount) ?? CellCountChoices[0];
            SelectedMethod = MethodChoices.FirstOrDefault(c => c.Mode == saved?.RuleMode) ?? MethodChoices[0];
            SavedText = saved == null
                ? Strings.Analysis_RuleOverrideNoneSaved
                : Strings.Format(nameof(Strings.Analysis_RuleOverrideSaved),
                    IdentificationRuleOverrides.RuleText(IdentificationRuleOverrides.Apply(AppSettings.Current, saved)),
                    saved.SetBy, saved.SetAt, saved.Reason);
            OnPropertyChanged(nameof(CanEdit));
            RaiseCommands();
        }

        /// <summary>
        /// Re-reads whether the selected investigation is locked, after Confirm ID or Clear on the same screen
        /// changed it: the specimen object the screen holds was read before, so the stored record decides.
        /// The choices, the reason being typed and the status line are kept.
        /// </summary>
        public void RefreshLockState()
        {
            IsLocked = IsLockedNow(_specimen());
            OnPropertyChanged(nameof(CanEdit));
            RaiseCommands();
        }

        /// <summary>Confirmed or cancelled, read from the database when it can be (the given object may be stale).</summary>
        private bool IsLockedNow(Specimen? specimen)
        {
            if (specimen == null) return false;
            Specimen fresh = specimen;
            try { fresh = _db.GetSpecimen(specimen.AccessionNumber) ?? specimen; }
            catch (System.Data.Common.DbException) { fresh = specimen; }
            return fresh.HasFinalCall || fresh.IsCancelled;
        }

        /// <summary>States the rule the shown analysis used; clears the banner with no result.</summary>
        public void ShowResult(AnalysisResult? result)
        {
            if (result == null || string.IsNullOrEmpty(result.IdentificationRuleUsed))
            {
                BannerText = string.Empty;
                IsOverridden = false;
                return;
            }
            var o = result.IdentificationRuleOverride;
            IsOverridden = result.IdentificationRuleOverridden && o != null;
            BannerText = IsOverridden
                ? Strings.Format(nameof(Strings.Analysis_RuleInForceOverridden), result.IdentificationRuleUsed,
                    o!.SetBy, o.SetAt, o.Reason, result.LabIdentificationRule)
                : Strings.Format(nameof(Strings.Analysis_RuleInForceLab), result.IdentificationRuleUsed);
        }

        private void Apply()
        {
            var specimen = _specimen();
            if (specimen == null) return;
            try
            {
                _db.SetIdentificationRuleOverride(specimen.AccessionNumber, SelectedCellCount?.Count, SelectedMethod?.Mode, Reason);
                Load(specimen);
                StatusText = Strings.Format(nameof(Strings.Analysis_Msg_RuleOverrideSaved), specimen.AccessionNumber);
                _changed();
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or UnauthorizedAccessException)
            {
                StatusText = ex.Message;
            }
        }

        private void Clear()
        {
            var specimen = _specimen();
            if (specimen == null) return;
            try
            {
                _db.ClearIdentificationRuleOverride(specimen.AccessionNumber, Reason);
                Load(specimen);
                StatusText = Strings.Format(nameof(Strings.Analysis_Msg_RuleOverrideCleared), specimen.AccessionNumber);
                _changed();
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or UnauthorizedAccessException)
            {
                StatusText = ex.Message;
            }
        }

        /// <summary>The choices, with the lab default first and labelled with the lab's current value.</summary>
        private void BuildChoices()
        {
            var lab = AppSettings.Current;
            var n = Services.Analysis.AnalysisRules.IdentificationCellCount(lab);
            var labMode = Services.Analysis.AnalysisRules.IdentificationRuleMode(lab);
            var counts = new List<RuleCellCountChoice>
            {
                new(null, Strings.Format(nameof(Strings.Analysis_RuleChoiceLabDefault),
                    string.Create(CultureInfo.InvariantCulture, $"{n} + {n}"))),
            };
            for (var i = 1; i <= 3; i++)
                counts.Add(new RuleCellCountChoice(i, string.Create(CultureInfo.InvariantCulture, $"{i} + {i}")));
            var methods = new List<RuleMethodChoice>
            {
                new(null, Strings.Format(nameof(Strings.Analysis_RuleChoiceLabDefault), MethodLabel(labMode))),
                new(LabSettings.RuleModeCells, MethodLabel(LabSettings.RuleModeCells)),
                new(LabSettings.RuleModeFisher, MethodLabel(LabSettings.RuleModeFisher)),
                new(LabSettings.RuleModeEither, MethodLabel(LabSettings.RuleModeEither)),
            };
            CellCountChoices = counts;
            MethodChoices = methods;
        }

        private static string MethodLabel(string mode) => mode switch
        {
            LabSettings.RuleModeFisher => Strings.Prefs_RuleModeFisher,
            LabSettings.RuleModeEither => Strings.Prefs_RuleModeEither,
            _ => Strings.Prefs_RuleModeCells,
        };

        private void RaiseCommands()
        {
            if (ApplyCommand is RelayCommand a) a.RaiseCanExecuteChanged();
            if (ClearCommand is RelayCommand c) c.RaiseCanExecuteChanged();
        }
    }
}
