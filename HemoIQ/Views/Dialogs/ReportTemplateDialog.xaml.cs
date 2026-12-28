using HemoIQ.Resources;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>
    /// Edits the report template (#37) on a working copy of the settings. Nothing is saved here:
    /// Preferences saves and audits the template with the other settings.
    /// </summary>
    public partial class ReportTemplateDialog : Window
    {
        public sealed class SectionItem : INotifyPropertyChanged
        {
            public SectionItem(ReportSection section, bool enabled)
            {
                Section = section;
                _enabled = enabled || ReportTemplate.IsMandatory(section);
            }

            public ReportSection Section { get; }
            public bool CanTurnOff => !ReportTemplate.IsMandatory(Section);
            public string Display => ReportTemplate.Label(Section) + (CanTurnOff ? "" : "  (required)");

            private bool _enabled;
            public bool Enabled
            {
                get => _enabled;
                set
                {
                    var v = value || !CanTurnOff;
                    if (_enabled == v) return;
                    _enabled = v;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Enabled)));
                }
            }

            public event PropertyChangedEventHandler? PropertyChanged;

            /// <summary>What a screen reader reads for the list item (round 2 #37).</summary>
            public override string ToString() => Display;
        }

        private readonly LabSettings _working;
        private readonly string _dataFolder;
        private readonly ObservableCollection<SectionItem> _sections = new();
        private bool _loading = true;

        /// <summary>The edited template values (header lines, footer, sections, logo) on a copy of the settings.</summary>
        public LabSettings Result => _working;

        /// <param name="working">A copy of the settings; the dialog edits its template values.</param>
        /// <param name="dataFolder">Where a chosen logo is copied (the HemoIQ data folder when null).</param>
        public ReportTemplateDialog(LabSettings working, string? dataFolder = null)
        {
            _working = working ?? throw new ArgumentNullException(nameof(working));
            _dataFolder = dataFolder ?? AppDataPaths.Root;
            InitializeComponent();
            MaxHeight = Math.Max(400, SystemParameters.WorkArea.Height - 40);
            AddressBox.Text = working.ReportAddress;
            AccreditationBox.Text = working.ReportAccreditation;
            PhoneBox.Text = working.ReportPhone;
            FooterBox.Text = working.ReportFooter;
            AddressBox.MaxLength = ReportTemplate.MaxAddressLength;
            AccreditationBox.MaxLength = ReportTemplate.MaxAccreditationLength;
            PhoneBox.MaxLength = ReportTemplate.MaxPhoneLength;
            FooterBox.MaxLength = ReportTemplate.MaxFooterLength;
            LoadSections(ReportTemplate.Parse(working.ReportSections));
            SectionList.ItemsSource = _sections;
            _loading = false;
            UpdatePreview();
        }

        private void LoadSections(System.Collections.Generic.IEnumerable<ReportSectionChoice> choices)
        {
            _sections.Clear();
            foreach (var c in choices) _sections.Add(new SectionItem(c.Section, c.Enabled));
        }

        /// <summary>Copies the fields into the working settings and redraws the preview.</summary>
        public void UpdatePreview()
        {
            if (_loading) return;
            _working.ReportAddress = AddressBox.Text.Trim();
            _working.ReportAccreditation = AccreditationBox.Text.Trim();
            _working.ReportPhone = PhoneBox.Text.Trim();
            _working.ReportFooter = FooterBox.Text.Trim();
            _working.ReportSections = ReportTemplate.Format(_sections.Select(s => new ReportSectionChoice(s.Section, s.Enabled)));
            var logo = ReportLogo.Resolve(_working, _dataFolder);
            LogoText.Text = logo == null
                ? (string.IsNullOrWhiteSpace(_working.ReportLogoFile) ? Strings.ReportTemplateDialog_Msg_NoLogo : Strings.ReportTemplateDialog_Msg_LogoFileMissing + _working.ReportLogoFile)
                : _working.ReportLogoFile;
            LogoPreview.Source = logo == null ? null : LoadImage(logo);
            LogoPreview.Visibility = LogoPreview.Source == null ? Visibility.Collapsed : Visibility.Visible;
            PreviewBox.Text = ReportTemplatePreview.Build(_working, LogoPreview.Source != null);
        }

        private static BitmapImage? LoadImage(string path)
        {
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad; // do not keep the file open
                image.UriSource = new Uri(path);
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException or ArgumentException)
            {
                return null;
            }
        }

        private void FieldChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => UpdatePreview();

        private void SectionToggled(object sender, RoutedEventArgs e) => UpdatePreview();

        /// <summary>Moves the section at <paramref name="index"/> by <paramref name="delta"/> places; returns its new index.</summary>
        public int MoveSection(int index, int delta)
        {
            var target = index + delta;
            if (index < 0 || index >= _sections.Count || target < 0 || target >= _sections.Count) return index;
            _sections.Move(index, target);
            UpdatePreview();
            return target;
        }

        private void MoveUpClick(object sender, RoutedEventArgs e) =>
            SectionList.SelectedIndex = MoveSection(SectionList.SelectedIndex, -1);

        private void MoveDownClick(object sender, RoutedEventArgs e) =>
            SectionList.SelectedIndex = MoveSection(SectionList.SelectedIndex, 1);

        private void DefaultsClick(object sender, RoutedEventArgs e)
        {
            LoadSections(ReportTemplate.Parse(ReportTemplate.DefaultSectionsText));
            UpdatePreview();
        }

        private void ChooseLogoClick(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = Strings.ReportTemplateDialog_Msg_ChooseReportLogo,
                Filter = "Images (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg",
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                _working.ReportLogoFile = ReportLogo.Import(dlg.FileName, _dataFolder);
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(ex.Message, Strings.ReportTemplateDialog_Msg_ReportLogo, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            UpdatePreview();
        }

        private void RemoveLogoClick(object sender, RoutedEventArgs e)
        {
            _working.ReportLogoFile = "";
            UpdatePreview();
        }

        private void OkClick(object sender, RoutedEventArgs e)
        {
            UpdatePreview();
            DialogResult = true;
        }
    }
}
