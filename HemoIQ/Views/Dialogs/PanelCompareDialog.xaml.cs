using HemoIQ.Resources;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Views.Dialogs
{
    public partial class PanelCompareDialog : Window
    {
        private readonly DatabaseService _db;
        private readonly Models.Panel _selected;

        public PanelCompareDialog(DatabaseService db, Models.Panel selected, IReadOnlyList<Models.Panel> others, int? preferredId)
        {
            InitializeComponent();
            _db = db;
            _selected = selected;
            OtherPanelBox.ItemsSource = others;
            OtherPanelBox.SelectedItem = others.FirstOrDefault(p => p.PanelId == preferredId)
                ?? others.FirstOrDefault();
            RefreshCompare();
        }

        private void OtherPanelChanged(object sender, SelectionChangedEventArgs e) => RefreshCompare();

        private void RefreshCompare()
        {
            if (OtherPanelBox.SelectedItem is not Models.Panel other)
            {
                ExplanationBox.Text = Strings.PanelCompareDialog_Msg_SelectAnotherPanelCompare;
                TypingBox.Text = string.Empty;
                DiffGrid.ItemsSource = null;
                return;
            }

            var result = PanelComparer.Compare(
                PanelComparer.PanelLabel(_selected),
                _db.GetPanelCells(_selected.PanelId),
                _db.GetPanelDisplayAntigens(_selected.PanelId),
                PanelComparer.PanelLabel(other),
                _db.GetPanelCells(other.PanelId),
                _db.GetPanelDisplayAntigens(other.PanelId));
            ExplanationBox.Text = result.Explanation;
            TypingBox.Text = Strings.Format(nameof(Strings.PanelCompareDialog_Msg_TypingSelectedComparison), result.LeftTyping?.Display, result.RightTyping?.Display);
            DiffGrid.ItemsSource = result.TypingDiffs;
        }
    }
}
