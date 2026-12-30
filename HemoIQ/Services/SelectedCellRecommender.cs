using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>
    /// Ranks unused inventory cells by how well they discriminate remaining
    /// candidate antibodies. Recommendations are decision support, not a call.
    /// </summary>
    public static class SelectedCellRecommender
    {
        public const int MaxRecommendations = 5;

        private static readonly Regex SelectedVialHint = new(
            @"\bselect(?:ed)?(?:\s*cells?)?\b|selectogen|0\.8\s*%",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static List<SelectedCellRecommendation> Recommend(
            AnalysisResult result,
            IReadOnlyCollection<(int PanelId, string CellNumber)> alreadyTested,
            IEnumerable<(Panel Panel, PanelCell Cell)> inventory)
        {
            var candidates = ResolveCandidates(result);
            if (candidates.Count == 0 && !NeedsRareNegativeCell(result) && !HasSeparationShortfall(result) &&
                !HasDosageBlockedRuleout(result) && !NeutralizationParser.FavorsSolubleSubstanceFollowUp(result) &&
                DoubtfulRuleouts(result).Count == 0 && HiddenAntibodies(result).Count == 0)
                return new();

            var tested = new HashSet<(int, string)>(alreadyTested);
            var scored = new List<SelectedCellRecommendation>();

            foreach (var (panel, cell) in inventory)
            {
                if (cell.CellNumber == "AC") continue;
                if (tested.Contains((panel.PanelId, cell.CellNumber))) continue;
                var rec = ScoreCell(cell, panel, candidates, result);
                if (rec != null && rec.Score > 0)
                    scored.Add(rec);
            }

            var ranked = scored
                .OrderByDescending(r => r.Score)
                .ThenBy(r => r.PanelName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.CellNumber, StringComparer.Ordinal)
                .ToList();
            var inDate = ranked.Where(r => !r.IsExpired).Take(MaxRecommendations).ToList();
            if (inDate.Count > 0) return inDate;

            return ranked.Where(r => r.IsExpired).Take(2).ToList();
        }

        internal static List<string> ResolveCandidates(AnalysisResult result)
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal); // anti-K and anti-k are both candidates

            foreach (var ab in result.Suspected.Keys.OrderByDescending(k => result.Suspected[k]))
            {
                // A reconsidered rule-out (round 3 #1) is a candidate: a cell that confirms or overturns it helps.
                if (result.RuledOut.ContainsKey(ab) && result.ReconsideredRuleoutFor(ab) == null) continue;
                if (seen.Add(ab)) list.Add(ab);
            }

            if (list.Count == 0)
            {
                foreach (var pm in result.PatternMatches.Take(4))
                {
                    if (result.RuledOut.ContainsKey(pm.Antibody)) continue;
                    if (seen.Add(pm.Antibody)) list.Add(pm.Antibody);
                }
            }

            return list.Take(4).ToList();
        }

        private static SelectedCellRecommendation? ScoreCell(
            PanelCell cell, Panel panel, List<string> candidates, AnalysisResult result)
        {
            var present = new List<string>();
            var absent = new List<string>();
            var reasons = new List<string>();
            int score = 0;

            foreach (var antibody in candidates)
            {
                var ag = AntigenOf(antibody);
                if (!cell.HasTypedAntigen(ag)) continue;
                // Round 3 #17: the cells still needed for an antibody of a combination must also lack the
                // other antibodies' antigens: an antigen-negative cell carrying one of them will react, and
                // an antigen-positive one shows nothing of this antibody alone.
                var avoid = AvoidAntigens(result, antibody);
                bool clear = avoid.Count > 0 && avoid.All(x => cell.HasTypedAntigen(x) && cell.GetAntigen(x) == "-");
                bool blocked = avoid.Count > 0 && avoid.Any(x => cell.HasTypedAntigen(x) && cell.GetAntigen(x) == "+");
                if (cell.GetAntigen(ag) == "+")
                {
                    present.Add(antibody);
                    var homo = IsHomozygous(cell, ag);
                    score += homo ? 3 : 1;
                    if (clear && NeedsMoreAgPositive(result, antibody))
                    {
                        score += 3;
                        reasons.Add($"{ag}+ {string.Join(" ", avoid.Select(x => x + "-"))} may add a reactive cell showing {antibody} alone");
                    }
                    else if (NeedsMoreAgPositive(result, antibody))
                    {
                        score += 1;
                        reasons.Add(homo
                            ? $"homozygous {ag}+ may add a reactive cell for {antibody}"
                            : $"{ag}+ may add a reactive cell for {antibody}");
                    }
                    else if (homo)
                    {
                        reasons.Add($"homozygous {ag}+ expression for {antibody}");
                    }
                }
                else
                {
                    absent.Add(antibody);
                    if (clear && NeedsMoreAgNegative(result, antibody))
                    {
                        score += 2;
                        reasons.Add($"{ag}- {string.Join(" ", avoid.Select(x => x + "-"))} may add a nonreactive cell for {antibody}");
                    }
                    else if (!blocked && NeedsMoreAgNegative(result, antibody))
                    {
                        score += 1;
                        reasons.Add($"{ag}- may add a nonreactive cell for {antibody}");
                    }
                }
            }

            if (present.Count == 0 && absent.Count == 0 && !NeedsRareNegativeCell(result) &&
                !HasDosageBlockedRuleout(result) && !NeutralizationParser.FavorsSolubleSubstanceFollowUp(result) &&
                DoubtfulRuleouts(result).Count == 0 && HiddenAntibodies(result).Count == 0)
                return null;

            foreach (var plus in present)
            {
                foreach (var minus in absent)
                {
                    score += 4;
                    var pair = $"{plus} vs {minus}";
                    if (!reasons.Exists(r => r.Contains(pair, StringComparison.Ordinal)))
                        reasons.Insert(0, $"distinguishes {pair} ({AntigenOf(plus)}+ {AntigenOf(minus)}-)");
                }
            }

            if (present.Count == 1 && absent.Count > 0)
            {
                score += 2;
                reasons.Add($"expresses {AntigenOf(present[0])} and lacks competing {string.Join(", ", absent.Select(AntigenOf))}");
            }

            ApplyPatientCompatibility(cell, candidates, result, ref score, reasons);
            var separation = ApplySeparationShortfalls(cell, result, ref score);
            var completion = ApplyDosageRuleoutCompletion(cell, result, ref score);
            var doubtful = ApplyDoubtfulRuleouts(cell, result, ref score);
            var hidden = ApplyHiddenAntibodies(cell, result, ref score);

            if (LooksLikeSelectedCellVial(panel))
            {
                score += 2;
                reasons.Add("comes from an unused selected-cell vial");
            }

            ApplyRareNegatives(cell, result, ref score, reasons);
            ApplyNeutralizationDiscriminators(cell, panel, result, ref score, reasons);
            ApplyDating(panel, reasons);

            if (score <= 0) return null;

            var profile = string.Join(" ", candidates
                .Select(ab => AntigenOf(ab))
                .Distinct()
                .Where(cell.HasTypedAntigen)
                .Select(ag => ag + cell.GetAntigen(ag)));
            if (string.IsNullOrWhiteSpace(profile))
            {
                profile = string.Join(" ", RareAntigenReader.Negatives(cell)
                    .Select(ag => ag + "-"));
            }

            var distinguishes = present
                .SelectMany(plus => absent.Select(minus => $"{plus} vs {minus}"))
                .Distinct()
                .ToList();

            var explanation = FormatExplanation(panel, cell, reasons, distinguishes);
            if (separation.Count > 0)
                explanation += " It " + string.Join("; it ", separation) + ".";
            if (completion.Count > 0)
                explanation += " It " + string.Join("; it ", completion) + ".";
            if (doubtful.Count > 0)
                explanation += " It " + string.Join("; it ", doubtful) + ".";
            if (hidden.Count > 0)
                explanation += " It " + string.Join("; it ", hidden) + ".";
            return new SelectedCellRecommendation
            {
                PanelId = panel.PanelId,
                PanelName = panel.Name,
                LotNumber = panel.LotNumber,
                CellNumber = cell.CellNumber,
                Score = score,
                AntigenProfile = profile,
                Distinguishes = distinguishes,
                FillsSeparation = separation.Count > 0,
                CompletesRuleout = completion.Count > 0,
                TestsDoubtfulRuleout = doubtful.Count > 0,
                SeparatesHiddenAntibody = hidden.Count > 0,
                Explanation = explanation,
                IsExpired = panel.IsExpired,
                IsExpiringSoon = !panel.IsExpired && panel.IsExpiringSoon,
                ExpirationDate = panel.ExpirationDate,
            };
        }

        private static string FormatExplanation(Panel panel, PanelCell cell,
            List<string> reasons, List<string> distinguishes)
        {
            var where = string.IsNullOrWhiteSpace(panel.Name)
                ? $"Cell {cell.CellNumber}"
                : $"{panel.Name} cell {cell.CellNumber}";
            var phenotype = reasons.FirstOrDefault(r => r.StartsWith("patient types", StringComparison.Ordinal));
            var vial = reasons.FirstOrDefault(r => r.Contains("selected-cell vial", StringComparison.Ordinal));
            var dating = reasons.FirstOrDefault(r =>
                r.Contains("expired vial", StringComparison.Ordinal) ||
                r.StartsWith("expires ", StringComparison.Ordinal));
            var core = reasons.FirstOrDefault(r =>
                           r.StartsWith("distinguishes", StringComparison.Ordinal) ||
                           r.Contains("homozygous", StringComparison.Ordinal) ||
                           r.Contains("may add", StringComparison.Ordinal) ||
                           r.Contains("may help evaluate", StringComparison.Ordinal) ||
                           r.StartsWith("expresses", StringComparison.Ordinal) ||
                           r.StartsWith("types ", StringComparison.Ordinal))
                       ?? reasons.FirstOrDefault(r =>
                           r != phenotype && r != vial && r != dating);

            if (distinguishes.Count > 0)
            {
                var pairs = string.Join(" and ", distinguishes.Take(2));
                var extra = phenotype ?? (core != null && !core.StartsWith("distinguishes", StringComparison.Ordinal)
                    ? core : null);
                var sentence = extra == null
                    ? $"{where} may help distinguish {pairs}."
                    : $"{where} may help distinguish {pairs} because it {extra}.";
                if (vial != null)
                    sentence = sentence.TrimEnd('.') + $"; it {vial}.";
                if (dating != null)
                    sentence = sentence.TrimEnd('.') + $"; it {dating}.";
                return sentence;
            }

            var parts = new List<string>();
            if (core != null) parts.Add(core);
            if (phenotype != null && phenotype != core) parts.Add(phenotype);
            if (vial != null && vial != core) parts.Add(vial);
            if (dating != null && dating != core) parts.Add(dating);
            if (parts.Count == 0)
                return $"{where} types remaining candidate antigens.";
            return $"{where} is useful because it {string.Join("; it ", parts)}.";
        }

        private static void ApplyDating(Panel panel, List<string> reasons)
        {
            if (panel.IsExpired)
            {
                reasons.Add("comes from an expired vial and should not be used for additional testing");
                return;
            }
            if (panel.IsExpiringSoon && !string.IsNullOrWhiteSpace(panel.ExpirationDate))
                reasons.Add($"expires {panel.ExpirationDate} — confirm the vial is still in date");
        }

        public static bool HasSeparationShortfall(AnalysisResult result) =>
            result.SeparationEvaluations.Any(e => !e.MeetsCriterion);

        /// <summary>
        /// A cell that carries a short antibody's antigen and is typed negative for every partner
        /// it must be separated from could add an isolated reactive cell for the multiple-antibody
        /// criterion. It only counts if the patient's serum reacts with it.
        /// </summary>
        private static List<string> ApplySeparationShortfalls(PanelCell cell, AnalysisResult result, ref int score)
        {
            var notes = new List<string>();
            foreach (var e in result.SeparationEvaluations.Where(e => !e.MeetsCriterion))
            {
                if (!cell.HasTypedAntigen(e.Antigen) || cell.GetAntigen(e.Antigen) != "+") continue;
                var partners = e.Partners.Except(e.RuleExemptPartners, StringComparer.Ordinal).ToList();
                if (partners.Any(p => !cell.HasTypedAntigen(p) || cell.GetAntigen(p) != "-")) continue;
                score += 6;
                var phenotype = $"{e.Antigen}+ {string.Join(" ", partners.Select(p => p + "-"))}";
                notes.Add($"is {phenotype} and, if reactive, would count toward the multiple-antibody separation " +
                          $"criterion for {e.Antibody} ({e.IsolatedCount} of {e.Required} so far)");
            }
            return notes;
        }

        /// <summary>A rule-out short of its required count with cells left out only for dosage.</summary>
        public static bool HasDosageBlockedRuleout(AnalysisResult result) =>
            DosageBlocked(result).Any();

        private static IEnumerable<RuleoutEvaluation> DosageBlocked(AnalysisResult result) =>
            result.RuleoutEvaluations.Where(e => !e.MeetsCriteria && e.DosageExcludedCells.Count > 0 &&
                                                 !result.Suspected.ContainsKey(e.Antibody));

        /// <summary>
        /// A homozygous cell for an antigen whose rule-out is held up by dosage could complete it, if it is
        /// nonreactive. Cells carrying an antigen of a suspected antibody are skipped: they are expected to
        /// react, so they cannot add a nonreactive cell.
        /// </summary>
        private static List<string> ApplyDosageRuleoutCompletion(PanelCell cell, AnalysisResult result, ref int score)
        {
            var notes = new List<string>();
            var suspectedAntigens = result.Suspected.Keys.Select(AntigenOf).ToList();
            if (suspectedAntigens.Any(ag => cell.HasTypedAntigen(ag) && cell.GetAntigen(ag) == "+")) return notes;
            foreach (var e in DosageBlocked(result))
            {
                if (!cell.IsHomozygousFor(e.Antigen)) continue;
                score += 5;
                var partner = AntigenConstants.AntitheticalPairs.TryGetValue(e.Antigen, out var p) ? p : null;
                var phenotype = partner != null && cell.HasTypedAntigen(partner)
                    ? $"{e.Antigen}+ {partner}-"
                    : $"{e.Antigen}++";
                notes.Add($"is homozygous {phenotype} and, if nonreactive, would count toward ruling out {e.Antibody} " +
                          $"({e.ObservedCount} of {e.RequiredCount} so far; heterozygous cells do not count)");
            }
            return notes;
        }

        // ── Round 3 #28: cells for doubtful rule-outs and for masked antibodies ──────────

        /// <summary>Score for a full-expression cell that would confirm or overturn a doubtful rule-out.</summary>
        public const int DoubtfulRuleoutScore = 5;
        /// <summary>Extra score when that cell also lacks every suspected antibody's antigen, so a reaction is its own.</summary>
        public const int CleanCellBonus = 2;
        /// <summary>Score for a cell carrying a masked antibody's antigen and none of the masking antigens.</summary>
        public const int HiddenAntibodyScore = 6;
        /// <summary>Doubtful rule-outs and hidden antibodies considered per analysis, most important first.</summary>
        public const int MaxFollowUps = 4;

        /// <summary>A rule-out a further cell could confirm or overturn, with why it is doubtful.</summary>
        public sealed record DoubtfulRuleout(string Antibody, string Antigen, string Why, bool Reconsidered);

        /// <summary>
        /// Rule-outs that are doubtful (round 3 #28): reconsidered (evidence suggests a false-negative rule-out,
        /// #1), or only "probably excluded" (#3): on heterozygous or variable-expression cells, on reduced-quality
        /// cells (expired cell, method mismatch, phase not tested) or with a failed check cell. Reconsidered first.
        /// </summary>
        public static List<DoubtfulRuleout> DoubtfulRuleouts(AnalysisResult result)
        {
            var list = new List<DoubtfulRuleout>();
            foreach (var ab in result.RuledOut.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                var ag = AntigenOf(ab);
                if (!AntigenConstants.IsKnown(ag)) continue;
                var reconsidered = result.ReconsideredRuleoutFor(ab);
                var e = result.RuleoutEvaluations.FirstOrDefault(x => string.Equals(x.Antibody, ab, StringComparison.Ordinal));
                var strength = result.RuleoutStrengths != null && result.RuleoutStrengths.TryGetValue(ab, out var s) ? s
                    : e != null ? RuleoutStrengthText.Of(e) : RuleoutStrength.Excluded;
                if (reconsidered == null && strength != RuleoutStrength.ProbablyExcluded) continue;
                list.Add(new DoubtfulRuleout(ab, ag, DoubtReason(e, reconsidered), reconsidered != null));
            }
            return list.OrderByDescending(d => d.Reconsidered).Take(MaxFollowUps).ToList();
        }

        private static string DoubtReason(RuleoutEvaluation? e, ReconsideredRuleout? reconsidered)
        {
            var reasons = new List<string>();
            if (reconsidered != null)
                reasons.Add($"evidence suggests a false-negative rule-out ({reconsidered.LikelihoodRatioDisplay}:1)");
            if (e != null && e.Cells.Count > 0)
            {
                if (e.Cells.All(c => !c.FullExpression && !c.IsHomozygous)) reasons.Add("ruled out only on heterozygous or variable-expression cells");
                var reduced = e.Cells.Where(c => c.Quality != RuleoutQuality.Good).SelectMany(c => c.QualityReasons).Distinct(StringComparer.Ordinal).Take(2).ToList();
                if (reduced.Count > 0) reasons.Add("ruled out on a reduced-quality cell (" + string.Join("; ", reduced) + ")");
            }
            if (e is { InvalidCells.Count: > 0 }) reasons.Add("a rule-out cell's check cell did not react");
            if (reasons.Count == 0 && e != null && !string.IsNullOrWhiteSpace(e.StrengthReason)) reasons.Add(e.StrengthReason.TrimEnd('.'));
            return reasons.Count == 0 ? "probably excluded only" : string.Join("; ", reasons);
        }

        /// <summary>
        /// A full-expression antigen-positive cell (homozygous for a dosage antigen, or an antigen without dosage)
        /// for a doubtful rule-out: nonreactive, it confirms the rule-out on a strong cell; reactive, it overturns it.
        /// A cell carrying a suspected antibody's antigen is skipped, as it would react for that antibody.
        /// </summary>
        private static List<string> ApplyDoubtfulRuleouts(PanelCell cell, AnalysisResult result, ref int score)
        {
            var notes = new List<string>();
            var doubtful = DoubtfulRuleouts(result);
            if (doubtful.Count == 0) return notes;
            var others = result.Suspected.Keys.Where(k => !result.RuledOut.ContainsKey(k)).Select(AntigenOf)
                .Where(AntigenConstants.IsKnown).Distinct(StringComparer.Ordinal).ToList();
            foreach (var d in doubtful)
            {
                if (!cell.HasTypedAntigen(d.Antigen) || !cell.IsAntigenPositive(d.Antigen)) continue;
                bool full = Analysis.AntigenExpression.IsVariable(d.Antigen)
                    || Analysis.AntigenExpression.IsFullExpression(cell, d.Antigen);
                if (!full) continue;
                var competing = others.Where(o => !string.Equals(o, d.Antigen, StringComparison.Ordinal)).ToList();
                if (competing.Any(o => cell.HasTypedAntigen(o) && cell.IsAntigenPositive(o))) continue;
                bool clean = competing.Count > 0 && competing.All(o => cell.HasTypedAntigen(o) && cell.GetAntigen(o) == "-");
                score += DoubtfulRuleoutScore + (clean ? CleanCellBonus : 0);
                var phenotype = AntigenConstants.AntitheticalPairs.TryGetValue(d.Antigen, out var partner) && cell.HasTypedAntigen(partner)
                    ? $"homozygous {d.Antigen}+ {partner}-"
                    : $"{d.Antigen}+";
                var enzyme = AntigenTreatmentEffects.GetCellEffect(CellTreatment.Ficin, d.Antigen) == AntigenEffect.Enhanced
                    ? $" (tested enzyme-treated it would also enhance {d.Antibody})" : string.Empty;
                notes.Add($"is {phenotype}" + (clean ? $" and negative for {string.Join(", ", competing)}" : string.Empty) +
                          $"; nonreactive, it would confirm the rule-out of {d.Antibody} on a full-expression cell, and reactive, " +
                          $"it would overturn it{enzyme}. Why the rule-out is doubtful: {d.Why}");
            }
            return notes;
        }

        /// <summary>
        /// Antibodies hidden behind others (round 3 #28): possibly masked (#10), or not separately demonstrated
        /// (every reactive cell carrying the antigen is explained by another antibody), with the antigens a cell
        /// must lack to show the antibody alone.
        /// </summary>
        public static List<(string Antibody, string Antigen, List<string> Avoid, string Kind)> HiddenAntibodies(AnalysisResult result)
        {
            var list = new List<(string, string, List<string>, string)>();
            foreach (var (ab, st) in result.SuspectedStatistics.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                var ag = AntigenOf(ab);
                if (!AntigenConstants.IsKnown(ag) || st.MeetsIdentificationRule) continue;
                var by = st.MaskedBy.Count > 0 ? st.MaskedBy
                    : st.NotSeparatelyDemonstratedBy is { Count: > 0 } n ? n : null;
                if (by == null) continue;
                var avoid = by.Select(AntigenOf).Where(a => !string.Equals(a, ag, StringComparison.Ordinal)).Distinct(StringComparer.Ordinal).ToList();
                if (avoid.Count == 0) continue;
                list.Add((ab, ag, avoid, st.MaskedBy.Count > 0 ? "possibly masked" : "not separately demonstrated"));
            }
            return list.Take(MaxFollowUps).ToList();
        }

        /// <summary>A cell positive for a hidden antibody's antigen and typed negative for every antigen hiding it.</summary>
        private static List<string> ApplyHiddenAntibodies(PanelCell cell, AnalysisResult result, ref int score)
        {
            var notes = new List<string>();
            foreach (var (ab, ag, avoid, kind) in HiddenAntibodies(result))
            {
                if (!cell.HasTypedAntigen(ag) || !cell.IsAntigenPositive(ag)) continue;
                if (!avoid.All(a => cell.HasTypedAntigen(a) && cell.GetAntigen(a) == "-")) continue;
                score += HiddenAntibodyScore + (cell.IsHomozygousFor(ag) ? 1 : 0);
                var hiders = string.Join(" + ", avoid.Select(a => "anti-" + a));
                notes.Add($"is {ag}+ {string.Join(" ", avoid.Select(a => a + "-"))}: reactive, it would show {ab} apart from {hiders} " +
                          $"({ab} is {kind}); nonreactive, it would argue against {ab}");
            }
            return notes;
        }

        public static bool NeedsRareNegativeCell(AnalysisResult result) =>
            result.ReactionPatterns.Any(p =>
                p.Kind is ReactionPatternClassifier.Htla or ReactionPatternClassifier.HighPrevalence);

        private static void ApplyRareNegatives(
            PanelCell cell, AnalysisResult result, ref int score, List<string> reasons)
        {
            if (!NeedsRareNegativeCell(result)) return;
            var negatives = RareAntigenReader.Negatives(cell);
            if (negatives.Count == 0) return;
            score += 4;
            var shown = string.Join(", ", negatives.Take(3).Select(ag => ag + "−"));
            reasons.Add($"types {shown} and may help evaluate an HTLA or high-prevalence pattern");
        }

        private static void ApplyNeutralizationDiscriminators(
            PanelCell cell, Panel panel, AnalysisResult result, ref int score, List<string> reasons)
        {
            if (!NeutralizationParser.FavorsSolubleSubstanceFollowUp(result)) return;
            var targets = NeutralizationParser.DiscriminatorAntigens(
                NeutralizationParser.SubstanceOf(result));
            var hits = targets.Where(ag => LacksNeutralizationAntigen(cell, ag)).ToList();
            if (hits.Count == 0) return;
            if (!IsNeutralizationInventoryCell(panel, cell, hits)) return;
            score += 4;
            var shown = string.Join(", ", hits.Take(3).Select(ag => ag + "−"));
            reasons.Add($"types {shown} and may help evaluate neutralization / soluble-substance evidence");
        }

        /// <summary>
        /// Prefer selected-cell vials, Special Types annotations, or warehouse
        /// Ch/Rg types. Ordinary ID-panel P1− / Le(a−) rows are not boosted.
        /// </summary>
        private static bool IsNeutralizationInventoryCell(
            Panel panel, PanelCell cell, IReadOnlyList<string> hits)
        {
            if (LooksLikeSelectedCellVial(panel)) return true;
            if (hits.Any(ag => SpecialTypesMentionsNegative(cell.SpecialTypes, ag)))
                return true;
            return hits.Any(ag =>
                AntigenConstants.IsWarehouse(ag) &&
                cell.HasTypedAntigen(ag) && cell.GetAntigen(ag) == "-");
        }

        private static bool LacksNeutralizationAntigen(PanelCell cell, string antigen)
        {
            if (cell.HasTypedAntigen(antigen) && cell.GetAntigen(antigen) == "-")
                return true;
            return SpecialTypesMentionsNegative(cell.SpecialTypes, antigen);
        }

        private static bool SpecialTypesMentionsNegative(string? specialTypes, string antigen)
        {
            if (string.IsNullOrWhiteSpace(specialTypes)) return false;
            foreach (var name in RareAntigenReader.FromSpecialTypes(specialTypes))
            {
                if (string.Equals(name, antigen, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            var compact = antigen.Equals("Sda", StringComparison.OrdinalIgnoreCase)
                ? @"(?:Sda|Sd\s*\(\s*a\s*)"
                : Regex.Escape(antigen);
            return Regex.IsMatch(specialTypes, $@"(?<![A-Za-z]){compact}\s*[-−–]", RegexOptions.IgnoreCase);
        }

        public static bool LooksLikeSelectedCellVial(Panel panel)
        {
            var text = string.Join(" ", new[] { panel.Name, panel.ProductLine, panel.SpecialNotes }
                .Where(s => !string.IsNullOrWhiteSpace(s)));
            return !string.IsNullOrWhiteSpace(text) && SelectedVialHint.IsMatch(text);
        }

        private static void ApplyPatientCompatibility(
            PanelCell cell, List<string> candidates, AnalysisResult result,
            ref int score, List<string> reasons)
        {
            foreach (var antibody in candidates)
            {
                var ag = AntigenOf(antibody);
                if (!cell.HasTypedAntigen(ag) || cell.GetAntigen(ag) != "+") continue;
                var patient = PatientAntigen(result, ag);
                if (patient == "-")
                {
                    score += 2;
                    reasons.Add($"patient types {ag}- so an unused {ag}+ cell can support allo{antibody}");
                }
                else if (patient == "+")
                {
                    score -= 1;
                    reasons.Add($"patient types {ag}+, so this {ag}+ cell is weaker evidence for allo{antibody}");
                }
            }
        }

        public static string? PatientAntigen(AnalysisResult result, string antigen)
        {
            var notes = result.PatientTypingConsiderations
                .Where(c => string.Equals(c.Antigen, antigen, StringComparison.Ordinal))
                .ToList();
            var predicted = notes.FirstOrDefault(c =>
                c.Kind == PatientTypingKind.Predicted && !string.IsNullOrEmpty(c.PatientValue));
            if (predicted != null)
                return predicted.PatientValue;
            var reliable = notes.FirstOrDefault(c =>
                c.Kind is PatientTypingKind.Supporting or PatientTypingKind.Against);
            return string.IsNullOrEmpty(reliable?.PatientValue) ? null : reliable!.PatientValue;
        }

        private static bool IsHomozygous(PanelCell cell, string antigen) =>
            cell.IsHomozygousFor(antigen);

        private static bool NeedsMoreAgPositive(AnalysisResult result, string antibody) =>
            result.SuspectedStatistics.TryGetValue(antibody, out var stats) &&
            !stats.MeetsIdentificationRule &&
            (stats.PositiveAgPositiveCount < stats.IdentificationRequired || stats.NeedPositiveCells > 0);

        private static bool NeedsMoreAgNegative(AnalysisResult result, string antibody) =>
            result.SuspectedStatistics.TryGetValue(antibody, out var stats) &&
            !stats.MeetsIdentificationRule &&
            (stats.NegativeAgNegativeCount < stats.IdentificationRequired || stats.NeedNegativeCells > 0);

        /// <summary>
        /// The antigens the cells still needed for <paramref name="antibody"/> should also lack (round 3 #17):
        /// those of the other antibodies of the solved set, or of the antibodies masking it.
        /// </summary>
        internal static List<string> AvoidAntigens(AnalysisResult result, string antibody) =>
            result.SuspectedStatistics.TryGetValue(antibody, out var stats) && !stats.MeetsIdentificationRule
                ? stats.AvoidAntigens.Where(a => !string.Equals(a, AntigenOf(antibody), StringComparison.Ordinal)).ToList()
                : new List<string>();

        private static string AntigenOf(string antibody) =>
            antibody.StartsWith("anti-", StringComparison.OrdinalIgnoreCase)
                ? antibody[5..]
                : antibody;
    }
}
