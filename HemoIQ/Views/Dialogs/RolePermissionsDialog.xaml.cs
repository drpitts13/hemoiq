using HemoIQ.Resources;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>
    /// Tools > Roles and Permissions (#17): a grid of permissions (rows) by roles (columns). Fixed
    /// cells (<see cref="AccessControl.FixedGrant"/>) are disabled. Save needs Manage users and a
    /// reason; the database refuses a matrix that would lock the laboratory out.
    /// </summary>
    public partial class RolePermissionsDialog : Window
    {
        private readonly DatabaseService _db;
        private readonly Dictionary<(string Role, Permission Permission), CheckBox> _boxes = new();

        /// <summary>The stored matrix when the dialog opened (#22): a save is refused if it changed meanwhile.</summary>
        private RolePermissionMatrix _opened;

        public RolePermissionsDialog(DatabaseService db)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
            InitializeComponent();
            BuildGrid();
            _opened = db.GetRolePermissions();
            ShowMatrix(_opened);
            var canEdit = AccessControl.Can(db, Permission.ManageUsers);
            AccessText.Text = canEdit
                ? Strings.RolePermissionsDialog_Msg_YouCanChangeThesePermissions
                : Strings.RolePermissionsDialog_Msg_ViewOnlyYouNeedManageUsers;
            SaveButton.IsEnabled = canEdit;
        }

        /// <summary>The matrix the boxes show now.</summary>
        public RolePermissionMatrix Current() =>
            new(_boxes.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key));

        private void BuildGrid()
        {
            var roles = UserRole.Options;
            var permissions = Enum.GetValues<Permission>();
            MatrixGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            foreach (var _ in roles) MatrixGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            MatrixGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
            for (var c = 0; c < roles.Count; c++)
            {
                var header = new TextBlock
                {
                    Text = roles[c].Label, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
                };
                Grid.SetColumn(header, c + 1);
                MatrixGrid.Children.Add(header);
            }
            for (var r = 0; r < permissions.Length; r++)
            {
                var p = permissions[r];
                MatrixGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
                var label = new TextBlock
                {
                    Text = AccessControl.Label(p), VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = "May " + AccessControl.Describe(p) + ".",
                };
                Grid.SetRow(label, r + 1);
                MatrixGrid.Children.Add(label);
                for (var c = 0; c < roles.Count; c++)
                {
                    var role = roles[c].Code;
                    var fixedGrant = AccessControl.FixedGrant(role, p);
                    var box = new CheckBox
                    {
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                        IsEnabled = fixedGrant == null,
                        ToolTip = fixedGrant == null
                            ? $"{roles[c].Label}: {AccessControl.Label(p)}"
                            : fixedGrant == true
                                ? Strings.RolePermissionsDialog_Msg_FixedAdministratorAlwaysKeepsUserRole
                                : Strings.RolePermissionsDialog_Msg_FixedReadOnlyRoleCanNever,
                    };
                    System.Windows.Automation.AutomationProperties.SetName(box, $"{roles[c].Label} may {AccessControl.Describe(p)}");
                    Grid.SetRow(box, r + 1);
                    Grid.SetColumn(box, c + 1);
                    MatrixGrid.Children.Add(box);
                    _boxes[(role, p)] = box;
                }
            }
        }

        private void ShowMatrix(RolePermissionMatrix matrix)
        {
            foreach (var ((role, permission), box) in _boxes)
                box.IsChecked = AccessControl.FixedGrant(role, permission) ?? matrix.Grants(role, permission);
        }

        private void RestoreDefaults_Click(object sender, RoutedEventArgs e) => ShowMatrix(RolePermissionMatrix.Defaults);

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            var matrix = Current();
            if (matrix.SameAs(_db.GetRolePermissions()))
            {
                DialogResult = false;
                return;
            }
            try
            {
                _db.SaveRolePermissions(matrix, ReasonBox.Text, _opened);
            }
            catch (ConcurrencyConflictException ex)
            {
                MessageBox.Show(ex.Message, Strings.RolePermissionsDialog_Msg_RolesPermissions, MessageBoxButton.OK, MessageBoxImage.Warning);
                _opened = _db.GetRolePermissions();
                ShowMatrix(_opened);
                return;
            }
            catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or ArgumentException)
            {
                MessageBox.Show(ex.Message, Strings.RolePermissionsDialog_Msg_RolesPermissions, MessageBoxButton.OK, MessageBoxImage.Warning);
                ReasonBox.Focus();
                return;
            }
            DialogResult = true;
        }
    }
}
