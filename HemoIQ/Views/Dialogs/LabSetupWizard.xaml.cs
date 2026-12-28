using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>
    /// First-run lab setup (round 2 #38): laboratory name and report header, the first Administrator,
    /// ACS antigens, backups and the theme. Every step can be skipped; Finish applies the steps that were
    /// not skipped through <see cref="LabSetup.Apply"/> (one audited settings change). Offered at start-up
    /// only while the database has no lab profile; Tools &gt; Lab Setup Wizard opens it at any time.
    /// </summary>
    public partial class LabSetupWizard : Window
    {
        public const int StepCount = 5;
        public static readonly string[] StepTitles =
        {
            "Laboratory and report header", "Users and roles", "ACS antigens", "Backups", "Theme",
        };

        private static readonly string[] StepIntros =
        {
            "The laboratory name, department and the header printed on reports. Reports can be fine-tuned later in Tools > Preferences > Report template.",
            "HemoIQ lets anyone record results until the first user is registered. Register yourself as the first Administrator, then add the other users and their roles.",
            "Antibodies to these antigens must also be ruled out, besides the fixed core, before 'All clinically significant antibodies ruled out' is suggested.",
            "Where and how often the database is backed up. Use a folder on another disk or a network share.",
            "Colours for this workstation: follow Windows, Light, Dark or High contrast.",
        };

        private readonly DatabaseService _db;
        private readonly ISettingsProvider _settings;
        private readonly bool[] _skipped = new bool[StepCount];
        private readonly FrameworkElement[] _steps;

        private sealed record DisplayChoice(string Name, string Display);

        public LabSetupWizard(DatabaseService db, ISettingsProvider settings)
        {
            _db = db;
            _settings = settings;
            InitializeComponent();
            _steps = new FrameworkElement[] { LabStep, UsersStep, AcsStep, BackupStep, ThemeStep };
            Load(settings.Current);
            ShowStep(0);
        }

        /// <summary>The step on screen, 0 to <see cref="StepCount"/> − 1.</summary>
        public int Step { get; private set; }

        /// <summary>The settings that Finish changed (empty until then, or when nothing changed).</summary>
        public IReadOnlyList<string> Changed { get; private set; } = Array.Empty<string>();

        /// <summary>The Administrator registered by the users step, or null.</summary>
        public string? RegisteredAdministrator { get; private set; }

        public bool IsSkipped(int step) => _skipped[step];

        private void Load(LabSettings s)
        {
            var defaults = LabSettings.CreateDefault();
            LabNameBox.Text = s.LabName == defaults.LabName ? "" : s.LabName;
            DepartmentBox.Text = s.Department;
            AddressBox.Text = s.ReportAddress;
            PhoneBox.Text = s.ReportPhone;
            AccreditationBox.Text = s.ReportAccreditation;
            AcsBox.Text = s.AcsAdditionalAntigens;
            AcsHint.Text = $"Core antigens (always): {string.Join(", ", AntigenConstants.AcsCoreAntigens)}. Case-sensitive names, separated by commas; blank = core only.";
            BackupFolderBox.Text = s.BackupFolder;
            BackupIntervalBox.Text = s.BackupIntervalHours.ToString(CultureInfo.CurrentCulture);
            BackupKeepBox.Text = s.BackupKeepCount.ToString(CultureInfo.CurrentCulture);
            WizardThemeBox.ItemsSource = new[]
            {
                new DisplayChoice(nameof(Themes.ThemeChoice.System), HemoIQ.Resources.Strings.Theme_System),
                new DisplayChoice(nameof(Themes.ThemeChoice.Light), HemoIQ.Resources.Strings.Theme_Light),
                new DisplayChoice(nameof(Themes.ThemeChoice.Dark), HemoIQ.Resources.Strings.Theme_Dark),
                new DisplayChoice(nameof(Themes.ThemeChoice.HighContrast), HemoIQ.Resources.Strings.Theme_HighContrast),
            };
            WizardThemeBox.SelectedValue = Themes.ThemeManager.Normalize(s.Theme);
            RefreshUsers();
        }

        private void RefreshUsers()
        {
            var users = _db.GetUsers();
            var active = users.Count(u => u.Active);
            var noUsers = active == 0;
            FirstAdminFields.Visibility = noUsers ? Visibility.Visible : Visibility.Collapsed;
            UsersSummary.Text = noUsers
                ? "No users are registered yet. Enter your Windows login to become the first Administrator (leave it blank to do this later)."
                : $"{active} active user(s) are registered, {users.Count(u => u.Active && u.Role == UserRole.Administrator)} of them Administrator(s). Manage users adds more and changes roles.";
            if (noUsers && AdminLoginBox.Text.Length == 0)
                AdminLoginBox.Text = AccessControl.CurrentLogin(_db);
        }

        private void ShowStep(int step)
        {
            Step = Math.Clamp(step, 0, StepCount - 1);
            for (var i = 0; i < _steps.Length; i++)
                _steps[i].Visibility = i == Step ? Visibility.Visible : Visibility.Collapsed;
            StepTitle.Text = $"Step {Step + 1} of {StepCount}: {StepTitles[Step]}";
            StepIntro.Text = StepIntros[Step];
            BackButton.IsEnabled = Step > 0;
            NextButton.Content = Step == StepCount - 1 ? "_Finish" : "_Next";
            System.Windows.Automation.AutomationProperties.SetName(NextButton, Step == StepCount - 1 ? "Finish" : "Next");
        }

        /// <summary>Goes to the next step keeping this one (Finish on the last step); returns the problems, empty when done.</summary>
        public List<string> Next()
        {
            _skipped[Step] = false;
            return Advance();
        }

        /// <summary>Skips this step (its settings stay as they are) and goes to the next one.</summary>
        public List<string> SkipStep()
        {
            _skipped[Step] = true;
            return Advance();
        }

        public void Back() => ShowStep(Step - 1);

        private List<string> Advance()
        {
            if (Step < StepCount - 1)
            {
                ShowStep(Step + 1);
                return new List<string>();
            }
            return Finish();
        }

        /// <summary>The wizard's choices; steps that were skipped give nulls.</summary>
        public LabSetupChoices Choices(out List<string> problems)
        {
            problems = new List<string>();
            var c = new LabSetupChoices();
            if (!_skipped[0])
            {
                c.LabName = string.IsNullOrWhiteSpace(LabNameBox.Text) ? null : LabNameBox.Text;
                c.Department = DepartmentBox.Text;
                c.ReportAddress = AddressBox.Text;
                c.ReportPhone = PhoneBox.Text;
                c.ReportAccreditation = AccreditationBox.Text;
            }
            if (!_skipped[2]) c.AcsAdditionalAntigens = AcsBox.Text;
            if (!_skipped[3])
            {
                c.BackupFolder = BackupFolderBox.Text;
                if (int.TryParse(BackupIntervalBox.Text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var hours)) c.BackupIntervalHours = hours;
                else problems.Add("Back up every: enter a whole number of hours (0 = off).");
                if (int.TryParse(BackupKeepBox.Text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var keep)) c.BackupKeepCount = keep;
                else problems.Add("Backups to keep: enter a whole number.");
            }
            if (!_skipped[4]) c.Theme = WizardThemeBox.SelectedValue as string;
            problems.AddRange(LabSetup.Validate(c));
            return c;
        }

        /// <summary>Applies the steps not skipped (audited), registers the first Administrator, and closes. Returns the problems, empty when done.</summary>
        public List<string> Finish()
        {
            var choices = Choices(out var problems);
            var admin = !_skipped[1] && FirstAdminFields.Visibility == Visibility.Visible && AdminLoginBox.Text.Trim().Length > 0
                ? new AppUser { Login = AdminLoginBox.Text.Trim(), Initials = AdminInitialsBox.Text, Name = AdminNameBox.Text, Role = UserRole.Administrator, Active = true }
                : null;
            if (admin != null && LabSettings.NormalizeInitials(admin.Initials).Length == 0)
                problems.Add("Enter the Administrator's initials, or clear the login to register users later.");
            if (problems.Count > 0) return problems;
            try
            {
                // Settings first: registering a user turns on access control for this login.
                Changed = LabSetup.Apply(_db, _settings, choices, LabSetup.Completed);
                if (admin != null)
                {
                    _db.SaveUser(admin);
                    RegisteredAdministrator = admin.Login;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
            {
                return new List<string> { ex.Message };
            }
            Done = true;
            return new List<string>();
        }

        /// <summary>True once Finish succeeded.</summary>
        public bool Done { get; private set; }

        /// <summary>Skip setup: records the decision (not offered again at start-up) without changing a setting.</summary>
        public void SkipSetup()
        {
            try { LabSetup.RecordSkipped(_db, _settings); }
            catch (UnauthorizedAccessException ex) { AppLog.Error("Lab setup skip was not recorded", ex); }
        }

        // ── Buttons ───────────────────────────────────────────────────────────

        private void NextClick(object sender, RoutedEventArgs e) => Report(Next());

        private void SkipStepClick(object sender, RoutedEventArgs e) => Report(SkipStep());

        private void BackClick(object sender, RoutedEventArgs e) => Back();

        private void Report(List<string> problems)
        {
            if (problems.Count > 0)
            {
                MessageBox.Show(this, string.Join("\n", problems), Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (Done) DialogResult = true;
        }

        private void SkipSetupClick(object sender, RoutedEventArgs e)
        {
            SkipSetup();
            DialogResult = false;
        }

        private void ManageUsersClick(object sender, RoutedEventArgs e)
        {
            new UsersDialog(_db) { Owner = this }.ShowDialog();
            RefreshUsers();
        }

        private void BrowseBackupClick(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Backup folder" };
            if (!string.IsNullOrWhiteSpace(BackupFolderBox.Text)) dialog.InitialDirectory = BackupFolderBox.Text;
            if (dialog.ShowDialog(this) == true) BackupFolderBox.Text = dialog.FolderName;
        }
    }
}
