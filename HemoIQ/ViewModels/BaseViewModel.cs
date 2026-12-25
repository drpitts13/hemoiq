using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Input;

namespace HemoIQ.ViewModels
{
    public abstract class BaseViewModel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            OnPropertyChanged(name);
            return true;
        }

        // ── Busy state ────────────────────────────────────────────────────────
        // Value-type and string fields only, so a view model built without its constructor (the
        // detached MainViewModel some tests use) can still be marked busy.

        private int _busyCount;
        private string? _busyText;

        /// <summary>True while background work started by this view model is running.</summary>
        public bool IsBusy => _busyCount > 0;

        /// <summary>The inverse of <see cref="IsBusy"/>, for IsEnabled bindings.</summary>
        public bool IsNotBusy => _busyCount == 0;

        /// <summary>What the running work is doing ("Running analysis..."), or empty.</summary>
        public string BusyText => _busyText ?? string.Empty;

        /// <summary>
        /// Marks the view model busy until the returned scope is disposed. Scopes nest; the latest
        /// text is shown. Call on the UI thread.
        /// </summary>
        public IDisposable BeginBusy(string text)
        {
            _busyCount++;
            _busyText = text;
            OnBusyChanged();
            return new BusyScope(this);
        }

        private void EndBusy()
        {
            if (_busyCount == 0) return;
            if (--_busyCount == 0) _busyText = string.Empty;
            OnBusyChanged();
        }

        private void OnBusyChanged()
        {
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(IsNotBusy));
            OnPropertyChanged(nameof(BusyText));
            CommandManager.InvalidateRequerySuggested();
        }

        private sealed class BusyScope : IDisposable
        {
            private BaseViewModel? _owner;
            public BusyScope(BaseViewModel owner) => _owner = owner;
            public void Dispose()
            {
                _owner?.EndBusy();
                _owner = null;
            }
        }

        /// <summary>
        /// Runs <paramref name="work"/> on a thread-pool thread while this view model (and
        /// <paramref name="alsoBusy"/>, normally the main window's view model for the status bar) shows
        /// <paramref name="text"/>. Await it on the UI thread: the code after the await runs back on the
        /// dispatcher, so it may update bound properties and collections. <paramref name="work"/> must
        /// not touch them. An exception from <paramref name="work"/> is rethrown at the await.
        /// </summary>
        protected async Task<T> RunBusyAsync<T>(string text, Func<T> work, BaseViewModel? alsoBusy = null)
        {
            using var mine = BeginBusy(text);
            using var outer = alsoBusy?.BeginBusy(text);
            return await Task.Run(work);
        }

        /// <summary><see cref="RunBusyAsync{T}(string, Func{T}, BaseViewModel?)"/> for work without a result.</summary>
        protected Task RunBusyAsync(string text, Action work, BaseViewModel? alsoBusy = null) =>
            RunBusyAsync(text, () => { work(); return true; }, alsoBusy);
    }

    /// <summary>
    /// A command that runs asynchronous work. <see cref="CanExecute"/> is false while the work runs,
    /// so a second click cannot start it again. An exception from the work is rethrown on the
    /// dispatcher, where the application's unhandled-exception handler logs and shows it, as it
    /// does for <see cref="RelayCommand"/>; pass <c>onError</c> to handle it instead.
    /// </summary>
    public sealed class AsyncRelayCommand : ICommand
    {
        private readonly Func<object?, Task> _execute;
        private readonly Func<object?, bool>? _canExecute;
        private readonly Action<Exception>? _onError;
        private bool _isRunning;

        public AsyncRelayCommand(Func<object?, Task> execute, Func<object?, bool>? canExecute = null,
            Action<Exception>? onError = null)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
            _onError = onError;
        }

        public AsyncRelayCommand(Func<Task> execute, Func<bool>? canExecute = null, Action<Exception>? onError = null)
            : this(_ => execute(), canExecute == null ? null : _ => canExecute(), onError)
        {
            ArgumentNullException.ThrowIfNull(execute);
        }

        /// <summary>True while the work runs.</summary>
        public bool IsRunning
        {
            get => _isRunning;
            private set
            {
                if (_isRunning == value) return;
                _isRunning = value;
                RaiseCanExecuteChanged();
            }
        }

        private event EventHandler? OwnCanExecuteChanged;

        public event EventHandler? CanExecuteChanged
        {
            add
            {
                CommandManager.RequerySuggested += value;
                OwnCanExecuteChanged += value;
            }
            remove
            {
                CommandManager.RequerySuggested -= value;
                OwnCanExecuteChanged -= value;
            }
        }

        public bool CanExecute(object? parameter) => !_isRunning && (_canExecute?.Invoke(parameter) ?? true);

        // async void is the ICommand contract; ExecuteAsync is awaitable for callers and tests.
        public async void Execute(object? parameter) => await ExecuteAsync(parameter);

        /// <summary>Runs the work unless it is already running or cannot execute.</summary>
        public async Task ExecuteAsync(object? parameter = null)
        {
            if (!CanExecute(parameter)) return;
            IsRunning = true;
            try
            {
                await _execute(parameter);
            }
            catch (Exception ex) when (_onError != null)
            {
                _onError(ex);
            }
            finally
            {
                IsRunning = false;
            }
        }

        public void RaiseCanExecuteChanged()
        {
            OwnCanExecuteChanged?.Invoke(this, EventArgs.Empty);
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public class RelayCommand : ICommand
    {
        private readonly Action<object?> _execute;
        private readonly Func<object?, bool>? _canExecute;

        public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
        }

        public RelayCommand(Action execute, Func<bool>? canExecute = null)
            : this(_ => execute(), canExecute == null ? null : _ => canExecute()) { }

        public event EventHandler? CanExecuteChanged
        {
            add => CommandManager.RequerySuggested += value;
            remove => CommandManager.RequerySuggested -= value;
        }

        public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;
        public void Execute(object? parameter) => _execute(parameter);

        public void RaiseCanExecuteChanged() => CommandManager.InvalidateRequerySuggested();
    }
}
