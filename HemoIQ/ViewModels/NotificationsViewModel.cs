using HemoIQ.Resources;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    /// <summary>
    /// The bell in the main window (round 2 #42): the notifications of the signed-in user, rebuilt
    /// from every Worklist refresh and update check. Opening one goes to its screen; dismissing one
    /// hides it for this user only (another user at the same workstation still sees it).
    /// </summary>
    public sealed class NotificationsViewModel : BaseViewModel
    {
        private readonly UserStateStore _store;
        private readonly Func<string> _login;
        private readonly Action<AppNotification> _open;
        private IReadOnlyList<WorklistItem> _items = Array.Empty<WorklistItem>();
        private string? _updateVersion;
        private string? _updateMessage;

        public NotificationsViewModel(UserStateStore store, Func<string> login, Action<AppNotification> open)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _login = login ?? throw new ArgumentNullException(nameof(login));
            _open = open ?? throw new ArgumentNullException(nameof(open));
            OpenCommand = new RelayCommand(p => { if (p is AppNotification n) Open(n); });
            DismissCommand = new RelayCommand(p => { if (p is AppNotification n) Dismiss(n); });
            DismissAllCommand = new RelayCommand(DismissAll, () => Items.Count > 0);
            ShowDismissedCommand = new RelayCommand(ShowDismissed, () => DismissedCount > 0);
        }

        public ObservableCollection<AppNotification> Items { get; } = new();

        public ICommand OpenCommand { get; }
        public ICommand DismissCommand { get; }
        public ICommand DismissAllCommand { get; }
        public ICommand ShowDismissedCommand { get; }

        public int Count => Items.Count;
        public bool HasAny => Items.Count > 0;
        public bool AnyUrgent => Items.Any(n => n.Urgent);

        /// <summary>Notifications this user dismissed that would otherwise still show.</summary>
        public int DismissedCount { get; private set; }

        /// <summary>The bell's badge: the count, or empty when there is nothing.</summary>
        public string CountText => Items.Count == 0 ? "" : Items.Count > 99 ? "99+" : Items.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);

        /// <summary>What a screen reader says for the bell.</summary>
        public string AccessibleName => Items.Count switch
        {
            0 => Strings.Notifications_Msg_NotificationsNone,
            1 => "Notifications: 1" + (AnyUrgent ? Strings.Notifications_Msg_NeedsAction : ""),
            _ => $"Notifications: {Items.Count}" + (AnyUrgent ? Strings.Notifications_Msg_SomeNeedAction : ""),
        };

        public string EmptyText => DismissedCount == 0
            ? Strings.Notifications_Msg_NothingNeedsAttention
            : Strings.Format(nameof(Strings.Notifications_Msg_NothingNewDismissedNotificationSHidden), DismissedCount);

        private bool _isOpen;
        /// <summary>True while the list is showing.</summary>
        public bool IsOpen
        {
            get => _isOpen;
            set => SetField(ref _isOpen, value);
        }

        /// <summary>Called with every Worklist refresh (the same items as the status-bar alert).</summary>
        public void UpdateFromWorklist(IReadOnlyList<WorklistItem> items)
        {
            _items = items ?? Array.Empty<WorklistItem>();
            Rebuild();
        }

        /// <summary>Called after an update check: a newer release, or null when up to date.</summary>
        public void UpdateAvailable(string? version, string? message)
        {
            _updateVersion = string.IsNullOrWhiteSpace(version) ? null : version;
            _updateMessage = message;
            Rebuild();
        }

        public void Rebuild()
        {
            var dismissed = _store.Dismissed(_login());
            var shown = NotificationCentre.Build(_items, _updateVersion, _updateMessage, dismissed);
            var all = NotificationCentre.Build(_items, _updateVersion, _updateMessage, Array.Empty<string>());
            Items.Clear();
            foreach (var n in shown) Items.Add(n);
            DismissedCount = all.Count - shown.Count;
            OnPropertyChanged(nameof(Count));
            OnPropertyChanged(nameof(HasAny));
            OnPropertyChanged(nameof(AnyUrgent));
            OnPropertyChanged(nameof(CountText));
            OnPropertyChanged(nameof(AccessibleName));
            OnPropertyChanged(nameof(DismissedCount));
            OnPropertyChanged(nameof(EmptyText));
            CommandManager.InvalidateRequerySuggested();
        }

        public void Open(AppNotification notification)
        {
            IsOpen = false;
            _open(notification);
        }

        public void Dismiss(AppNotification notification)
        {
            _store.Dismiss(_login(), notification.Id);
            Rebuild();
        }

        private void DismissAll()
        {
            foreach (var n in Items.ToList()) _store.Dismiss(_login(), n.Id);
            Rebuild();
        }

        private void ShowDismissed()
        {
            _store.ClearDismissed(_login());
            Rebuild();
        }
    }
}
