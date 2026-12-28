using HemoIQ.Resources;
using System;
using System.Windows;
using HemoIQ.Data;
using HemoIQ.Data.Providers;
using HemoIQ.Services;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>Tools &gt; Copy SQLite Data to SQL Server (#44); the work is <see cref="DatabaseCopyService"/>.</summary>
    public partial class CopyToSqlServerDialog : Window
    {
        private readonly DatabaseService _source;
        private readonly DatabaseConnectionSettings _target;
        private readonly DialogBusy _busy;

        public CopyToSqlServerDialog(DatabaseService source, DatabaseConnectionSettings target)
        {
            _source = source ?? throw new ArgumentNullException(nameof(source));
            _target = target ?? throw new ArgumentNullException(nameof(target));
            InitializeComponent();
            _busy = new DialogBusy(this);
            SourceText.Text = source.IsSqlServer ? source.DatabaseDisplayName : source.DbPath;
            TargetText.Text = target.IsSqlServer ? target.DisplayName : Strings.CopyToSqlServerDialog_Msg_NoSQLServerDatabaseSetSet;
            var problem = DatabaseCopyService.Problem(source, target);
            CopyButton.IsEnabled = problem == null;
            if (problem != null) ResultText.Text = problem;
        }

        private async void Copy_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(this,
                    Strings.Format(nameof(Strings.CopyToSqlServerDialog_Msg_CopyEveryTableIntoSQLServer), _source.DbPath, _target.DisplayName),
                    Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            try
            {
                var result = await _busy.RunAsync(Strings.CopyToSqlServerDialog_Msg_Copying, () => DatabaseCopyService.Copy(_source, _target));
                ResultText.Text = result.Message + Strings.CopyToSqlServerDialog_Msg_SwitchOtherWorkstationsToolsDatabaseConnection;
                CopyButton.IsEnabled = false;
            }
            catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or ArgumentException
                                           or System.Data.Common.DbException or System.IO.IOException)
            {
                ResultText.Text = Strings.CopyToSqlServerDialog_Msg_NothingWasCopied + ex.Message;
            }
        }
    }
}
