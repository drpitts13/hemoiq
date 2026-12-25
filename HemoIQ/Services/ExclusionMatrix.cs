using System;
using System.Collections.Generic;
using System.Linq;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>What one antigen box of the exclusion heat map shows about the analysis.</summary>
    public enum MatrixRole
    {
        /// <summary>Typed, but not used for or against any candidate.</summary>
        None,
        /// <summary>This antigen-positive nonreactive cell was counted to rule the antibody out.</summary>
        RuledOut,
        /// <summary>Fits a suspected antibody: antigen-positive and reactive, or antigen-negative and nonreactive.</summary>
        Consistent,
        /// <summary>Against a suspected antibody: positive for it but nonreactive, or reactive while negative for every suspect.</summary>
        Conflicting,
        /// <summary>Cannot be read for this antigen: not graded, antigen destroyed by the treatment, prewarm, or left out for dosage.</summary>
        NotEvaluable,
    }

    public enum MatrixZygosity { None, Homozygous, Heterozygous, Unknown }

    /// <summary>One antigen box: the typing, its role and why.</summary>
    public sealed record MatrixCell(string Antigen, string Typing, MatrixZygosity Zygosity, MatrixRole Role, string Symbol, string Why)
    {
        /// <summary>Typing and role symbol, e.g. "++ ✕" or "0 ✓": readable without colour.</summary>
        public string Text => Symbol.Length == 0 ? Typing : $"{Typing} {Symbol}";
    }

    /// <summary>One row: a panel cell in one run, its strongest reaction, and a box per antigen.</summary>
    public sealed record MatrixRow(int RunId, string RunLabel, string PanelName, string CellNumber,
        string Reactivity, MatrixRole ReactivityRole, string ReactivityWhy, IReadOnlyList<MatrixCell> Cells);

    public sealed record ExclusionMatrixResult(IReadOnlyList<string> Antigens, IReadOnlyList<MatrixRow> Rows, IReadOnlyList<string> Suspects);

    /// <summary>One run the analysis used: its cells' typing and the reactions recorded on it.</summary>
    public sealed record MatrixRunInput(PanelRun Run, string PanelName, IReadOnlyList<PanelCell> Cells,
        IReadOnlyDictionary<string, Reaction> Reactions);

    /// <summary>
    /// Builds the Analysis tab's exclusion heat map (cells × antigens) from an existing
    /// <see cref="AnalysisResult"/> and the typing and grades of the runs it used. Nothing is re-analyzed:
    /// rule-out cells come from <see cref="AnalysisResult.RuleoutEvaluations"/> (counted and left out for
    /// dosage), suspects from <see cref="AnalysisResult.Suspected"/>, and treatment effects from
    /// <see cref="RunContext"/>, the same rules the analysis applied. Display evidence, not a diagnosis.
    /// </summary>
    public static class ExclusionMatrix
    {
        public const string RuledOutSymbol = "✕";
        public const string ConsistentSymbol = "✓";
        public const string ConflictingSymbol = "!";
        public const string NotEvaluableSymbol = "–";

        public static string SymbolFor(MatrixRole role) => role switch
        {
            MatrixRole.RuledOut => RuledOutSymbol,
            MatrixRole.Consistent => ConsistentSymbol,
            MatrixRole.Conflicting => ConflictingSymbol,
            MatrixRole.NotEvaluable => NotEvaluableSymbol,
            _ => "",
        };

        public static ExclusionMatrixResult Build(AnalysisResult result, IEnumerable<MatrixRunInput> runs, IReadOnlyList<string> antigenOrder)
        {
            var suspects = result.Suspected.Keys
                .Where(ab => !result.RuledOut.Keys.Any(r => RuleoutPolicy.SameAntibody(r, ab)))
                .OrderByDescending(ab => result.Suspected[ab])
                .ToList();
            var suspectAntigens = suspects.Select(AntigenOf).Distinct(StringComparer.Ordinal).ToList();

            var counted = new Dictionary<(int, string, string), RuleoutEvaluation>();
            var dosage = new Dictionary<(int, string, string), RuleoutEvaluation>();
            foreach (var e in result.RuleoutEvaluations)
            {
                foreach (var d in e.Cells) counted.TryAdd((d.RunId, d.CellNumber, d.Antigen.Length > 0 ? d.Antigen : e.Antigen), e);
                foreach (var d in e.DosageExcludedCells) dosage.TryAdd((d.RunId, d.CellNumber, d.Antigen.Length > 0 ? d.Antigen : e.Antigen), e);
            }

            var runList = runs.ToList();
            var antigens = antigenOrder
                .Where(ag => runList.Any(r => r.Cells.Any(c => c.HasTypedAntigen(ag))))
                .ToList();

            var rows = new List<MatrixRow>();
            foreach (var input in runList)
            {
                var ctx = new RunContext(input.Run);
                var runLabel = input.Run.DisplayLabel;
                foreach (var cell in input.Cells.Where(c => !string.Equals(c.CellNumber, "AC", StringComparison.OrdinalIgnoreCase)))
                {
                    input.Reactions.TryGetValue(cell.CellNumber, out var rxn);
                    var state = StateOf(ctx, rxn);
                    var (reactivity, reactivityRole, reactivityWhy) = Reactivity(ctx, rxn, state, cell, suspects);
                    var boxes = antigens
                        .Select(ag => Box(ctx, input.Run.RunId, cell, ag, state, suspects, suspectAntigens, counted, dosage, reactivityRole))
                        .ToList();
                    rows.Add(new MatrixRow(input.Run.RunId, runLabel, input.PanelName, cell.CellNumber,
                        reactivity, reactivityRole, reactivityWhy, boxes));
                }
            }
            return new ExclusionMatrixResult(antigens, rows, suspects);
        }

        private enum CellState { Untested, Reactive, Nonreactive }

        private static CellState StateOf(RunContext ctx, Reaction? rxn)
        {
            if (rxn == null) return CellState.Untested;
            if (ctx.IsPositive(rxn)) return CellState.Reactive;
            if (ctx.IsNegative(rxn)) return CellState.Nonreactive;
            return CellState.Untested;
        }

        private static (string Text, MatrixRole Role, string Why) Reactivity(RunContext ctx, Reaction? rxn, CellState state,
            PanelCell cell, IReadOnlyList<string> suspects)
        {
            switch (state)
            {
                case CellState.Untested:
                    return ("NT", MatrixRole.NotEvaluable, "Not graded in this run (or AHG not read), so it neither rules out nor supports a candidate.");
                case CellState.Nonreactive:
                    return ("0", MatrixRole.None, "Nonreactive in every interpretable phase.");
                default:
                    var (phase, value) = ctx.GetStrongestPhase(rxn!);
                    var text = phase.Length == 0 ? value : $"{value} {(phase == "C37" ? "37°C" : phase)}";
                    if (suspects.Count > 0 && suspects.All(s => !ctx.IsAntigenPresent(cell, AntigenOf(s))))
                        return (text + " " + ConflictingSymbol, MatrixRole.Conflicting,
                            $"Reactive but negative for every suspected antibody ({string.Join(", ", suspects)}): this reaction is not explained by them.");
                    return (text, MatrixRole.None, suspects.Count == 0
                        ? "Reactive."
                        : "Reactive; explained by a suspected antibody whose antigen the cell carries.");
            }
        }

        private static MatrixCell Box(RunContext ctx, int runId, PanelCell cell, string ag, CellState state,
            IReadOnlyList<string> suspects, IReadOnlyList<string> suspectAntigens,
            Dictionary<(int, string, string), RuleoutEvaluation> counted,
            Dictionary<(int, string, string), RuleoutEvaluation> dosage, MatrixRole rowRole)
        {
            if (!cell.HasTypedAntigen(ag))
                return new MatrixCell(ag, "", MatrixZygosity.None, MatrixRole.None, "", $"Cell {cell.CellNumber} is not typed for {ag}.");

            var positive = cell.IsAntigenPositive(ag);
            var zygosity = !positive ? MatrixZygosity.None
                : cell.IsHomozygousFor(ag) ? MatrixZygosity.Homozygous
                : AntigenConstants.AntitheticalPairs.TryGetValue(ag, out var partner) && cell.HasTypedAntigen(partner) && cell.GetAntigen(partner) == "+"
                    ? MatrixZygosity.Heterozygous
                    : MatrixZygosity.Unknown;
            var typing = !positive ? "0" : zygosity switch
            {
                MatrixZygosity.Homozygous => "++",
                MatrixZygosity.Unknown when AntigenConstants.AntitheticalPairs.ContainsKey(ag) => "+?",
                _ => "+",
            };
            var dose = zygosity switch
            {
                MatrixZygosity.Homozygous => " (homozygous)",
                MatrixZygosity.Heterozygous => " (heterozygous)",
                MatrixZygosity.Unknown when AntigenConstants.AntitheticalPairs.ContainsKey(ag) => " (zygosity unknown: partner not typed)",
                _ => "",
            };
            var antibody = "anti-" + ag;
            var isSuspect = suspectAntigens.Contains(ag, StringComparer.Ordinal);
            MatrixCell Make(MatrixRole role, string why) => new(ag, typing, zygosity, role, SymbolFor(role), why);

            if (state == CellState.Untested)
                return Make(MatrixRole.NotEvaluable, $"Cell {cell.CellNumber} has no readable grade in this run.");
            if (positive && ctx.GetAntigenEffect(ag) == AntigenEffect.Destroyed)
                return Make(MatrixRole.NotEvaluable, $"{ag} is destroyed by the {AntigenTreatmentEffects.GetDisplayName(ctx.Run.CellTreatment).ToLowerInvariant()} cells, so this cell says nothing about {antibody}.");
            if (counted.TryGetValue((runId, cell.CellNumber, ag), out var ruled))
                return Make(MatrixRole.RuledOut, $"{ag}+{dose}, nonreactive: counted toward ruling out {ruled.Antibody} ({ruled.ObservedCount} of {ruled.RequiredCount} needed).");
            if (dosage.TryGetValue((runId, cell.CellNumber, ag), out var held))
                return Make(MatrixRole.NotEvaluable, $"{ag}+{dose}, nonreactive, but not counted for {held.Antibody}: the rule-out needs homozygous cells.");
            if (positive && state == CellState.Nonreactive && ctx.PrewarmRemoves(antibody))
                return Make(MatrixRole.NotEvaluable, $"Prewarmed serum: a nonreactive {ag}+ cell does not rule out the cold-reacting {antibody}.");
            if (isSuspect)
            {
                var suspect = suspects.First(s => string.Equals(AntigenOf(s), ag, StringComparison.Ordinal));
                if (positive && state == CellState.Reactive)
                    return Make(MatrixRole.Consistent, $"{ag}+{dose} and reactive: consistent with suspected {suspect}.");
                if (!positive && state == CellState.Nonreactive)
                    return Make(MatrixRole.Consistent, $"{ag}-negative and nonreactive: consistent with suspected {suspect}.");
                if (positive && state == CellState.Nonreactive)
                    return Make(MatrixRole.Conflicting, $"{ag}+{dose} but nonreactive: conflicts with suspected {suspect}" +
                        (zygosity == MatrixZygosity.Heterozygous ? " (a weak antibody may show dosage)." : "."));
                if (rowRole == MatrixRole.Conflicting)
                    return Make(MatrixRole.Conflicting, $"Reactive but {ag}-negative, as for every suspect: {suspect} does not explain this reaction.");
                return Make(MatrixRole.None, $"{ag}-negative and reactive: another suspected antibody explains the reaction.");
            }
            if (positive && state == CellState.Nonreactive)
                return Make(MatrixRole.None, $"{ag}+{dose}, nonreactive; not counted toward a rule-out of {antibody} (for example the rule-out was already met on other cells or the antigen is not evaluated).");
            return Make(MatrixRole.None, positive ? $"{ag}+{dose}." : $"{ag}-negative.");
        }

        private static string AntigenOf(string antibody) =>
            antibody.StartsWith("anti-", StringComparison.OrdinalIgnoreCase) ? antibody[5..] : antibody;
    }
}
