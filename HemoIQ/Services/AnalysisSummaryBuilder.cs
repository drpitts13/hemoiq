using System.Linq;
using System.Text;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>Builds the plain-text analysis summary shown on the Analysis tab.</summary>
    public static class AnalysisSummaryBuilder
    {
        /// <summary>The Summary tab text: every finding of the analysis, in review order.</summary>
        public static string Build(AnalysisResult r)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"=== Analysis Results: {r.SpecimenId} ===");
            sb.AppendLine();
            if (!string.IsNullOrWhiteSpace(r.OperatorNote))
            {
                sb.AppendLine("OPERATOR (who ran this analysis, not a diagnosis):");
                sb.AppendLine("  " + r.OperatorNote);
                sb.AppendLine();
            }
            if (!string.IsNullOrWhiteSpace(r.RuleConfigurationNote))
            {
                sb.AppendLine("RULE CONFIGURATION (policy used, not a diagnosis):");
                sb.AppendLine("  " + r.RuleConfigurationNote);
                sb.AppendLine();
            }
            if (r.CandidateExplanations.Count > 0)
            {
                sb.AppendLine("EXPLAIN ANALYSIS (evidence only):");
                var first = r.CandidateExplanations.FirstOrDefault(e => e.Status.StartsWith("Suspected"))
                            ?? r.CandidateExplanations[0];
                sb.AppendLine($"  {first.Narrative}");
                if (r.CandidateExplanations.Count > 1)
                    sb.AppendLine($"  …and {r.CandidateExplanations.Count - 1} more candidate(s) on the Explain tab.");
                sb.AppendLine();
            }
            if (r.SpecialReactionNotes.Count > 0)
            {
                sb.AppendLine("SPECIAL REACTION GRADES:");
                foreach (var note in r.SpecialReactionNotes)
                    sb.AppendLine("  " + note);
                sb.AppendLine();
            }
            if (r.ReactionPatterns.Count > 0)
            {
                sb.AppendLine("REACTION PATTERNS (evidence only):");
                foreach (var pattern in r.ReactionPatterns)
                    sb.AppendLine("  " + pattern.Explanation);
                sb.AppendLine();
            }

            if (r.Acs.IsEligible)
            {
                sb.AppendLine("ACS: Eligible. Suggested result:");
                sb.AppendLine($"  {AntigenConstants.AcsResultText}");
                sb.AppendLine();
            }
            else if (r.Acs.IsEligibleWithException)
            {
                sb.AppendLine("ACS: Available with exception.");
                sb.AppendLine($"  {r.Acs.SuggestedCombinedResult}");
                if (!string.IsNullOrWhiteSpace(r.Acs.SuggestedComment))
                    sb.AppendLine($"  Comment: {r.Acs.SuggestedComment}");
                sb.AppendLine();
            }

            if (r.Suspected.Count > 0)
            {
                sb.AppendLine("SUSPECTED ANTIBODIES:");
                foreach (var (ab, prob) in r.Suspected.OrderByDescending(x => x.Value))
                {
                    r.SuspectedStatistics.TryGetValue(ab, out var stats);
                    var id = stats != null ? $"  {stats.IdentificationDetail}" : "";
                    sb.AppendLine($"  {ab}  ({prob * 100:F1}%){id}");
                }
                sb.AppendLine();
            }
            else if (IncludeNoSuspectedSummary(r))
            {
                sb.AppendLine("No antibodies suspected based on current data.");
                sb.AppendLine();
            }

            var met = r.RuleoutEvaluations.Where(e => e.MeetsCriteria).OrderBy(e => e.Antibody).ToList();
            var pending = r.RuleoutEvaluations.Where(e => !e.MeetsCriteria).OrderBy(e => e.Antibody).ToList();
            if (met.Count > 0)
            {
                sb.AppendLine($"RULED OUT ({met.Count} antibodies — configured criteria met):");
                foreach (var ev in met)
                    sb.AppendLine($"  {ev.Explanation}");
                sb.AppendLine();
            }
            else if (r.RuledOut.Count > 0)
            {
                sb.AppendLine($"RULED OUT ({r.RuledOut.Count} antibodies):");
                foreach (var (ab, cnt) in r.RuledOut.OrderBy(x => x.Key))
                    sb.AppendLine($"  {ab}  (x{cnt})");
                sb.AppendLine();
            }

            if (pending.Count > 0)
            {
                sb.AppendLine("RULE-OUT IN PROGRESS:");
                foreach (var ev in pending)
                    sb.AppendLine($"  {ev.Explanation}");
                sb.AppendLine();
            }

            if (r.PatientTypingConsiderations.Count > 0)
            {
                sb.AppendLine(PatientTypingHeader(r));
                if (!string.IsNullOrEmpty(r.TransfusionContextNote))
                    sb.AppendLine($"  [Transfusion] {r.TransfusionContextNote}");
                foreach (var c in r.PatientTypingConsiderations)
                    sb.AppendLine($"  [{c.Kind}] {c.Explanation}");
                sb.AppendLine();
            }

            if (r.SelectedCellRecommendations.Count > 0)
            {
                sb.AppendLine("SELECTED CELLS (analytical recommendations, not a diagnosis):");
                foreach (var rec in r.SelectedCellRecommendations)
                    sb.AppendLine($"  {rec.Explanation}");
                sb.AppendLine();
            }

            if (r.UntypeableSpecificities.Count > 0)
            {
                sb.AppendLine("SPECIFICITIES THE CURRENT PANELS CANNOT TYPE:");
                foreach (var u in r.UntypeableSpecificities)
                    sb.AppendLine("  " + u.Explanation);
                sb.AppendLine();
            }
            else if (r.UntypedClinicallySignificant.Count > 0)
            {
                sb.AppendLine("ANTIGENS NOT TESTED ON THESE PANELS:");
                sb.AppendLine("  " + string.Join(", ", r.UntypedClinicallySignificant));
                sb.AppendLine("  Antibodies to these antigens cannot be interpreted from the current typing.");
                sb.AppendLine();
            }

            if (r.DosageEffects.Count > 0)
            {
                sb.AppendLine("DOSAGE EFFECTS DETECTED:");
                foreach (var de in r.DosageEffects)
                    sb.AppendLine($"  {de.Antibody}: homo avg {de.AvgHomozygous:F2}, het avg {de.AvgHeterozygous:F2} [{de.Severity}]");
                sb.AppendLine();
            }

            if (r.GatedRuleouts.Count > 0)
            {
                sb.AppendLine($"GATED RULE-OUTS ({r.GatedRuleouts.Count}):");
                foreach (var g in r.GatedRuleouts)
                    sb.AppendLine($"  ⚠ {g.Antibody} — {g.Reason}");
                sb.AppendLine();
            }

            if (r.TreatmentInferences.Count > 0)
            {
                sb.AppendLine("TREATMENT INFERENCES:");
                foreach (var inf in r.TreatmentInferences)
                    sb.AppendLine($"  • {inf.Observation}");
                sb.AppendLine();
            }

            if (r.AbsorptionConclusions.Count > 0)
            {
                sb.AppendLine("ABSORPTION COMPARISON (evidence only, not a diagnosis):");
                foreach (var abs in r.AbsorptionConclusions)
                {
                    if (!string.IsNullOrWhiteSpace(abs.Explanation))
                        sb.AppendLine("  " + abs.Explanation);
                    else
                    {
                        sb.AppendLine($"  {abs.AbsorptionLabel}:");
                        if (abs.AbsorbedOut.Count > 0)
                            sb.AppendLine($"    Absorbed out: {string.Join(", ", abs.AbsorbedOut)}");
                        if (abs.Surviving.Count > 0)
                            sb.AppendLine($"    Surviving: {string.Join(", ", abs.Surviving)}");
                    }
                }
                sb.AppendLine();
            }

            if (r.AdsorptionScoreExclusions.Count > 0)
            {
                sb.AppendLine("ORDINARY SCORES EXCLUDED THESE REACTIONS (not a diagnosis):");
                foreach (var exclusion in r.AdsorptionScoreExclusions)
                    sb.AppendLine("  " + exclusion);
                sb.AppendLine();
            }

            if (r.Suggestions.Count > 0)
            {
                sb.AppendLine("SUGGESTIONS:");
                foreach (var s in r.Suggestions)
                    sb.AppendLine($"  • {s}");
            }

            return sb.ToString();
        }

        /// <summary>
        /// A warm-auto or other panreactive pattern is evidence. Summary does
        /// not add "no antibodies suspected" on top of that pattern.
        /// </summary>
        public static bool IncludeNoSuspectedSummary(AnalysisResult result) =>
            (result.Suspected == null || result.Suspected.Count == 0)
            && SpecimenPatternEvidence.PatternLines(result).Count == 0;

        private static string PatientTypingHeader(AnalysisResult r)
        {
            var hasPredicted = r.PatientTypingConsiderations
                .Any(c => c.Kind == PatientTypingKind.Predicted);
            if (r.PatientPhenotypeUnreliable && hasPredicted)
                return "PATIENT TYPING (serology uninterpretable after transfusion; genotype remains reviewable evidence, not a diagnosis):";
            if (r.PatientPhenotypeUnreliable)
                return "PATIENT TYPING (cannot interpret — recent transfusion or configured limitation):";
            return "PATIENT TYPING (evidence only, not a diagnosis):";
        }
    }
}
