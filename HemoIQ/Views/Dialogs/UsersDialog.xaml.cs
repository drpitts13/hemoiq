using HemoIQ.Resources;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Views.Dialogs
{
    public partial class UsersDialog : Window
    {
        private readonly DatabaseService _db;
        private sealed record RoleOption(string Code, string Label);

        public UsersDialog(DatabaseService db)
        {
            _db = db;
            InitializeComponent();
            RoleBox.ItemsSource = UserRole.Options.Select(o => new RoleOption(o.Code, o.Label)).ToList();
            var firstRole = AccessControl.RegistryEnabled(db) ? UserRole.Technologist : UserRole.Administrator; // first user: Administrator
            RoleBox.SelectedItem = ((System.Collections.Generic.List<RoleOption>)RoleBox.ItemsSource).First(r => r.Code == firstRole);
            Reload();
        }

        private void Reload()
        {
            UsersGrid.ItemsSource = _db.GetUsers();
            InAppModeCheck.IsChecked = _db.InAppAccountsEnabled;
            var me = AccessControl.CurrentUser(_db);
            CurrentUserText.Text = !AccessControl.RegistryEnabled(_db)
                ? Strings.Format(nameof(Strings.UsersDialog_Msg_NoUsersRegisteredSignedWindowsLogin), _db.Session.CurrentLogin)
                : me == null
                    ? Strings.Format(nameof(Strings.UsersDialog_Msg_WindowsLoginNotActiveUser), _db.Session.CurrentLogin)
                    : Strings.Format(nameof(Strings.UsersDialog_Msg_Signed), me.DisplayName, me.RoleLabel);
        }

        private void UsersGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (UsersGrid.SelectedItem is not AppUser u) return;
            LoginBox.Text = u.Login;
            InitialsBox.Text = u.Initials;
            NameBox.Text = u.Name;
            RoleBox.SelectedItem = ((System.Collections.Generic.List<RoleOption>)RoleBox.ItemsSource)
                .FirstOrDefault(r => r.Code == u.Role);
            ActiveCheck.IsChecked = u.Active;
        }

        private void UseMyLogin_Click(object sender, RoutedEventArgs e) => LoginBox.Text = _db.Session.CurrentLogin;

        // ── HemoIQ accounts (#24) ───────────────────────────────────────────

        private void SetPassword_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var login = LoginBox.Text.Trim();
                // Your own first password is yours to keep; anyone else must change theirs at the next sign-in.
                var own = string.Equals(login, _db.Session.CurrentLogin, StringComparison.OrdinalIgnoreCase);
                _db.SetUserPassword(login, NewPasswordBox.Password, mustChange: !own);
                NewPasswordBox.Clear();
                Reload();
                MessageBox.Show(own
                        ? Strings.UsersDialog_Msg_YourHemoIQPasswordWasSet
                        : Strings.Format(nameof(Strings.UsersDialog_Msg_HemoIQPasswordWasSetTheyMust), login),
                    Strings.UsersDialog_Msg_UsersRoles, MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
            {
                MessageBox.Show(ex.Message, Strings.UsersDialog_Msg_UsersRoles, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Unlock_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                _db.UnlockAccount(LoginBox.Text.Trim());
                Reload();
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
            {
                MessageBox.Show(ex.Message, Strings.UsersDialog_Msg_UsersRoles, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void InAppMode_Click(object sender, RoutedEventArgs e)
        {
            var mode = InAppModeCheck.IsChecked == true ? SignInMode.InApp : SignInMode.Windows;
            var reason = new ReasonDialog(Strings.Format(nameof(Strings.UsersDialog_Msg_ChangeHowPeopleSignEnterReason), SignInMode.Label(mode))) { Owner = this };
            if (reason.ShowDialog() == true)
            {
                try
                {
                    _db.SetSignInMode(mode, reason.Reason);
                    MessageBox.Show(mode == SignInMode.InApp
                            ? Strings.UsersDialog_Msg_HemoIQAccountsNextStartEveryoneSigns
                            : Strings.UsersDialog_Msg_WindowsLoginsUsedAgainNextStart,
                        Strings.UsersDialog_Msg_UsersRoles, MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
                {
                    MessageBox.Show(ex.Message, Strings.UsersDialog_Msg_UsersRoles, MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            Reload();
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // The version of the user the form was filled from (#22): checked again on save.
                var shown = UsersGrid.SelectedItem as AppUser;
                _db.SaveUser(new AppUser
                {
                    RowVersion = shown != null && string.Equals(shown.Login, LoginBox.Text.Trim(), StringComparison.OrdinalIgnoreCase)
                        ? shown.RowVersion : null,
                    Login = LoginBox.Text,
                    Initials = InitialsBox.Text,
                    Name = NameBox.Text,
                    Role = (RoleBox.SelectedItem as RoleOption)?.Code ?? UserRole.Technologist,
                    Active = ActiveCheck.IsChecked == true,
                });
                Reload();
            }
            catch (ConcurrencyConflictException ex)
            {
                MessageBox.Show(ex.Message, Strings.UsersDialog_Msg_UsersRoles, MessageBoxButton.OK, MessageBoxImage.Warning);
                Reload();
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
            {
                MessageBox.Show(ex.Message, Strings.UsersDialog_Msg_UsersRoles, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
