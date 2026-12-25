using System.Windows;
using HemoIQ.Data;
using HemoIQ.Services;
using HemoIQ.Services.Lis;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>Tools > LIS Message Log: recent HL7 messages written or failed, from the audit trail.</summary>
    public partial class LisMessageLogDialog : Window
    {
        public const int MaxMessages = 200;

        private readonly DatabaseService _db;
        private readonly ISettingsProvider _settings;

        public LisMessageLogDialog(DatabaseService db, ISettingsProvider? settings = null)
        {
            InitializeComponent();
            _db = db;
            _settings = settings ?? db.Settings;
            Load();
        }

        private void Load()
        {
            var folder = _settings.Current.LisOutboundFolder;
            HeaderText.Text = string.IsNullOrWhiteSpace(folder)
                ? "LIS export is off: no HL7 outbound folder is set in Tools > Preferences. Earlier messages are listed below."
                : $"HL7 v2.5 ORU^R01 messages are written to {folder}. Each message is recorded here by control id and file name; " +
                  "the message content is not kept in HemoIQ.";
            var rows = LisExportService.RecentMessages(_db, MaxMessages);
            MessagesGrid.ItemsSource = rows;
            var failed = rows.Count(r => r.Outcome == "Failed");
            CountText.Text = $"{rows.Count} message(s)" + (failed > 0 ? $", {failed} failed" : "");
        }

        private void RefreshClick(object sender, RoutedEventArgs e) => Load();
    }
}
