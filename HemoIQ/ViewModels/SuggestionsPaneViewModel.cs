using HemoIQ.Resources;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;

namespace HemoIQ.ViewModels
{
    /// <summary>
    /// The Suggestions pane on the Analysis tab: the first few suggestions (warnings come first)
    /// until expanded. Bound from AnalysisView as <c>Suggestions.*</c>.
    /// </summary>
    public sealed class SuggestionsPaneViewModel : BaseViewModel
    {
        public const int CollapsedSuggestionCount = 3;

        public SuggestionsPaneViewModel()
        {
            ToggleSuggestionsCommand = new RelayCommand(() => SuggestionsExpanded = !SuggestionsExpanded);
        }

        public ObservableCollection<string> SuggestionItems { get; } = new();
        /// <summary>Suggestions shown in the pane: the first few (warnings come first) until expanded.</summary>
        public ObservableCollection<string> VisibleSuggestionItems { get; } = new();

        private bool _suggestionsExpanded;
        public bool SuggestionsExpanded
        {
            get => _suggestionsExpanded;
            set { if (SetField(ref _suggestionsExpanded, value)) RefreshVisible(); }
        }

        public bool HasSuggestions => SuggestionItems.Count > 0;
        public bool CanToggleSuggestions => SuggestionItems.Count > CollapsedSuggestionCount;
        public string SuggestionToggleText => SuggestionsExpanded
            ? Strings.SuggestionsPane_Msg_ShowFewer
            : Strings.Format(nameof(Strings.SuggestionsPane_Msg_ShowAllMore), SuggestionItems.Count, SuggestionItems.Count - CollapsedSuggestionCount);
        public ICommand ToggleSuggestionsCommand { get; }

        /// <summary>The suggestions the pane shows: all when expanded, otherwise the first few.</summary>
        public static List<string> VisibleSuggestions(IReadOnlyList<string> all, bool expanded) =>
            expanded ? all.ToList() : all.Take(CollapsedSuggestionCount).ToList();

        /// <summary>Empties the pane and collapses it.</summary>
        public void Clear()
        {
            SuggestionItems.Clear();
            _suggestionsExpanded = false;
            OnPropertyChanged(nameof(SuggestionsExpanded));
            RefreshVisible();
        }

        public void Show(IEnumerable<string> suggestions)
        {
            foreach (var s in suggestions)
                SuggestionItems.Add(s);
            RefreshVisible();
        }

        private void RefreshVisible()
        {
            VisibleSuggestionItems.Clear();
            foreach (var s in VisibleSuggestions(SuggestionItems.ToList(), _suggestionsExpanded))
                VisibleSuggestionItems.Add(s);
            OnPropertyChanged(nameof(HasSuggestions));
            OnPropertyChanged(nameof(CanToggleSuggestions));
            OnPropertyChanged(nameof(SuggestionToggleText));
        }
    }
}
