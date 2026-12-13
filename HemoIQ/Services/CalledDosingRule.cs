using System;
using System.Collections.Generic;
using System.Linq;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>
    /// Lab policy for a called dosing antibody. When an antibody that can show dosage (Rh C, c, E, e; Kidd; Duffy;
    /// MNS) is called on a specimen, a nonreactive cell that carries its antigen, such as an M+N+ cell with anti-M,
    /// may be negative only because the antigen is weakly expressed. Many blood banks therefore do not let that cell
    /// rule out other antibodies. Preferences decides whether it may (<see cref="LabSettings.CalledDosingCellsRuleOutOthers"/>).
    /// </summary>
    public static class CalledDosingRule
    {
        public static bool IsDosingAntigen(string antigen) => AntigenConstants.DosageAntigens.Contains(antigen);

        /// <summary>
        /// Antigens of the called dosing antibodies: suspects that meet the identification rule (for example 3 + 3)
        /// and target a dosing antigen. Empty when the lab allows these cells to rule out others.
        /// </summary>
        public static List<string> CalledAntigens(IReadOnlyDictionary<string, SuspectedStatistics> stats, LabSettings settings)
        {
            if (settings.CalledDosingCellsRuleOutOthers) return new List<string>();
            return stats
                .Where(s => s.Value.MeetsIdentificationRule)
                .Select(s => AntigenOf(s.Key))
                .Where(ag => ag != null && IsDosingAntigen(ag))
                .Select(ag => ag!)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(ag => ag, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>
        /// The called dosing antigen that withholds this nonreactive cell from ruling out anti-<paramref name="ruleOutAntigen"/>,
        /// or null when the cell may count. The cell must carry the called antigen as typed on its run, the run's
        /// cell treatment must not destroy it, and the run's serum must not have the called antibody adsorbed out;
        /// in those cases the negative reaction is explained without dosage. A cell is never withheld from ruling out
        /// the called antibody itself; that stays with the heterozygous-cell rule on the Rules tab.
        /// </summary>
        public static string? WithheldBy(RunContext ctx, PanelCell cell, string ruleOutAntigen,
            IReadOnlyCollection<string> calledAntigens)
        {
            foreach (var called in calledAntigens)
            {
                if (string.Equals(called, ruleOutAntigen, StringComparison.Ordinal)) continue;
                if (!ctx.TypesAntigen(called) || cell.GetAntigen(called) != "+") continue;
                if (ctx.GetAntigenEffect(called) == AntigenEffect.Destroyed) continue;
                if (AntibodyAnalyzer.SerumRemovesAntibody(ctx, $"anti-{called}")) continue;
                return called;
            }
            return null;
        }

        public static string Reason(string ruleOutAntigen, string calledAntigen, IEnumerable<string> cells) =>
            $"Nonreactive {calledAntigen}+ cell(s) {string.Join(", ", cells)} are not used to rule out anti-{ruleOutAntigen}: " +
            $"anti-{calledAntigen} is called and can show dosage, so a negative reaction may reflect weak " +
            $"(heterozygous) {calledAntigen} expression rather than the absence of anti-{ruleOutAntigen}. " +
            "Lab setting in Preferences: cells carrying a called dosing antibody's antigen do not rule out other antibodies.";

        private static string? AntigenOf(string antibody) =>
            antibody.StartsWith("anti-", StringComparison.Ordinal) ? antibody[5..] : null;
    }
}
