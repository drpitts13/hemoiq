using System;
using System.Collections.Generic;
using System.Linq;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    /// <summary>Turns an <see cref="AnalysisResult"/> into the display rows of the Analysis tab grids.</summary>
    public static class AnalysisRowMapper
    {
        /// <summary>Suspected antibodies, most probable first, with their identification-rule and separation columns.</summary>
        public static List<SuspectedRow> SuspectedRows(AnalysisResult result)
        {
            var rows = new List<SuspectedRow>();
            foreach (var (ab, prob) in result.Suspected.OrderByDescending(x => x.Value))
            {
                result.SuspectedStatistics.TryGetValue(ab, out var stats);
                var sep = result.SeparationEvaluations.FirstOrDefault(e => e.Antibody == ab);
                result.Likelihoods.TryGetValue(ab, out var lr);
                var evidence = result.EvidenceLikelihoods != null && result.EvidenceLikelihoods.TryGetValue(ab, out var ev) ? ev : null;
                var reconsidered = result.ReconsideredRuleoutFor(ab);
                rows.Add(new SuspectedRow
                {
                    Antibody = ab,
                    Score = $"{prob * 100:F1}%",
                    FisherPValue = stats != null ? $"{stats.FisherPValue:F4}" : "-",
                    PatternScore = stats != null ? $"{stats.PatternScore:F3}" : "-",
                    AgPositiveReactive = stats != null
                        ? $"{stats.PositiveAgPositiveCount} / {stats.IdentificationRequired}" : "-",
                    AgNegativeNonreactive = stats != null
                        ? $"{stats.NegativeAgNegativeCount} / {stats.IdentificationRequired}" : "-",
                    IdentificationRule = stats?.IdentificationStatus ?? "-",
                    MeetsIdentificationRule = stats?.MeetsIdentificationRule ?? false,
                    Separation = sep?.Display ?? "-",
                    SeparationShort = sep != null && !sep.MeetsCriterion,
                    LikelihoodRatio = lr?.LikelihoodRatioDisplay ?? "-",
                    Posterior = lr?.PosteriorDisplay ?? "-",
                    LikelihoodDetail = lr?.Summary ?? "Not computed.",
                    RuleStatus = stats != null ? Services.Analysis.LikelihoodScoringStage.CheckRule(stats).Status : "-",
                    Tier = reconsidered != null ? "Ruled out; evidence suggests false-negative rule-out" : stats?.TierDisplay ?? "-",
                    TierReason = reconsidered != null ? reconsidered.Reason
                        : stats == null ? string.Empty
                        : string.Join(" ", new[] { stats.TierReason, stats.RankNote }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct()),
                    EvidenceRatio = evidence?.LikelihoodRatioDisplay ?? "-",
                    EvidenceDetail = evidence == null ? "Not computed." : EvidenceText(evidence),
                    Reconsidered = reconsidered != null,
                    Why = WhyTooltip.ForAntibody(result, ab) ?? "",
                });
            }
            return rows;
        }

        /// <summary>
        /// Rule-out rows: the configured evaluations (met first) when present, otherwise the plain counts
        /// against the ACS rule-out count.
        /// </summary>
        public static List<RuleoutRow> RuleoutRows(AnalysisResult result, int defaultRequired)
        {
            var rows = RuleoutRowsWithoutWhy(result, defaultRequired);
            foreach (var row in rows) row.Why = WhyTooltip.ForAntibody(result, row.Antibody) ?? "";
            return rows;
        }

        /// <summary>The grade-aware likelihood in one sentence (round 3 #19), for the grid tooltip and the report.</summary>
        public static string EvidenceText(CandidateLikelihood l) =>
            FormattableString.Invariant(
                $"Preponderance of evidence (grade-aware likelihood): {l.LikelihoodRatioDisplay}:1 for {l.Antibody} on {l.DonorCells} donor cell(s) ") +
            FormattableString.Invariant(
                $"({l.Counts.AgPositiveReactive + l.Counts.HeterozygousReactive:0.#} Ag+ reactive, {l.Counts.AgPositiveNonreactive + l.Counts.HeterozygousNonreactive:0.#} Ag+ nonreactive, ") +
            FormattableString.Invariant(
                $"{l.Counts.AgNegativeReactive:0.#} Ag- reactive, {l.Counts.AgNegativeNonreactive:0.#} Ag- nonreactive; {l.ErrorModel}") +
            (l.DosageRateFromPanel ? "; heterozygous rate from this panel's dosage evidence" : "") +
            (l.EnzymeEnhancedCells > 0 ? $"; {l.EnzymeEnhancedCells} cell(s) reactive only after enzyme treatment" : "") +
            $"; posterior {l.PosteriorDisplay}). Evidence for review, not a diagnosis.";

        private static List<RuleoutRow> RuleoutRowsWithoutWhy(AnalysisResult result, int defaultRequired)
        {
            if (result.RuleoutEvaluations.Count > 0)
                return result.RuleoutEvaluations
                    .OrderByDescending(e => e.MeetsCriteria)
                    .ThenBy(e => e.Antibody)
                    .Select(e => WithReconsideration(RuleoutRow.From(e), result))
                    .ToList();
            var required = result.Acs.RequiredRuleoutCount > 0 ? result.Acs.RequiredRuleoutCount : defaultRequired;
            return result.RuledOut.OrderBy(x => x.Key)
                .Select(x => RuleoutRow.From(x.Key, x.Value, required))
                .ToList();
        }

        /// <summary>Marks a rule-out the evidence questions (round 3 #1): status, and the reason before the criterion.</summary>
        private static RuleoutRow WithReconsideration(RuleoutRow row, AnalysisResult result)
        {
            var r = result.ReconsideredRuleoutFor(row.Antibody);
            if (r == null) return row;
            row.Reconsidered = true;
            row.Status = RuleoutRow.ReconsideredStatus;
            row.Explanation = r.Reason + " " + row.Explanation;
            return row;
        }

        public static List<PatternRow> PatternRows(AnalysisResult result) =>
            result.PatternMatches.Take(20).Select(pm => new PatternRow
            {
                Antibody = pm.Antibody,
                Matches = pm.Matches,
                Mismatches = pm.Mismatches,
                Confidence = $"{pm.Confidence * 100:F1}%"
            }).ToList();

        public static List<CombinationRow> CombinationRows(AnalysisResult result) =>
            result.Combinations.Select(c => new CombinationRow
            {
                Antibodies = string.Join(" + ", c.Antibodies),
                IndividualScores = string.Join(" / ", c.Probabilities.Select(p => $"{p * 100:F1}%")),
                CombinationScore = $"{c.CombinationScore * 100:F1}%",
                BothSupport = c.BothSupport,
                Ab1Only = c.Ab1Only,
                Ab2Only = c.Ab2Only,
                Neither = c.Neither,
                SeparationNote = c.SeparationNote ?? string.Empty,
            }).ToList();

        public static List<GatedRuleoutRow> GatedRuleoutRows(AnalysisResult result) =>
            result.GatedRuleouts.Select(g => new GatedRuleoutRow
            {
                Antibody = g.Antibody,
                TreatmentLabel = g.CellTreatmentLabel,
                Reason = g.Reason,
            }).ToList();

        public static List<TreatmentInferenceRow> TreatmentInferenceRows(AnalysisResult result) =>
            result.TreatmentInferences.Select(inf => new TreatmentInferenceRow
            {
                RunLabel = inf.RunLabel,
                Antibody = inf.Antibody,
                Observation = inf.Observation,
            }).ToList();

        /// <summary>Matched cell pairs of every cross-panel treatment comparison.</summary>
        public static List<CrossPanelPairRow> CrossPanelPairRows(AnalysisResult result) =>
            result.CrossPanelTreatmentComparisons.SelectMany(c => c.Pairs.Select(p => new CrossPanelPairRow
            {
                Comparison = $"{c.TreatedLabel} vs {c.UntreatedLabel}",
                UntreatedCell = $"{c.UntreatedPanelName} {p.UntreatedCell}",
                TreatedCell = $"{c.TreatedPanelName} {p.TreatedCell}",
                MatchQuality = p.MatchQuality,
                Disagreeing = p.DisagreeingAntigens.Count == 0 ? "none" : string.Join(", ", p.DisagreeingAntigens),
                Change = p.Change,
            })).ToList();

        /// <summary>Each cross-panel summary followed by its per-antigen effects.</summary>
        public static string CrossPanelText(AnalysisResult result) =>
            string.Join(Environment.NewLine, result.CrossPanelTreatmentComparisons.SelectMany(c =>
                new[] { c.Summary }.Concat(c.AntigenEffects.Select(e => "  " + e.Explanation))));

        /// <summary>The treatment-comparison note: one reaction-pattern explanation per line.</summary>
        public static string TreatmentComparisonText(AnalysisResult result) =>
            result.ReactionPatterns.Count == 0
                ? ""
                : string.Join(Environment.NewLine, result.ReactionPatterns.Select(p => p.Explanation));

        public static string AdsorptionScoreExclusionText(AnalysisResult result) =>
            result.AdsorptionScoreExclusions.Count == 0
                ? ""
                : string.Join(Environment.NewLine, result.AdsorptionScoreExclusions);

        public static List<AbsorptionConclusionRow> AbsorptionConclusionRows(AnalysisResult result) =>
            result.AbsorptionConclusions.Select(abs => new AbsorptionConclusionRow
            {
                AbsorptionLabel = abs.AbsorptionLabel,
                Antibody = string.IsNullOrWhiteSpace(abs.Antibody) ? "—" : abs.Antibody,
                Finding = RuleoutRow.AbsorptionFinding(abs.Kind),
                SupportingCells = string.Join(", ", abs.SupportingCells),
                ConflictingCells = string.Join(", ", abs.ConflictingCells),
                EvidenceScore = abs.EvidenceScore.ToString("0.00"),
                Explanation = abs.Explanation,
                AbsorbedOut = string.Join(", ", abs.AbsorbedOut),
                Surviving = string.Join(", ", abs.Surviving),
            }).ToList();

        public static List<DosageRow> DosageRows(AnalysisResult result) =>
            result.DosageEffects.Select(de => new DosageRow
            {
                Antibody = de.Antibody,
                Antigen = de.Antigen,
                AvgHomozygous = de.AvgHomozygous.ToString("F2"),
                AvgHeterozygous = de.AvgHeterozygous.ToString("F2"),
                HomozygousCount = de.HomozygousCount,
                HeterozygousCount = de.HeterozygousCount,
                Severity = de.Severity,
            }).ToList();

        public static List<SelectedCellRow> SelectedCellRows(AnalysisResult result) =>
            result.SelectedCellRecommendations.Select(rec => new SelectedCellRow
            {
                PanelName = rec.PanelName,
                LotNumber = rec.LotNumber ?? "",
                CellNumber = rec.CellNumber,
                Profile = rec.AntigenProfile,
                Score = rec.Score.ToString(),
                Explanation = rec.Explanation,
            }).ToList();

        public static List<PatientTypingRow> PatientTypingRows(AnalysisResult result) =>
            result.PatientTypingConsiderations.Select(c => new PatientTypingRow
            {
                Antibody = c.Antibody,
                Kind = c.Kind.ToString(),
                PatientValue = string.IsNullOrEmpty(c.PatientValue) ? "" : c.Antigen + c.PatientValue,
                Explanation = c.Explanation,
            }).ToList();

        public static List<CandidateExplanationRow> ExplanationRows(AnalysisResult result) =>
            result.CandidateExplanations.Select(exp => new CandidateExplanationRow
            {
                Antibody = exp.Antibody,
                Status = exp.Status,
                Supporting = exp.SupportingCells.Count.ToString(),
                Conflicting = exp.ConflictingCells.Count.ToString(),
                Reasoning = exp.Reasoning,
                // The reasoning line first (round 3 #29), then the full narrative.
                Narrative = WhyTooltip.Text(exp),
            }).ToList();

        /// <summary>The supporting and conflicting cells behind one suspected antibody.</summary>
        public static (List<EvidenceCellRow> Supporting, List<EvidenceCellRow> Conflicting) EvidenceRowsFor(
            AnalysisResult result, string antibody)
        {
            if (!result.SuspectedEvidence.TryGetValue(antibody, out var ev))
                return (new List<EvidenceCellRow>(), new List<EvidenceCellRow>());
            return (ev.SupportingCells.Select(c => EvidenceCellRow.From(c, "Supporting")).ToList(),
                    ev.ConflictingCells.Select(c => EvidenceCellRow.From(c, "Conflicting")).ToList());
        }

        /// <summary>
        /// The nonreactive antigen-positive cells behind one rule-out row: the cells that counted, then the
        /// cells left out for dosage (heterozygous, or zygosity unknown because the antithetical antigen
        /// is not typed), so a row with no counted cell still shows its evidence.
        /// </summary>
        public static List<RuleoutDetailRow> DetailRowsFor(AnalysisResult result, string antibody)
        {
            var rows = new List<RuleoutDetailRow>();
            if (result.DetailedRuleouts.TryGetValue(antibody, out var counted))
                rows.AddRange(counted.Select(d => DetailRow(d, d.Quality == RuleoutQuality.Reduced
                    ? "Yes (reduced: " + string.Join("; ", d.QualityReasons) + ")" : "Yes")));
            var ev = result.RuleoutEvaluations.FirstOrDefault(e => string.Equals(e.Antibody, antibody, StringComparison.Ordinal));
            if (ev != null)
            {
                rows.AddRange(ev.DosageExcludedCells.Select(d => DetailRow(d, "No (dosage)")));
                // Round 3 #2: an uncontrolled negative (AHG 0, check cell 0) is listed but never counted.
                rows.AddRange(ev.InvalidCells.Select(d => DetailRow(d, "No (check cell)")));
            }
            return rows;
        }

        private static RuleoutDetailRow DetailRow(RuleoutDetail d, string counted) => new()
        {
            PanelName = d.PanelName,
            RunLabel = d.RunLabel,
            CellNumber = d.CellNumber,
            Zygosity = ZygosityLabel(d),
            Counted = counted,
            IS = d.IS,
            C37 = d.C37,
            AHG = d.AHG,
            CC = d.CC,
        };

        public static string ZygosityLabel(RuleoutDetail d) =>
            d.IsHomozygous ? "Homozygous"
            : d.Antithetical != null && d.AntitheticalValue == null ? $"Unknown ({d.Antithetical} not typed)"
            : "Heterozygous";
    }
}
