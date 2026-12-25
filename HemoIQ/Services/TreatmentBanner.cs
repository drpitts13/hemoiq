using System.Collections.Generic;
using System.Linq;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>What the Reactions treatment banner says for a run, and which headers it greys out.</summary>
    public sealed record TreatmentBannerInfo(
        string Text,
        HashSet<string> DestroyedAntigens,
        HashSet<string> NonInterpretablePhases);

    public static class TreatmentBanner
    {
        /// <summary>
        /// Empty for no run or an untreated run. Otherwise the run label, the antigens its cell treatment
        /// destroys (of <paramref name="antigens"/>), and the phases its serum treatment makes non-interpretable.
        /// </summary>
        public static TreatmentBannerInfo For(PanelRun? run, IEnumerable<string> antigens)
        {
            if (run == null || run.IsUntreated)
                return new TreatmentBannerInfo(string.Empty, new HashSet<string>(), new HashSet<string>());

            var parts = new List<string> { run.DisplayLabel };

            var destroyed = antigens
                .Where(ag => AntigenTreatmentEffects.IsAntigenDestroyedOnCell(run.CellTreatment, ag))
                .ToList();
            if (destroyed.Count > 0)
                parts.Add($"Destroyed antigens: {string.Join(", ", destroyed)}");

            var suppressedPhases = AntigenTreatmentEffects.GetNonInterpretablePhases(run.SerumTreatment).ToList();
            if (suppressedPhases.Count > 0)
                parts.Add($"Non-interpretable phases: {string.Join(", ", suppressedPhases)}");

            return new TreatmentBannerInfo(
                string.Join("  |  ", parts),
                new HashSet<string>(destroyed),
                new HashSet<string>(suppressedPhases));
        }
    }
}
