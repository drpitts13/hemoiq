using System;
using System.Collections.Generic;
using System.Linq;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>
    /// Phenotype-based adsorption model (round 3 #27). An allogeneic adsorption removes the antibodies whose
    /// antigens are on the adsorbing cells and leaves the others. The adsorbing cells' phenotype is recorded on
    /// the run (<see cref="PanelRun.AdsorbingPhenotype"/>) in the usual notation ("R1R1 K- Jk(a-)"):
    /// <list type="bullet">
    /// <item>antigens typed + on the adsorbing cells: their antibodies count as removed;</item>
    /// <item>antigens typed −: their antibodies are expected to remain in the aliquot;</item>
    /// <item>antigens not typed: unknown, neither removed nor expected.</item>
    /// </list>
    /// The fixed R1R1, R2R2 and rr runs keep their fixed lists (existing data) and add whatever the recorded
    /// phenotype says; a phenotyped alloadsorption (<see cref="SerumTreatment.AlloAdsorption"/>) uses the
    /// phenotype alone. Autoadsorption removes the autoantibody, nothing specific.
    /// </summary>
    public static class AdsorptionModel
    {
        /// <summary>The Rh profile behind each fixed adsorption, in the phenotype notation.</summary>
        private static string FixedProfile(SerumTreatment serum) => serum switch
        {
            SerumTreatment.AlloAdsorptionR1R1 => "R1R1",
            SerumTreatment.AlloAdsorptionR2R2 => "R2R2",
            SerumTreatment.AlloAdsorptionRr => "rr",
            _ => string.Empty,
        };

        /// <summary>True for an allogeneic adsorption (fixed or phenotyped).</summary>
        public static bool IsAlloAdsorption(SerumTreatment serum) =>
            serum is SerumTreatment.AlloAdsorptionR1R1 or SerumTreatment.AlloAdsorptionR2R2
                or SerumTreatment.AlloAdsorptionRr or SerumTreatment.AlloAdsorption;

        /// <summary>
        /// The adsorbing cells' antigens: + or − per typed antigen, from the fixed profile and the recorded
        /// phenotype (the recorded phenotype wins where both type an antigen). Empty for a run that is not an
        /// allogeneic adsorption.
        /// </summary>
        public static IReadOnlyDictionary<string, string> AdsorbingAntigens(PanelRun run)
        {
            var typed = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!IsAlloAdsorption(run.SerumTreatment)) return typed;
            foreach (var (ag, v) in PatientTypingParser.Parse(FixedProfile(run.SerumTreatment), null, null).Antigens)
                typed[ag] = v;
            foreach (var (ag, v) in PatientTypingParser.Parse(run.AdsorbingPhenotype, null, null).Antigens)
                typed[ag] = v;
            return typed;
        }

        /// <summary>
        /// Antibodies the run's serum treatment is expected to have removed: the fixed list for R1R1, R2R2 and rr,
        /// plus (or, for a phenotyped alloadsorption, only) the antibodies to antigens typed + on the adsorbing cells.
        /// </summary>
        public static IReadOnlyList<string> RemovedAntibodies(PanelRun run)
        {
            var fixedList = AntigenTreatmentEffects.GetAbsorbedAntibodies(run.SerumTreatment);
            if (!IsAlloAdsorption(run.SerumTreatment) || string.IsNullOrWhiteSpace(run.AdsorbingPhenotype)) return fixedList;
            var removed = new List<string>(fixedList);
            foreach (var (ag, v) in AdsorbingAntigens(run))
            {
                if (v != "+") continue;
                var antibody = "anti-" + ag;
                if (!removed.Any(a => RuleoutPolicy.SameAntibody(a, antibody))) removed.Add(antibody);
            }
            // A recorded phenotype that types a fixed-list antigen negative (an R1R1-like cell that is in fact e−) wins.
            removed.RemoveAll(a => AdsorbingAntigens(run).TryGetValue(a[5..], out var v) && v == "-");
            return removed;
        }

        /// <summary>Antibodies to the given antigens that the adsorbing cells lack (typed −): expected to remain.</summary>
        public static List<string> ExpectedToRemain(PanelRun run, IEnumerable<string> antigens)
        {
            var typed = AdsorbingAntigens(run);
            return antigens.Where(ag => typed.TryGetValue(ag, out var v) && v == "-")
                .Select(ag => "anti-" + ag).ToList();
        }
    }
}
