using HemoIQ.Resources;
using System.Windows;
using HemoIQ.Data;
using HemoIQ.Services;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>
    /// Signs a person in with a HemoIQ account (#24), re-checks the password (unlocking a locked
    /// session, re-authentication before a signature) or changes a password. Passwords stay in the
    /// PasswordBoxes and are passed straight to the database's hash check; they are never kept.
    /// </summary>
    public partial class SignInDialog : Window
    {
        public enum Mode
        {
            /// <summary>Sign in as anyone: the session acts as that user afterwards.</summary>
            SignIn,
            /// <summary>Re-enter the password of <see cref="Login"/> (unlock, signature); who is signed in does not change.</summary>
            Verify,
            /// <summary>Change the password of <see cref="Login"/>.</summary>
            ChangePassword,
        }

        private readonly DatabaseService _db;
        private Mode _mode;
        private bool _forcedChange;

        /// <summary>The login that signed in, was verified or changed its password.</summary>
        public string Login { get; private set; }

        /// <summary>The last check's outcome (after OK or a failure).</summary>
        public SignInResult? Result { get; private set; }

        public SignInDialog(DatabaseService db, Mode mode = Mode.SignIn, string? login = null, string? message = null)
        {
            _db = db;
            _mode = mode;
            Login = login ?? "";
            InitializeComponent();
            LoginBox.Text = Login;
            if (mode != Mode.SignIn) LoginBox.IsReadOnly = true;
            if (!string.IsNullOrEmpty(message)) PromptText.Text = message;
            if (mode == Mode.ChangePassword) ShowChangeFields(forced: false);
            else if (mode == Mode.Verify)
            {
                Title = Strings.SignInDialog_Msg_ConfirmYourHemoIQPassword;
                OkButton.Content = Strings.SignInDialog_Msg_Confirm;
            }
            Loaded += (_, _) =>
            {
                if (mode == Mode.SignIn && string.IsNullOrEmpty(Login)) LoginBox.Focus();
                else PasswordBox.Focus();
            };
        }

        private void ShowChangeFields(bool forced)
        {
            _forcedChange = forced;
            _mode = Mode.ChangePassword;
            Title = Strings.SignInDialog_Msg_ChangeYourHemoIQPassword;
            PasswordLabel.Content = Strings.SignInDialog_Msg_CurrentPassword;
            PromptText.Text = (forced
                    ? Strings.SignInDialog_Msg_YouMustChooseNewPasswordBefore
                    : "") +
                Strings.Format(nameof(Strings.SignInDialog_Msg_UseLeastCharactersNotContainingYour), PasswordPolicy.MinLength);
            foreach (var c in new UIElement[] { NewPasswordLabel, NewPasswordBox, ConfirmLabel, ConfirmBox })
                c.Visibility = Visibility.Visible;
            LoginBox.IsReadOnly = true;
            OkButton.Content = Strings.SignInDialog_Msg_ChangePassword;
            NewPasswordBox.Focus();
        }

        private void Show(string message)
        {
            MessageText.Text = message;
            MessageText.Visibility = Visibility.Visible;
        }

        private void OkClick(object sender, RoutedEventArgs e)
        {
            Login = LoginBox.Text.Trim();
            if (Login.Length == 0)
            {
                Show(Strings.SignInDialog_Msg_EnterYourLogin);
                LoginBox.Focus();
                return;
            }
            switch (_mode)
            {
                case Mode.SignIn:
                    Result = _db.SignIn(Login, PasswordBox.Password);
                    if (Result.Outcome == SignInOutcome.MustChangePassword)
                    {
                        ShowChangeFields(forced: true);
                        return;
                    }
                    break;
                case Mode.Verify:
                    Result = _db.VerifyUserPassword(Login, PasswordBox.Password);
                    break;
                case Mode.ChangePassword:
                    if (NewPasswordBox.Password != ConfirmBox.Password)
                    {
                        Show(Strings.SignInDialog_Msg_NewPasswordItsConfirmationDoNot);
                        ConfirmBox.Clear();
                        ConfirmBox.Focus();
                        return;
                    }
                    Result = _db.ChangeOwnPassword(Login, PasswordBox.Password, NewPasswordBox.Password);
                    // After a forced change at sign-in, sign in with the new password.
                    if (Result.Succeeded && _forcedChange)
                        Result = _db.SignIn(Login, NewPasswordBox.Password);
                    break;
            }
            if (Result is { Succeeded: true })
            {
                DialogResult = true;
                return;
            }
            Show(Result?.Message ?? Strings.SignInDialog_Msg_PasswordWasNotAccepted);
            PasswordBox.Clear();
            PasswordBox.Focus();
        }
    }

    /// <summary>The application's <see cref="IInAppPasswordPrompt"/>: <see cref="SignInDialog"/> in Verify mode.</summary>
    public sealed class SignInDialogPasswordPrompt : IInAppPasswordPrompt
    {
        public SignInResult? Verify(DatabaseService db, string login, string caption, string message)
        {
            var dlg = new SignInDialog(db, SignInDialog.Mode.Verify, login, message) { Title = caption };
            if (Application.Current?.MainWindow is { IsVisible: true } owner) dlg.Owner = owner;
            return dlg.ShowDialog() == true ? dlg.Result : null;
        }
    }
}
