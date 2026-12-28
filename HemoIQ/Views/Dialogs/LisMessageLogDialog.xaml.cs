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

            var inboundFolder = _settings.Current.LisInboundFolder;
            InboundHeaderText.Text = _db.IsTrainingDatabase
                ? "Training mode: inbound messages are never read into the training workspace."
                : string.IsNullOrWhiteSpace(inboundFolder)
                    ? "HL7 inbound is off: no HL7 inbound folder is set in Tools > Preferences."
                    : $"ADT^A01/A04/A08 and ORM^O01/OML^O21 messages are read from {inboundFolder}. An ACK for each is written to its " +
                      $"{Hl7InboundService.AckFolder} folder, and the file moves to {Hl7InboundService.ProcessedFolder} or {Hl7InboundService.ErrorFolder}. " +
                      "A specimen with a confirmed identification is never changed.";
            var inbound = Hl7InboundService.RecentMessages(_db, MaxMessages)
                .Select(r => new InboundRow(r.At, r.Outcome, r.MessageType, r.Accession, r.ControlId, r.File, r.Operator, r.Error ?? r.Changes))
                .ToList();
            InboundGrid.ItemsSource = inbound;
            var refused = inbound.Count(r => r.Outcome.StartsWith("Refused", System.StringComparison.Ordinal));
            ProcessInboundButton.IsEnabled = !_db.IsTrainingDatabase && !string.IsNullOrWhiteSpace(inboundFolder) && _db.Session.CanRecord;
            CountText.Text = $"{rows.Count} sent" + (failed > 0 ? $", {failed} failed" : "") +
                             $"; {inbound.Count} received" + (refused > 0 ? $", {refused} refused" : "");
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
                note = results.Count == 0 ? "No messages were waiting." :
                    $"{results.Count} message(s) read, {results.Count(r => !r.Accepted)} refused.";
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
