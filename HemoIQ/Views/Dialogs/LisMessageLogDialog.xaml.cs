using HemoIQ.Resources;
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
                ? Strings.LisMessageLogDialog_Msg_LISExportOffNoHL7Outbound
                : Strings.Format(nameof(Strings.LisMessageLogDialog_Msg_HL7V25ORUR01Messages), folder);
            var rows = LisExportService.RecentMessages(_db, MaxMessages);
            MessagesGrid.ItemsSource = rows;
            var failed = rows.Count(r => r.Outcome == "Failed");

            var inboundFolder = _settings.Current.LisInboundFolder;
            InboundHeaderText.Text = _db.IsTrainingDatabase
                ? Strings.LisMessageLogDialog_Msg_TrainingModeInboundMessagesNeverRead
                : string.IsNullOrWhiteSpace(inboundFolder)
                    ? Strings.LisMessageLogDialog_Msg_HL7InboundOffNoHL7Inbound
                    : Strings.Format(nameof(Strings.LisMessageLogDialog_Msg_ADTA01A04A08ORMO01), inboundFolder, Hl7InboundService.AckFolder, Hl7InboundService.ProcessedFolder, Hl7InboundService.ErrorFolder);
            var inbound = Hl7InboundService.RecentMessages(_db, MaxMessages)
                .Select(r => new InboundRow(r.At, r.Outcome, r.MessageType, r.Accession, r.ControlId, r.File, r.Operator, r.Error ?? r.Changes))
                .ToList();
            InboundGrid.ItemsSource = inbound;
            var refused = inbound.Count(r => r.Outcome.StartsWith("Refused", System.StringComparison.Ordinal));
            ProcessInboundButton.IsEnabled = !_db.IsTrainingDatabase && !string.IsNullOrWhiteSpace(inboundFolder) && _db.Session.CanRecord;
            CountText.Text = Strings.Format(nameof(Strings.LisMessageLogDialog_Msg_Sent), rows.Count) + (failed > 0 ? Strings.Format(nameof(Strings.LisMessageLogDialog_Msg_Failed), failed) : "") +
                             Strings.Format(nameof(Strings.LisMessageLogDialog_Msg_Received), inbound.Count) + (refused > 0 ? Strings.Format(nameof(Strings.LisMessageLogDialog_Msg_Refused), refused) : "");
        }

        /// <summary>A row of the inbound grid.</summary>
        public sealed record InboundRow(string At, string Outcome, string? MessageType, string? Accession, string? ControlId,
            string? File, string Operator, string? Detail);

        private void RefreshClick(object sender, RoutedEventArgs e) => Load();

        // async void: a WPF event handler; the work runs in the background and errors are shown here.
        private async void ProcessInboundClick(object sender, RoutedEventArgs e)
        {
            ProcessInboundButton.IsEnabled = false;
            string note;
            try
            {
                var service = new Hl7InboundService(_db, _settings);
                var results = await System.Threading.Tasks.Task.Run(service.ProcessPending);
                note = results.Count == 0 ? Strings.LisMessageLogDialog_Msg_NoMessagesWereWaiting :
                    Strings.Format(nameof(Strings.LisMessageLogDialog_Msg_MessageSReadRefused), results.Count, results.Count(r => !r.Accepted));
            }
            catch (System.Exception ex) when (ex is System.UnauthorizedAccessException or System.InvalidOperationException or System.IO.IOException)
            {
                note = ex.Message;
            }
            Load();
            LogTabs.SelectedIndex = 1;
            InboundHeaderText.Text = note + " " + InboundHeaderText.Text;
        }
    }
}
