using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services.Analysis;

namespace HemoIQ.Services
{
    /// <summary>
    /// Antibody identification engine.
    /// Operates across all panel runs for a specimen; each run's treatment context
    /// gates which antigens and phases contribute to rule-outs and probability scoring.
    /// The work is done by the stages of <see cref="AnalysisPipeline"/> (input assembly,
    /// rule-outs, scoring, second pass, identification rule, evidence, patient history,
    /// patterns, separation, recommendations, explanations, persistence); this class runs them
    /// in order on one <see cref="AnalysisContext"/>. Each result carries a per-stage trace.
    /// </summary>
    public class AntibodyAnalyzer
    {
        private readonly DatabaseService _db;

        public AntibodyAnalyzer(DatabaseService db) => _db = db;

        // ── Public entry point ────────────────────────────────────────────────

        /// <summary>
        /// Analyzes every run of the specimen. With <paramref name="updateDb"/> the rule-outs,
        /// suspected antibodies and analysis snapshot are stored (refused for a locked specimen).
        /// </summary>
        public AnalysisResult AnalyzeSpecimen(string specimenId, bool updateDb = true) =>
            AnalyzeSpecimen(specimenId, updateDb, null);

        /// <summary>
        /// Analyzes with the given lab settings instead of the workstation's current ones (the run
        /// still takes its own copy). An operation that analyzes many specimens, such as the study or
        /// a report, passes one copy so that every analysis in it uses the same values.
        /// The specimen's per-analysis identification rule override (round 3 #31), when it has one, is
        /// applied to a copy of those settings here, before any stage runs: only N and the method change,
        /// the lab-wide settings are never touched, and the result records the rule used and why.
        /// </summary>
        public AnalysisResult AnalyzeSpecimen(string specimenId, bool updateDb, LabSettings? settings)
        {
            var lab = (settings ?? AppSettings.Current).Clone();
            var ruleOverride = _db.GetIdentificationRuleOverride(specimenId);
            var used = IdentificationRuleOverrides.Apply(lab, ruleOverride);
            return AnalysisPipeline.Run(new AnalysisContext(specimenId, _db, updateDb, used)
            {
                RuleOverride = ruleOverride,
                LabIdentificationRule = ruleOverride == null ? null : IdentificationRuleOverrides.RuleText(lab),
            });
        }

        /// <summary>
        /// Evaluates the suggested multiple-antibody separation criterion for the antibodies in a
        /// final identification text (anti-E; anti-K). Empty when fewer than two known antibodies
        /// are listed, the check is off, or there are no reactions.
        /// </summary>
        public List<SeparationEvaluation> EvaluateFinalCall(string specimenId, string? finalText, LabSettings? settings = null)
        {
            var reactions = _db.GetAllSpecimenReactions(specimenId);
            if (reactions.Count == 0) return new List<SeparationEvaluation>();
            var context = new AnalysisContext(specimenId, _db, settings: settings)
            {
                Reactions = reactions,
                Runs = _db.GetAllSpecimenRuns(specimenId),
            };
            context.Contexts = InputAssemblyStage.BuildContexts(context, context.Runs);
            context.ByRun = InputAssemblyStage.GroupByRun(reactions);
            AdsorptionPairingStage.Mark(context.ByRun, context.Contexts,
                context.PanreactiveUntreatedRunIds, context.ScoreExclusions);
            var cellsByPanel = context.CellListsByPanel();
            context.Rules = _db.GetAllRules();
            return SeparationStage.Evaluate(context, FinalAntibodyParser.Split(finalText), cellsByPanel);
        }

        public static string ComputeInputFingerprint(IEnumerable<Reaction> reactions, IEnumerable<PanelRun> runs)
        {
            var sb = new StringBuilder();
            foreach (var run in runs.OrderBy(r => r.RunId))
            {
                sb.Append(run.RunId).Append('|')
                    .Append(run.CellTreatment).Append('|')
                    .Append(run.SerumTreatment);
                // Round 3 #27: added only when recorded, so the fingerprint of every earlier run is unchanged.
                if (!string.IsNullOrEmpty(run.AdsorbingPhenotype) || !string.IsNullOrEmpty(run.AdsorptionCompleteness))
                    sb.Append('|').Append(run.AdsorbingPhenotype).Append('|').Append(run.AdsorptionCompleteness);
                sb.Append(';');
            }
            foreach (var rx in reactions.OrderBy(r => r.RunId).ThenBy(r => r.CellNumber, StringComparer.Ordinal))
            {
                sb.Append(rx.RunId).Append('|').Append(rx.CellNumber).Append('|')
                    .Append(rx.IS).Append('|').Append(rx.C37).Append('|')
                    .Append(rx.AHG).Append('|').Append(rx.CC).Append(';');
            }

            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
        }

        /// <summary>ACS eligibility from rule-out counts and combined scores, with the current settings.</summary>
        public static AcsEvaluation EvaluateAcs(
            Dictionary<string, int> ruledOut,
            Dictionary<string, double> allCombinedScores) =>
            AcsEvaluationStage.Evaluate(ruledOut, allCombinedScores, AppSettings.Current.Clone());
    }
}
