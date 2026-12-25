using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>
    /// Runs a dialog's long database work (purge, archive, restore) on a background thread. While it
    /// runs the dialog's content is disabled, the title says what is happening, the cursor waits, and
    /// the dialog cannot be closed, so the work cannot be started twice or abandoned half way.
    /// The code after the await runs back on the dialog's thread; an exception is rethrown there.
    /// </summary>
    internal sealed class DialogBusy
    {
        private readonly Window _window;
        private int _running;

        public DialogBusy(Window window)
        {
            _window = window ?? throw new ArgumentNullException(nameof(window));
            _window.Closing += (_, e) =>
            {
                if (_running > 0) e.Cancel = true;
            };
        }

        public bool IsBusy => _running > 0;

        public async Task<T> RunAsync<T>(string text, Func<T> work)
        {
            var title = _window.Title;
            var content = _window.Content as UIElement;
            _running++;
            _window.Title = $"{title} — {text}";
            if (content != null) content.IsEnabled = false;
            _window.Cursor = Cursors.Wait;
            try
            {
                return await Task.Run(work);
            }
            finally
            {
                _running--;
                _window.Title = title;
                if (content != null) content.IsEnabled = true;
                _window.Cursor = null;
            }
        }
    }
}
