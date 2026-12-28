using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    /// <summary>One antigen box as bound on the heat map: text with its symbol, colours and the reason.</summary>
    public sealed class HeatMapCellView
    {
        public HeatMapCellView(MatrixCell cell, MatrixRow? row = null, AnalysisResult? result = null)
        {
            Text = cell.Text;
            // The box's own reason, then the Explain Analysis lines about this cell (round 2 #39).
            Why = row == null ? cell.Why : WhyTooltip.Compose(cell.Why, WhyTooltip.ForCell(result, cell.Antigen, row.PanelName, row.CellNumber));
            Background = ExclusionMatrixPalette.Background(cell.Role, cell.Zygosity == MatrixZygosity.Homozygous);
            BackgroundKey = ExclusionMatrixPalette.Key(cell.Role, cell.Zygosity == MatrixZygosity.Homozygous);
            IsRuledOut = cell.Role == MatrixRole.RuledOut;
            IsBold = cell.Zygosity == MatrixZygosity.Homozygous || cell.Role == MatrixRole.Conflicting;
        }

        public string Text { get; }
        public string Why { get; }
        /// <summary>The Light theme colour, #RRGGBB.</summary>
        public string Background { get; }
        /// <summary>The theme brush key of the role (follows the theme).</summary>
        public string BackgroundKey { get; }
        public bool IsRuledOut { get; }
        public bool IsBold { get; }
    }

    /// <summary>One cell-in-a-run row of the heat map.</summary>
    public sealed class HeatMapRowView
    {
        public HeatMapRowView(MatrixRow row, AnalysisResult? result = null)
        {
            RunLabel = row.RunLabel;
            PanelName = row.PanelName;
            CellNumber = row.CellNumber;
            Reactivity = row.Reactivity;
            ReactivityWhy = row.ReactivityWhy;
            ReactivityBackground = ExclusionMatrixPalette.Background(row.ReactivityRole, false);
            ReactivityBackgroundKey = ExclusionMatrixPalette.Key(row.ReactivityRole, false);
            Cells = row.Cells.Select(c => new HeatMapCellView(c, row, result)).ToList();
        }

        public string RunLabel { get; }
        public string PanelName { get; }
        public string CellNumber { get; }
        public string Reactivity { get; }
        public string ReactivityWhy { get; }
        public string ReactivityBackground { get; }
        public string ReactivityBackgroundKey { get; }
        public IReadOnlyList<HeatMapCellView> Cells { get; }
    }

    /// <summary>Role colours; every role also has a symbol and the dosage is in the text, so colour is never the only cue.</summary>
    public static class ExclusionMatrixPalette
    {
        public static string Background(MatrixRole role, bool homozygous) => role switch
        {
            MatrixRole.RuledOut => homozygous ? "#81C784" : "#C8E6C9",
            MatrixRole.Consistent => homozygous ? "#64B5F6" : "#BBDEFB",
            MatrixRole.Conflicting => homozygous ? "#FF8A65" : "#FFCCBC",
            MatrixRole.NotEvaluable => "#E0E0E0",
            _ => homozygous ? "#F5F5F5" : "#FFFFFF",
        };

        /// <summary>The theme brush key of a role (Themes/*.xaml); <see cref="Background"/> is its Light value.</summary>
        public static string Key(MatrixRole role, bool homozygous) => role switch
        {
            MatrixRole.RuledOut => homozygous ? "HeatRuledOutStrongBackground" : "HeatRuledOutBackground",
            MatrixRole.Consistent => homozygous ? "HeatConsistentStrongBackground" : "HeatConsistentBackground",
            MatrixRole.Conflicting => homozygous ? "HeatConflictingStrongBackground" : "HeatConflictingBackground",
            MatrixRole.NotEvaluable => "HeatNotEvaluableBackground",
            _ => homozygous ? "HeatNeutralStrongBackground" : "HeatNeutralBackground",
        };
    }

    /// <summary>
    /// The Analysis tab's Heat map: the exclusion matrix of the shown analysis (<see cref="ExclusionMatrix"/>),
    /// read-only. It is rebuilt whenever the analysis on screen changes.
    /// </summary>
    public sealed class ExclusionMatrixViewModel : BaseViewModel
    {
        public ObservableCollection<string> Antigens { get; } = new();
        public ObservableCollection<HeatMapRowView> Rows { get; } = new();

        private string _summary = EmptySummary;
        public string Summary
        {
            get => _summary;
            private set => SetField(ref _summary, value);
        }

        private const string EmptySummary = "No analysis shown. Run or load an analysis to see which cells ruled out, supported or conflicted with each antibody.";

        public string Legend => LegendText;

        public static string LegendText =>
            $"{ExclusionMatrix.RuledOutSymbol} green = used to rule out · {ExclusionMatrix.ConsistentSymbol} blue = consistent with a suspected antibody · " +
            $"{ExclusionMatrix.ConflictingSymbol} orange = conflicts with a suspect · {ExclusionMatrix.NotEvaluableSymbol} grey = not evaluable (not graded, antigen destroyed by treatment, prewarm, or not counted for dosage). " +
            "++ homozygous (darker), + heterozygous, +? partner antigen not typed, 0 antigen-negative. Hover a box for the reason. Evidence for review, not a diagnosis.";

        public void Clear()
        {
            Antigens.Clear();
            Rows.Clear();
            Summary = EmptySummary;
        }

        /// <param name="result">The analysis the matrix was built from: adds its Explain Analysis lines to each box's tooltip.</param>
        public void Show(ExclusionMatrixResult matrix, AnalysisResult? result = null)
        {
            Clear();
            foreach (var ag in matrix.Antigens) Antigens.Add(ag);
            foreach (var row in matrix.Rows) Rows.Add(new HeatMapRowView(row, result));
            Summary = matrix.Rows.Count == 0
                ? "The analysis used no graded cells."
                : $"{matrix.Rows.Count} cell(s) from {matrix.Rows.Select(r => r.RunId).Distinct().Count()} run(s); " +
                  (matrix.Suspects.Count == 0 ? "no suspected antibodies." : "suspected: " + string.Join(", ", matrix.Suspects) + ".");
        }
    }
}
