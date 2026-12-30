using HemoIQ.Resources;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using HemoIQ.Models;

namespace HemoIQ.Views.Dialogs
{
    public partial class PanelRunDialog : Window
    {
        private static Dictionary<string, CellTreatment> CellTreatmentOptions => new()
        {
            { Strings.PanelRunDialog_Msg_UntreatedNone, CellTreatment.None },
            { Strings.PanelRunDialog_Msg_FicinTreated, CellTreatment.Ficin  },
            { Strings.PanelRunDialog_Msg_PapainTreated, CellTreatment.Papain },
            { Strings.PanelRunDialog_Msg_DTTTreated, CellTreatment.DTT    },
        };

        private static Dictionary<string, SerumTreatment> SerumTreatmentOptions => new()
        {
            { Strings.PanelRunDialog_Msg_None, SerumTreatment.None               },
            { Strings.PanelRunDialog_Msg_PrewarmedSerum,         SerumTreatment.Prewarmed           },
            { Strings.PanelRunDialog_Msg_AbsorbedR1R1DCeDCe, SerumTreatment.AlloAdsorptionR1R1  },
            { Strings.PanelRunDialog_Msg_AbsorbedR2R2DcEDcE, SerumTreatment.AlloAdsorptionR2R2  },
            { Strings.PanelRunDialog_Msg_AbsorbedRrCeCe,    SerumTreatment.AlloAdsorptionRr    },
            { Strings.PanelRunDialog_Msg_Autoadsorption, SerumTreatment.AutoAdsorption       },
            { Strings.PanelRunDialog_Msg_AbsorbedPhenotypedCells, SerumTreatment.AlloAdsorption },
        };

        private static Dictionary<string, string> CompletenessOptions => new()
        {
            { Strings.PanelRunDialog_Msg_CompletenessNotRecorded, AdsorptionCompleteness.NotRecorded },
            { Strings.PanelRunDialog_Msg_CompletenessComplete, AdsorptionCompleteness.Complete },
            { Strings.PanelRunDialog_Msg_CompletenessIncomplete, AdsorptionCompleteness.Incomplete },
        };

        // Choices as shown: the lab's method name (Preferences) first when it has one, e.g. "Ficin panel (Ficin-treated)".
        private readonly Dictionary<string, CellTreatment> _cellChoices = new();
        private readonly Dictionary<string, SerumTreatment> _serumChoices = new();

        public CellTreatment SelectedCellTreatment =>
            _cellChoices.TryGetValue(CellTreatmentBox.SelectedItem?.ToString() ?? "", out var ct)
                ? ct : CellTreatment.None;

        public SerumTreatment SelectedSerumTreatment =>
            _serumChoices.TryGetValue(SerumTreatmentBox.SelectedItem?.ToString() ?? "", out var st)
                ? st : SerumTreatment.None;

        private static string Shown(Services.MethodNames names, string key, string usual) =>
            names.ByKey.TryGetValue(key, out var custom) ? $"{custom} ({usual})" : usual;

        public string RunLabel => LabelBox.Text.Trim();

        /// <summary>True when the selected serum treatment is an adsorption, so the phenotype and completeness apply.</summary>
        public bool IsAdsorption =>
            SelectedSerumTreatment == SerumTreatment.AutoAdsorption || Services.AdsorptionModel.IsAlloAdsorption(SelectedSerumTreatment);

        /// <summary>The adsorbing cells' phenotype as typed (blank when not an adsorption).</summary>
        public string AdsorbingPhenotype => IsAdsorption ? AdsorbingPhenotypeBox.Text.Trim() : string.Empty;

        /// <summary>The <see cref="Models.AdsorptionCompleteness"/> code chosen (blank when not an adsorption).</summary>
        public string AdsorptionCompletenessCode =>
            IsAdsorption && CompletenessOptions.TryGetValue(AdsorptionCompletenessBox.SelectedItem?.ToString() ?? "", out var code)
                ? code : AdsorptionCompleteness.NotRecorded;
        public bool CopyGradesFromCurrentRun => CopyGradesCheck.IsChecked == true;

        public PanelRunDialog()
        {
            InitializeComponent();

            var names = Services.MethodNames.FromSettings(Services.AppSettings.Current);
            foreach (var (usual, t) in CellTreatmentOptions)
                _cellChoices[Shown(names, t.ToString(), usual)] = t;
            foreach (var (usual, t) in SerumTreatmentOptions)
                _serumChoices[Shown(names, t.ToString(), usual)] = t;
            CellTreatmentBox.ItemsSource = _cellChoices.Keys.ToList();
            CellTreatmentBox.SelectedIndex = 0;
            SerumTreatmentBox.ItemsSource = _serumChoices.Keys.ToList();
            SerumTreatmentBox.SelectedIndex = 0;
            AdsorptionCompletenessBox.ItemsSource = CompletenessOptions.Keys.ToList();
            AdsorptionCompletenessBox.SelectedIndex = 0;

            CellTreatmentBox.SelectionChanged += (_, _) => UpdateInfoText();
            SerumTreatmentBox.SelectionChanged += (_, _) => UpdateInfoText();
            UpdateInfoText();
        }

        private void UpdateInfoText()
        {
            var ct = SelectedCellTreatment;
            var st = SelectedSerumTreatment;

            var lines = new List<string>();

            if (ct == CellTreatment.Ficin || ct == CellTreatment.Papain)
                lines.Add(Strings.PanelRunDialog_Msg_CellsDestroysMNSS);
            else if (ct == CellTreatment.DTT)
                lines.Add(Strings.PanelRunDialog_Msg_CellsDestroysKKKpaKpb);

            if (st == SerumTreatment.Prewarmed)
                lines.Add(Strings.PanelRunDialog_Msg_SerumPhaseNotInterpretableColdIgM);
            else if (st == SerumTreatment.AlloAdsorptionR1R1)
                lines.Add(Strings.PanelRunDialog_Msg_SerumAbsorbedR1R1RemovesAntiD);
            else if (st == SerumTreatment.AlloAdsorptionR2R2)
                lines.Add(Strings.PanelRunDialog_Msg_SerumAbsorbedR2R2RemovesAntiD);
            else if (st == SerumTreatment.AlloAdsorptionRr)
                lines.Add(Strings.PanelRunDialog_Msg_SerumAbsorbedRrRemovesAntiC);
            else if (st == SerumTreatment.AutoAdsorption)
                lines.Add(Strings.PanelRunDialog_Msg_SerumAutoadsorbedAutoantibodyRemovedAlloantibodi);
            else if (st == SerumTreatment.AlloAdsorption)
                lines.Add(Strings.PanelRunDialog_Msg_SerumAbsorbedPhenotypedCells);

            AdsorbingPhenotypeBox.IsEnabled = IsAdsorption;
            AdsorptionCompletenessBox.IsEnabled = IsAdsorption;

            InfoText.Text = string.Join("\n", lines);
        }

        private void SaveClick(object sender, RoutedEventArgs e) => DialogResult = true;
    }
}
