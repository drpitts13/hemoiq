using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using HemoIQ.Data;
using HemoIQ.Data.Repositories;
using HemoIQ.Models;
using HemoIQ.Services.Analysis;

namespace HemoIQ.Services
{
    // Clinical workflow decision support (round 2 #11-20). Every sentence these classes produce is
    // evidence for review by trained staff; nothing here confirms, adds or removes an identification.

    // ── #15 Antibody history card ─────────────────────────────────────────────

    /// <summary>One antibody ever confirmed for the patient.</summary>
    public sealed class AntibodyHistoryEntry
    {
        public string Antibody { get; init; } = string.Empty;
        public string FirstAccession { get; init; } = string.Empty;
        public string FirstDate { get; init; } = string.Empty;
        public string LastAccession { get; init; } = string.Empty;
        public string LastDate { get; init; } = string.Empty;
        public int SpecimenCount { get; init; }
        public bool IsEvanescent { get; init; }
        /// <summary>True when the current specimen is confirmed and its identification does not include this antibody.</summary>
        public bool NotInCurrentIdentification { get; init; }

        public string DatesDisplay => SpecimenCount == 1
            ? $"confirmed {FirstDate} ({FirstAccession})"
            : $"first {FirstDate} ({FirstAccession}), last {LastDate} ({LastAccession}), {SpecimenCount} specimens";

        public string EvanescentDisplay => IsEvanescent
            ? "EVANESCENT: may fall below detection; keep giving antigen-negative units"
            : string.Empty;

        public string Display =>
            $"{Antibody}: {DatesDisplay}" + (IsEvanescent ? $". {EvanescentDisplay}" : string.Empty) +
            (NotInCurrentIdentification ? ". Not in this specimen's identification" : string.Empty);
    }

    /// <summary>
    /// The patient's antibody history card (#15): every antibody confirmed on any of the patient's
    /// specimens, with first and last dates; antibodies in the lab's evanescent list are flagged.
    /// </summary>
    public static class AntibodyHistoryCard
    {
        public static List<AntibodyHistoryEntry> For(ISpecimenRepository db, Specimen current, IReadOnlyCollection<string> evanescentAntigens)
        {
            var specimens = PatientHistory.NormalizeMrn(current.Mrn) is string mrn
                ? db.GetSpecimensByMrn(mrn)
                : new List<Specimen>();
            if (!specimens.Any(s => string.Equals(s.AccessionNumber, current.AccessionNumber, StringComparison.OrdinalIgnoreCase)))
                specimens.Add(current);
            return Build(specimens, current, evanescentAntigens);
        }

        public static List<AntibodyHistoryEntry> Build(IEnumerable<Specimen> specimens, Specimen? current, IReadOnlyCollection<string> evanescentAntigens)
        {
            var found = new Dictionary<string, List<(string Accession, string Date)>>(StringComparer.Ordinal);
            foreach (var s in specimens.Where(s => s.HasFinalCall && !s.IsCancelled))
            {
                var date = string.IsNullOrEmpty(s.IdentifiedAt) ? s.CreatedDate : s.IdentifiedAt!.Split('T', ' ')[0];
                foreach (var ab in FinalAntibodyParser.Split(s.FinalAntibodies))
                {
                    if (PatientHistory.AntibodyKey(ab) is not string key) continue;
                    if (!found.TryGetValue(key, out var list)) found[key] = list = new();
                    list.Add((s.AccessionNumber, date));
                }
            }
            var currentAbs = current is { HasFinalCall: true }
                ? FinalAntibodyParser.Split(current.FinalAntibodies).Select(PatientHistory.AntibodyKey).OfType<string>().ToHashSet(StringComparer.Ordinal)
                : null;
            var evanescent = new HashSet<string>(evanescentAntigens, StringComparer.Ordinal);
            return found
                .Select(kv =>
                {
                    var ordered = kv.Value.OrderBy(v => v.Date, StringComparer.Ordinal).ToList();
                    return new AntibodyHistoryEntry
                    {
                        Antibody = kv.Key,
                        FirstAccession = ordered[0].Accession,
                        FirstDate = ordered[0].Date,
                        LastAccession = ordered[^1].Accession,
                        LastDate = ordered[^1].Date,
                        SpecimenCount = ordered.Count,
                        IsEvanescent = evanescent.Contains(kv.Key[5..]),
                        NotInCurrentIdentification = currentAbs != null && !currentAbs.Contains(kv.Key),
                    };
                })
                .OrderBy(e => e.FirstDate, StringComparer.Ordinal)
                .ThenBy(e => e.Antibody, StringComparer.Ordinal)
                .ToList();
        }
    }

    // ── #14 Transfusion requirements ─────────────────────────────────────────

    /// <summary>One required product attribute and why it is required.</summary>
    public sealed class TransfusionRequirementItem
    {
        /// <summary>"antigen-negative" or "special".</summary>
        public string Kind { get; init; } = "antigen-negative";
        /// <summary>The antigen for an antigen-negative requirement; empty for special products.</summary>
        public string Antigen { get; init; } = string.Empty;
        /// <summary>E.g. "K−", "Jk(a−)", "Irradiated".</summary>
        public string Requirement { get; init; } = string.Empty;
        public string Source { get; init; } = string.Empty;
        /// <summary>Extra guidance, e.g. "usually only when reactive at 37 °C or AHG (lab policy)".</summary>
        public string Note { get; init; } = string.Empty;

        public string Display => $"{Requirement}: {Source}" + (Note.Length == 0 ? string.Empty : $" ({Note})");
    }

    /// <summary>
    /// The patient's transfusion requirements (#14): antigen-negative units derived from every
    /// antibody confirmed for the patient, the patient record's structured antigen-negative list,
    /// anti-CD38 therapy (K− units) and the manual special product requirements. Keyed by MRN, so
    /// every new specimen of the patient carries them. A review list, not an order.
    /// </summary>
    public static class TransfusionRequirementList
    {
        /// <summary>Antibodies that are often clinically insignificant; antigen-negative units follow lab policy.</summary>
        public static readonly IReadOnlyList<string> PolicyDependentAntigens = new[] { "M", "N", "P1", "Lea", "Leb", "Lua" };

        public static List<TransfusionRequirementItem> For(DatabaseService db, Specimen s, LabSettings settings) =>
            Build(AntibodyHistoryCard.For(db, s, settings.EvanescentAntigenList()), db.GetPatient(s.Mrn),
                db.GetPatientMedication(s.Mrn), db.GetSpecialProductRequirements(s.Mrn));

        public static List<TransfusionRequirementItem> Build(IReadOnlyList<AntibodyHistoryEntry> history, Patient? patient,
            PatientMedication? medication, IReadOnlyList<SpecialProductRequirement> special)
        {
            var sources = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var notes = new Dictionary<string, string>(StringComparer.Ordinal);
            void Add(string antigen, string source, string note = "")
            {
                if (!sources.TryGetValue(antigen, out var list)) sources[antigen] = list = new();
                if (!list.Contains(source)) list.Add(source);
                if (note.Length > 0 && !notes.ContainsKey(antigen)) notes[antigen] = note;
            }
            foreach (var h in history)
            {
                var antigen = h.Antibody[5..];
                if (!AntigenConstants.IsKnown(antigen)) continue;
                var note = PolicyDependentAntigens.Contains(antigen, StringComparer.Ordinal)
                    ? "often not clinically significant; antigen-negative units per lab policy, usually when reactive at 37 °C or AHG"
                    : h.IsEvanescent ? "evanescent antibody: required even when no longer detected" : "";
                Add(antigen, $"{h.Antibody} confirmed {h.FirstDate} ({h.FirstAccession})", note);
            }
            foreach (var antigen in AntigenNegativeRequirement.Antigens(patient?.AntigenNegative))
                Add(antigen, "patient record (Antigen-negative units)");
            if (medication?.AntiCd38 == true)
                Add("K", $"anti-CD38 therapy ({medication.Drug ?? "drug not named"})",
                    "DTT-treated cells used to remove anti-CD38 interference destroy Kell antigens, so anti-K cannot be excluded");

            var items = AntigenConstants.AllKnownAntigens
                .Where(sources.ContainsKey)
                .Select(a => new TransfusionRequirementItem
                {
                    Kind = "antigen-negative",
                    Antigen = a,
                    Requirement = AntigenNegativeRequirement.Display(a),
                    Source = string.Join("; ", sources[a]),
                    Note = notes.TryGetValue(a, out var n) ? n : string.Empty,
                })
                .ToList();
            items.AddRange(special.Select(r => new TransfusionRequirementItem
            {
                Kind = "special",
                Requirement = r.Display,
                Source = $"added by {r.AddedBy} {r.AddedAt}",
            }));
            return items;
        }

        /// <summary>One line for banners and reports: "E−, K−, Jk(a−); Irradiated", or "None recorded".</summary>
        public static string Summary(IReadOnlyList<TransfusionRequirementItem> items) =>
            items.Count == 0
                ? "None recorded"
                : string.Join("; ", new[]
                {
                    string.Join(", ", items.Where(i => i.Kind == "antigen-negative").Select(i => i.Requirement)),
                    string.Join(", ", items.Where(i => i.Kind == "special").Select(i => i.Requirement)),
                }.Where(p => p.Length > 0));
    }

    // ── #12 Passive anti-D ──────────────────────────────────────────────────

    /// <summary>
    /// "Possibly passive anti-D" (#12): anti-D suspected or confirmed within the lab's window after
    /// an RhIG dose (the specimen's RhIG date or a dose recorded for the patient), with the dose and
    /// any anti-D titer as context. Passive anti-D from a standard dose usually titers 4 or less.
    /// </summary>
    public static class PassiveAntiDAssessment
    {
        public const int TypicalPassiveMaxTiter = 4;

        public static string? Note(Specimen s, IReadOnlyList<RhigDose> doses, IEnumerable<TiterResult> titers,
            bool antiDSuspectedOrConfirmed, int windowDays)
        {
            if (!antiDSuspectedOrConfirmed) return null;
            var reference = SpecimenDating.TryParse(s.CollectedAt, out var c) ? c.Date
                : SpecimenDating.TryParse(s.CreatedDate, out var cr) ? cr.Date : DateTime.Today;
            var candidates = doses
                .Select(d => (Date: SpecimenDating.TryParse(d.DoseDate, out var dd) ? dd.Date : (DateTime?)null, Dose: d))
                .Where(x => x.Date is DateTime dt && dt <= reference)
                .Select(x => (Date: x.Date!.Value, Dose: (RhigDose?)x.Dose))
                .ToList();
            if (SpecimenDating.TryParse(s.RhigDate, out var specimenRhig) && specimenRhig.Date <= reference)
                candidates.Add((specimenRhig.Date, null));
            if (candidates.Count == 0) return null;
            var latest = candidates.OrderByDescending(x => x.Date).ThenByDescending(x => x.Dose != null).First();
            var days = (reference - latest.Date).Days;
            if (days > windowDays) return null;

            var dose = latest.Dose?.DoseMicrograms is int ug ? $"{ug.ToString(CultureInfo.InvariantCulture)} µg " : "";
            var sb = new StringBuilder();
            sb.Append($"Possibly passive anti-D: anti-D is suspected or confirmed, and {dose}Rh immune globulin was given " +
                      $"{latest.Date:yyyy-MM-dd} ({days} day(s) before collection, within the configured {windowDays}-day window). " +
                      "Passive anti-D from RhIG is possible: review RhIG history, strength or titer, and timing before reporting an immune alloanti-D.");
            var antiDTiters = titers.Where(t => RuleoutPolicy.SameAntibody(t.Antibody, "anti-D"))
                .OrderBy(t => t.TestedOn, StringComparer.Ordinal).ToList();
            if (antiDTiters.Count > 0)
            {
                var last = antiDTiters[^1];
                sb.Append(last.Titer <= TypicalPassiveMaxTiter
                    ? $" The latest anti-D titer, 1:{last.Titer.ToString(CultureInfo.InvariantCulture)} ({last.TestedOn}), is within the range usually seen with passive RhIG (4 or less)."
                    : $" The latest anti-D titer, 1:{last.Titer.ToString(CultureInfo.InvariantCulture)} ({last.TestedOn}), is above the range usually seen with passive RhIG (4 or less), which favors immune anti-D.");
            }
            else
                sb.Append(" No anti-D titer is recorded; a titer of 4 or less is usual for passive anti-D.");
            sb.Append(" Not a diagnosis.");
            return sb.ToString();
        }
    }

    // ── #13 Anti-CD38 interference ──────────────────────────────────────────

    /// <summary>
    /// Anti-CD38 (daratumumab, isatuximab) interference (#13): with the therapy recorded and a
    /// panreactive untreated panel, recommends DTT-treated cells and K− units.
    /// </summary>
    public static class AntiCd38Interference
    {
        public const string DttKellNote =
            "DTT destroys Kell-system antigens (K, k, Kpa, Kpb, Jsa, Jsb) and others (Lutheran, Yt, Do, LW, JMH), so anti-K and these " +
            "antibodies cannot be excluded on DTT-treated cells; give K− units unless anti-K is excluded another way.";

        public static string? Note(PatientMedication? medication, bool untreatedPanreactive, bool hasDttRun)
        {
            if (medication?.AntiCd38 != true) return null;
            var drug = string.IsNullOrWhiteSpace(medication.Drug) ? "anti-CD38 therapy" : medication.Drug;
            if (hasDttRun)
                return $"The patient is recorded on anti-CD38 therapy ({drug}). A DTT-treated panel is on file: reactivity that remains " +
                       $"on DTT-treated cells is not explained by {drug}. {DttKellNote} Evidence for review, not a diagnosis.";
            if (untreatedPanreactive)
                return $"The patient is recorded on anti-CD38 therapy ({drug}) and the untreated panel is panreactive, the expected " +
                       $"interference pattern. Test DTT-treated panel cells (or use anti-CD38 neutralization) to look for underlying " +
                       $"alloantibodies. {DttKellNote} Evidence for review, not a diagnosis.";
            return $"The patient is recorded on anti-CD38 therapy ({drug}). If the panel becomes panreactive, test DTT-treated cells. " +
                   "Evidence for review, not a diagnosis.";
        }
    }

    // ── #11 Warm autoantibody workup ────────────────────────────────────────

    /// <summary>The warm-autoantibody picture and the suggested adsorption plan for a specimen.</summary>
    public sealed class WarmAutoPlan
    {
        public bool Applies { get; init; }
        public string DatSummary { get; init; } = string.Empty;
        public string AutocontrolSummary { get; init; } = string.Empty;
        /// <summary>"auto", "allo", or empty when the picture does not apply.</summary>
        public string SuggestedMethod { get; init; } = string.Empty;
        public string Text { get; init; } = string.Empty;
    }

    /// <summary>What an adsorbed aliquot's panel can rule out.</summary>
    public sealed class AliquotEvaluation
    {
        public AdsorptionAliquot Aliquot { get; init; } = new();
        public string RunLabel { get; init; } = string.Empty;
        public List<string> RuledOut { get; init; } = new();
        /// <summary>Antibodies the adsorbing cells would have removed, so this aliquot cannot exclude them.</summary>
        public List<string> NotExcludable { get; init; } = new();
        public string Text { get; init; } = string.Empty;
    }

    /// <summary>
    /// Warm autoantibody workup (#11): reads the DAT (polyspecific, IgG, C3) and the autocontrol,
    /// suggests autoadsorption or alloadsorption from the transfusion record, and evaluates each
    /// adsorbed aliquot: which alloantibodies its panel rules out, and which it cannot exclude because
    /// the adsorbing cells carried the antigen.
    /// </summary>
    public static class WarmAutoWorkup
    {
        public static string DescribeAutocontrol(IEnumerable<(PanelRun Run, Reaction Reaction)> autocontrols)
        {
            var parts = new List<string>();
            foreach (var (run, rxn) in autocontrols)
            {
                var phases = new List<string>();
                if (ReactionGrade.IsPositive(rxn.IS)) phases.Add($"IS {rxn.IS}");
                if (ReactionGrade.IsPositive(rxn.C37)) phases.Add($"37°C {rxn.C37}");
                if (ReactionGrade.IsPositive(rxn.AHG)) phases.Add($"AHG {rxn.AHG}");
                var graded = new[] { rxn.IS, rxn.C37, rxn.AHG }.Any(v => !string.IsNullOrWhiteSpace(v) && ReactionGrade.Normalize(v) != ReactionGrade.NotTested);
                if (!graded) continue;
                parts.Add($"{run.DisplayLabel}: {(phases.Count == 0 ? "nonreactive" : string.Join(", ", phases))}");
            }
            return parts.Count == 0 ? "not tested" : string.Join("; ", parts);
        }

        public static bool AutocontrolPositive(IEnumerable<(PanelRun Run, Reaction Reaction)> autocontrols) =>
            autocontrols.Any(a => a.Run.IsUntreated && a.Reaction.IsPositive);

        /// <summary>True when the record says the patient may carry transfused donor cells (within the window, undated, or unknown).</summary>
        public static bool RecentlyTransfusedOrUnknown(Specimen s, int windowDays, out string reason)
        {
            var status = TransfusionStatus.Normalize(s.TransfusionStatus);
            if (status == TransfusionStatus.NotTransfused) { reason = "not transfused"; return false; }
            if (status != TransfusionStatus.Transfused) { reason = "transfusion status unknown"; return true; }
            if (!SpecimenDating.TryParse(s.LastTransfusionDate, out var last)) { reason = "transfused, date not recorded"; return true; }
            var reference = SpecimenDating.TryParse(s.CollectedAt, out var c) ? c.Date : DateTime.Today;
            var days = (reference - last.Date).Days;
            reason = $"last transfusion {last:yyyy-MM-dd} ({days} day(s) before collection)";
            return days <= windowDays;
        }

        public static WarmAutoPlan Assess(Specimen s, IReadOnlyList<(PanelRun Run, Reaction Reaction)> autocontrols,
            bool untreatedPanreactive, int recentTransfusionWindowDays)
        {
            var dat = s.Dat;
            var datPositive = dat.IgGPositive || (!dat.HasMonospecific && dat.IsPositive);
            var acPositive = AutocontrolPositive(autocontrols);
            var acText = DescribeAutocontrol(autocontrols);
            var applies = datPositive && (acPositive || untreatedPanreactive);
            if (!applies)
                return new WarmAutoPlan { DatSummary = dat.Describe(), AutocontrolSummary = acText };

            var recent = RecentlyTransfusedOrUnknown(s, recentTransfusionWindowDays, out var why);
            var picture = $"Warm autoantibody picture: DAT {dat.Describe()}" +
                          (acPositive ? $", autocontrol reactive ({acText})" : "") +
                          (untreatedPanreactive ? ", untreated panel panreactive" : "") + ".";
            var plan = recent
                ? $"Suggested plan: alloadsorption ({why}; transfused donor cells in the sample would adsorb alloantibody). " +
                  "Use differential adsorption with R1R1, R2R2 and rr cells (at least one K−, one Jk(a−) and one Jk(b−)), or " +
                  "phenotype-matched allogeneic cells, then test each adsorbed aliquot against a panel."
                : $"Suggested plan: autoadsorption ({why}). Treat the patient's own cells (for example ZZAP, or enzyme plus DTT) " +
                  "and adsorb up to three times, then test the adsorbed serum against a panel.";
            if (dat.C3Only)
                plan += " Only C3 is reactive on the DAT: consider a cold autoantibody and prewarm technique as well.";
            return new WarmAutoPlan
            {
                Applies = true,
                DatSummary = dat.Describe(),
                AutocontrolSummary = acText,
                SuggestedMethod = recent ? AdsorptionMethod.Allo : AdsorptionMethod.Auto,
                Text = $"{picture} {plan} Evidence for review, not a diagnosis.",
            };
        }

        /// <summary>
        /// Evaluates an aliquot against the run tested with it. An antibody is ruled out on the
        /// aliquot when enough nonreactive antigen-positive cells (dosage per the lab's rules) were
        /// tested; for an alloadsorption, an antibody to an antigen on the adsorbing cells cannot be
        /// excluded because the cells would have removed it.
        /// </summary>
        public static AliquotEvaluation Evaluate(AdsorptionAliquot aliquot, PanelRun? run, IReadOnlyList<Reaction> reactions,
            IReadOnlyList<PanelCell> cells, IReadOnlyList<Rule> rules, IReadOnlyList<string> antigens, int minRuleoutCount)
        {
            var adsorbing = new HashSet<string>(AntigenNegativeRequirement.Antigens(aliquot.AdsorbingAntigens), StringComparer.Ordinal);
            var notExcludable = aliquot.Method == AdsorptionMethod.Allo
                ? antigens.Where(adsorbing.Contains).Select(a => "anti-" + a).ToList()
                : new List<string>();
            var head = $"{aliquot.MethodDisplay} aliquot ({aliquot.AdsorbingCells}, {aliquot.Adsorptions}x, {aliquot.PreparedOn})";
            if (run == null)
                return new AliquotEvaluation
                {
                    Aliquot = aliquot,
                    NotExcludable = notExcludable,
                    Text = $"{head}: no panel run is linked, so nothing is ruled out on it yet." + NotExcludableSentence(aliquot, notExcludable, adsorbing),
                };

            var ctx = new RunContext(run);
            var byCell = cells.ToDictionary(c => c.CellNumber, StringComparer.OrdinalIgnoreCase);
            var ruledOut = new List<string>();
            foreach (var antigen in antigens)
            {
                if (aliquot.Method == AdsorptionMethod.Allo && adsorbing.Contains(antigen)) continue;
                var count = reactions.Count(r =>
                    !string.Equals(r.CellNumber, "AC", StringComparison.OrdinalIgnoreCase) &&
                    byCell.TryGetValue(r.CellNumber, out var cell) &&
                    ctx.IsNegative(r) && ctx.IsAntigenPresent(cell, antigen) &&
                    AnalysisRules.CanRuleOut(antigen, cell, rules.ToList()));
                var required = RuleoutPolicy.ResolveRequiredCount("anti-" + antigen, rules, minRuleoutCount);
                if (count >= required) ruledOut.Add("anti-" + antigen);
            }
            var text = $"{head}, tested on {run.PanelName} ({run.DisplayLabel}): " +
                       (ruledOut.Count == 0 ? "no antibody ruled out on this aliquot." : $"ruled out on this aliquot: {string.Join(", ", ruledOut)}.") +
                       NotExcludableSentence(aliquot, notExcludable, adsorbing) +
                       " The adsorbed aliquot shows antibodies that are not autoantibody; the analysis applies the full rule-out rules.";
            return new AliquotEvaluation
            {
                Aliquot = aliquot,
                RunLabel = run.DisplayLabel,
                RuledOut = ruledOut,
                NotExcludable = notExcludable,
                Text = text,
            };
        }

        private static string NotExcludableSentence(AdsorptionAliquot aliquot, List<string> notExcludable, HashSet<string> adsorbing)
        {
            if (aliquot.Method != AdsorptionMethod.Allo) return string.Empty;
            if (adsorbing.Count == 0)
                return " The adsorbing cells' antigens are not recorded, so it is unknown which alloantibodies the adsorption removed: record them before relying on rule-outs.";
            return notExcludable.Count == 0
                ? string.Empty
                : $" Not excludable on this aliquot (the adsorbing cells carry the antigen and would remove the antibody): {string.Join(", ", notExcludable)}; exclude them on an aliquot adsorbed with antigen-negative cells.";
        }

        /// <summary>The plan and aliquot evaluations for a specimen, read from the database.</summary>
        public static (WarmAutoPlan Plan, List<AliquotEvaluation> Aliquots) ForSpecimen(DatabaseService db, Specimen s, LabSettings settings)
        {
            var runs = db.GetAllSpecimenRuns(s.AccessionNumber);
            var autocontrols = new List<(PanelRun, Reaction)>();
            var panreactive = false;
            var reactionsByRun = new Dictionary<int, List<Reaction>>();
            foreach (var run in runs)
            {
                var rxns = db.GetReactions(run.RunId);
                reactionsByRun[run.RunId] = rxns;
                autocontrols.AddRange(rxns.Where(r => string.Equals(r.CellNumber, "AC", StringComparison.OrdinalIgnoreCase)).Select(r => (run, r)));
                if (run.IsUntreated && AnalysisRules.IsPanreactive(new RunContext(run), rxns, out _, out _)) panreactive = true;
            }
            var plan = Assess(s, autocontrols, panreactive, settings.RecentTransfusionWindowDays);
            var rules = db.GetAllRules();
            var antigens = settings.AcsAntigenList();
            var evaluations = db.GetAdsorptionAliquots(s.AccessionNumber).Select(a =>
            {
                var run = a.RunId is int id ? runs.FirstOrDefault(r => r.RunId == id) : null;
                return Evaluate(a, run, run == null ? new List<Reaction>() : reactionsByRun[run.RunId],
                    run == null ? new List<PanelCell>() : db.GetPanelCells(run.PanelId), rules, antigens, settings.DefaultMinRuleoutCount);
            }).ToList();
            return (plan, evaluations);
        }
    }

    // ── #20 Eluate interpretation ───────────────────────────────────────────

    /// <summary>A suggested reading of an eluate result.</summary>
    public sealed class EluateInterpretationResult
    {
        public string EluateAccession { get; init; } = string.Empty;
        /// <summary>"alloantibody", "warm autoantibody", "nonreactive eluate", "reactive, specificity not analyzed" or "incomplete".</summary>
        public string Category { get; init; } = string.Empty;
        public string Evidence { get; init; } = string.Empty;
    }

    /// <summary>
    /// Eluate interpretation (#20): combines the source specimen's DAT, the recent transfusion and the
    /// eluate panel result into a suggested interpretation, written as evidence for review.
    /// </summary>
    public static class EluateInterpretation
    {
        public static EluateInterpretationResult Interpret(Specimen eluate, Specimen? source, int reactive, int evaluated,
            IReadOnlyList<string> specificities, bool specificitiesConfirmed, int recentTransfusionWindowDays)
        {
            var dat = source?.Dat ?? eluate.Dat;
            var datText = dat.AnyRecorded ? $"DAT {dat.Describe()}" : "DAT not recorded";
            var transfused = source != null && WarmAutoWorkup.RecentlyTransfusedOrUnknown(source, recentTransfusionWindowDays, out var why)
                ? why : source == null ? "no source specimen linked" : DescribeNotRecent(source, recentTransfusionWindowDays);
            var recent = source != null && TransfusionStatus.Normalize(source.TransfusionStatus) == TransfusionStatus.Transfused &&
                         WarmAutoWorkup.RecentlyTransfusedOrUnknown(source, recentTransfusionWindowDays, out _);
            var context = $"{datText}; {transfused}; eluate {reactive} of {evaluated} evaluated cells reactive";
            const string tail = " Suggested interpretation for review, not a diagnosis.";

            if (evaluated == 0)
                return new EluateInterpretationResult { EluateAccession = eluate.AccessionNumber, Category = "incomplete",
                    Evidence = $"Eluate {eluate.AccessionNumber}: no reactions entered yet ({datText}).{tail}" };
            if (reactive == 0)
                return new EluateInterpretationResult
                {
                    EluateAccession = eluate.AccessionNumber,
                    Category = "nonreactive eluate",
                    Evidence = $"Eluate {eluate.AccessionNumber} suggests a nonreactive eluate ({context}). " +
                               (dat.IsPositive
                                   ? "With a positive DAT, consider drug-related antibody, ABO antibody (from ABO-incompatible plasma or HPC transplant), " +
                                     "an antibody to an antigen not on the panel, or complement-only coating" + (dat.C3Only ? " (only C3 is reactive)" : "") + "."
                                   : "With no positive DAT, an eluate is not expected to react.") + tail,
                };
            if (evaluated >= 4 && reactive * 5 >= evaluated * 4)
                return new EluateInterpretationResult
                {
                    EluateAccession = eluate.AccessionNumber,
                    Category = "warm autoantibody",
                    Evidence = $"Eluate {eluate.AccessionNumber} suggests warm autoantibody: the eluate is panreactive ({context})." +
                               (recent ? " With a recent transfusion an alloantibody may also be present on donor cells; adsorb the serum before ruling one out." : "") + tail,
                };
            if (specificities.Count == 0)
                return new EluateInterpretationResult
                {
                    EluateAccession = eluate.AccessionNumber,
                    Category = "reactive, specificity not analyzed",
                    Evidence = $"Eluate {eluate.AccessionNumber} is reactive with some cells ({context}) but no specificity is analyzed or confirmed yet; run analysis on the eluate.{tail}",
                };
            var named = string.Join(", ", specificities) + (specificitiesConfirmed ? " (confirmed)" : " (suspected)");
            var reading = recent
                ? "suggests alloantibody coating transfused donor cells (possible delayed serologic or hemolytic transfusion reaction)"
                : source != null && TransfusionStatus.Normalize(source.TransfusionStatus) == TransfusionStatus.NotTransfused
                    ? "suggests an antibody bound to the patient's own cells without a recent transfusion: consider autoantibody with apparent specificity (for example mimicking anti-e or anti-c) or passively acquired antibody (RhIG, plasma, IVIG)"
                    : "suggests alloantibody; record the transfusion history to tell donor-cell coating from autoantibody with apparent specificity";
            return new EluateInterpretationResult
            {
                EluateAccession = eluate.AccessionNumber,
                Category = "alloantibody",
                Evidence = $"Eluate {eluate.AccessionNumber} shows {named} ({context}): this {reading}.{tail}",
            };
        }

        private static string DescribeNotRecent(Specimen source, int windowDays)
        {
            WarmAutoWorkup.RecentlyTransfusedOrUnknown(source, windowDays, out var why);
            return why;
        }

        /// <summary>Interpretations of every eluate linked to <paramref name="s"/>, or of <paramref name="s"/> itself when it is an eluate.</summary>
        public static List<EluateInterpretationResult> ForSpecimen(DatabaseService db, Specimen s, LabSettings settings)
        {
            var list = new List<EluateInterpretationResult>();
            var pairs = s.IsEluate
                ? new List<(Specimen Eluate, Specimen? Source)> { (s, string.IsNullOrWhiteSpace(s.SourceAccession) ? null : db.GetSpecimen(s.SourceAccession!)) }
                : db.GetEluatesFor(s.AccessionNumber).Select(e => (e, (Specimen?)s)).ToList();
            foreach (var (eluate, source) in pairs)
            {
                var (reactive, evaluated) = EluateEvidence.CountCells(db, eluate.AccessionNumber);
                var confirmed = eluate.HasFinalCall;
                var specificities = confirmed
                    ? FinalAntibodyParser.Split(eluate.FinalAntibodies).ToList()
                    : db.GetSpecimenAntibodies(eluate.AccessionNumber).OrderByDescending(a => a.Probability).Select(a => a.Antibody).ToList();
                list.Add(Interpret(eluate, source, reactive, evaluated, specificities, confirmed, settings.RecentTransfusionWindowDays));
            }
            return list;
        }
    }

    // ── #18 Specimen age ────────────────────────────────────────────────────

    /// <summary>
    /// Specimen age check (#18): warns when a specimen is older than the lab's validity window:
    /// collection + Specimen dating days when the patient was transfused or pregnant within the dating
    /// look-back, otherwise collection + the untransfused validity days (when set).
    /// </summary>
    public static class SpecimenAgeCheck
    {
        public static string? Warning(Specimen s, LabSettings settings, DateTime now)
        {
            var collected = SpecimenDating.TryParse(s.CollectedAt, out var c) ? c
                : SpecimenDating.TryParse(s.CreatedDate, out var cr) ? cr : (DateTime?)null;
            if (collected == null) return null;
            var basis = s.CollectedAt != null ? "collected" : "created";
            var reason = SpecimenDating.DatingReason(s, collected.Value.Date, settings.DatingTransfusionLookbackDays);
            int window;
            string why;
            if (reason != null)
            {
                if (settings.DefaultSpecimenDatingDays <= 0) return null;
                window = settings.DefaultSpecimenDatingDays;
                why = $"{window}-day validity window for a patient with {reason} within {settings.DatingTransfusionLookbackDays} days";
            }
            else
            {
                if (settings.UntransfusedSpecimenValidityDays <= 0) return null;
                window = settings.UntransfusedSpecimenValidityDays;
                why = $"lab's {window}-day validity window for a patient with no recent transfusion or pregnancy";
            }
            var lastValid = collected.Value.Date.AddDays(window);
            if (now.Date <= lastValid) return null;
            var age = (now.Date - collected.Value.Date).Days;
            return $"Specimen {s.AccessionNumber} was {basis} {collected.Value:yyyy-MM-dd} and is {age} day(s) old, past the {why} " +
                   $"(last valid day {lastValid:yyyy-MM-dd}). Collect a new specimen for antibody testing and crossmatch. Not an order.";
        }
    }

    // ── #19 Critical-result calls ───────────────────────────────────────────

    /// <summary>
    /// Critical-result call log (#19): the new clinically significant antibodies of a confirmed
    /// identification (in the lab's ACS list and not confirmed on an earlier specimen of the patient),
    /// and those not yet covered by a recorded call.
    /// </summary>
    public static class CriticalResultCalls
    {
        public static List<string> NewSignificantAntibodies(ISpecimenRepository db, Specimen s, LabSettings settings)
        {
            if (!s.HasFinalCall) return new List<string>();
            var significant = new HashSet<string>(settings.AcsAntigenList(), StringComparer.Ordinal);
            var earlier = PatientHistory.OtherSpecimens(db, s)
                .Where(o => string.CompareOrdinal(o.IdentifiedAt ?? o.CreatedDate, s.IdentifiedAt ?? s.CreatedDate) < 0);
            var known = PatientHistory.ConfirmedAntibodies(earlier).Select(p => p.Antibody).ToHashSet(StringComparer.Ordinal);
            return FinalAntibodyParser.Split(s.FinalAntibodies)
                .Select(PatientHistory.AntibodyKey).OfType<string>()
                .Where(k => significant.Contains(k[5..]) && !known.Contains(k))
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }

        public static List<string> Uncalled(IReadOnlyList<string> newAntibodies, IEnumerable<CriticalResultCall> calls)
        {
            var called = calls.SelectMany(c => FinalAntibodyParser.Split(c.Antibodies)).ToList();
            return newAntibodies.Where(a => !called.Any(c => RuleoutPolicy.SameAntibody(c, a))).ToList();
        }

        public static string Status(ISpecimenRepository db, IClinicalWorkupRepository workup, Specimen s, LabSettings settings)
        {
            var calls = workup.GetCriticalResultCalls(s.AccessionNumber);
            var fresh = NewSignificantAntibodies(db, s, settings);
            var uncalled = Uncalled(fresh, calls);
            var lines = calls.Select(c => c.Display).ToList();
            if (uncalled.Count > 0)
                lines.Insert(0, $"Not yet called: new clinically significant {string.Join(", ", uncalled)}. Record who was notified, when, and the read-back.");
            else if (fresh.Count > 0 && calls.Count > 0)
                lines.Insert(0, "Every new clinically significant antibody has a recorded call.");
            return lines.Count == 0 ? "No critical result to call." : string.Join(Environment.NewLine, lines);
        }

        /// <summary>Worklist items: identifications confirmed within the look-back with uncalled new antibodies.</summary>
        public static List<WorklistItem> WorklistItems(DatabaseService db, IReadOnlyList<Specimen> specimens, LabSettings settings, DateTime now)
        {
            var items = new List<WorklistItem>();
            if (settings.CriticalCallLookbackDays <= 0) return items;
            var since = now.Date.AddDays(-settings.CriticalCallLookbackDays).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var candidates = specimens.Where(s => s.HasFinalCall && !s.IsCancelled &&
                                                  string.CompareOrdinal(s.IdentifiedAt ?? "", since) >= 0).ToList();
            if (candidates.Count == 0) return items;
            var calls = db.GetAllCriticalResultCalls().ToLookup(c => c.SpecimenId, StringComparer.Ordinal);
            foreach (var s in candidates)
            {
                var uncalled = Uncalled(NewSignificantAntibodies(db, s, settings), calls[s.AccessionNumber]);
                if (uncalled.Count == 0) continue;
                items.Add(new WorklistItem
                {
                    Kind = WorklistKind.UncalledCriticalResult,
                    KindLabel = "Critical result",
                    Title = s.AccessionNumber,
                    Detail = $"New clinically significant {string.Join(", ", uncalled)} confirmed {s.IdentifiedAt} by {s.IdentifiedBy ?? "—"}; " +
                             "no critical-result call is recorded. Notify per the lab's protocol and record the call (Specimens > Clinical workup).",
                    UrgencyLabel = "Call",
                    SortOrder = 1,
                    AccessionNumber = s.AccessionNumber,
                    TargetTab = "Specimens",
                });
            }
            return items;
        }
    }

    // ── #16 Second-technologist grid review ─────────────────────────────────

    /// <summary>Thrown when the lab requires a second-technologist grid review and the current grid is not verified.</summary>
    public sealed class GridReviewRequiredException : InvalidOperationException
    {
        public GridReviewRequiredException(string message) : base(message) { }
    }

    /// <summary>The current second-review state of a specimen's grid.</summary>
    public sealed class GridReviewStatus
    {
        public bool Required { get; init; }
        public GridReview? Latest { get; init; }
        /// <summary>True when the latest review verified exactly the current grid.</summary>
        public bool IsCurrent { get; init; }
        /// <summary>Grades changed since the latest review ("run|cell|phase: old → new").</summary>
        public List<string> ChangedSinceReview { get; init; } = new();
        public string Text { get; init; } = string.Empty;
    }

    /// <summary>One graded cell and phase for the review dialog.</summary>
    public sealed class GridReviewRow : System.ComponentModel.INotifyPropertyChanged
    {
        public string Key { get; init; } = string.Empty;
        public string Run { get; init; } = string.Empty;
        public string Cell { get; init; } = string.Empty;
        public string Phase { get; init; } = string.Empty;
        public string Entered { get; init; } = string.Empty;
        /// <summary>Grade changed since the last review (highlighted).</summary>
        public bool ChangedSinceReview { get; init; }
        private string _secondReading = string.Empty;
        /// <summary>The reviewer's own reading; blank means "agrees".</summary>
        public string SecondReading
        {
            get => _secondReading;
            set
            {
                _secondReading = value ?? string.Empty;
                PropertyChanged?.Invoke(this, new(nameof(SecondReading)));
                PropertyChanged?.Invoke(this, new(nameof(IsDiscrepant)));
                PropertyChanged?.Invoke(this, new(nameof(DiscrepancyText)));
            }
        }
        public bool IsDiscrepant => SecondReading.Trim().Length > 0 &&
                                    !string.Equals(ReactionGrade.Normalize(SecondReading.Trim()), ReactionGrade.Normalize(Entered), StringComparison.Ordinal);
        public string DiscrepancyText => IsDiscrepant ? $"Discrepancy: entered {Entered}, second reading {SecondReading.Trim()}" : string.Empty;
        public string ChangedText => ChangedSinceReview ? "Changed since last review" : string.Empty;
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    /// <summary>
    /// Second-technologist review of the reaction grid (#16): a canonical snapshot and hash of every
    /// stored grade, who entered grades (from the audit log), the review status, and the gate used at
    /// confirmation when the lab requires the review.
    /// </summary>
    public static class GridReviewService
    {
        public static readonly IReadOnlyList<string> GradeActions = new[] { "save_reaction", "clear_reactions" };

        /// <summary>One "runId run label|cell|phase=grade" line per stored grade, in a stable order.</summary>
        public static List<string> Snapshot(IReactionRepository db, string accession)
        {
            var lines = new List<string>();
            foreach (var run in db.GetAllSpecimenRuns(accession).OrderBy(r => r.RunId))
            {
                var runKey = $"{run.RunId.ToString(CultureInfo.InvariantCulture)} {run.PanelName} {run.DisplayLabel}".Trim();
                foreach (var rxn in db.GetReactions(run.RunId).OrderBy(r => r.CellNumber, StringComparer.OrdinalIgnoreCase))
                {
                    foreach (var (phase, value) in Phases(rxn))
                        lines.Add($"{runKey}|{rxn.CellNumber}|{phase}={(value ?? "NT").Trim()}");
                }
            }
            return lines;
        }

        private static IEnumerable<(string Phase, string Value)> Phases(Reaction rxn)
        {
            yield return ("IS", rxn.IS);
            yield return ("37", rxn.C37);
            yield return ("AHG", rxn.AHG);
            yield return ("CC", rxn.CC);
            foreach (var kv in rxn.ExtraPhases.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                yield return (kv.Key, kv.Value);
        }

        public static string Hash(IEnumerable<string> snapshot)
        {
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", snapshot)));
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }

        /// <summary>Logins that entered or cleared grades on the specimen (audit log).</summary>
        public static List<string> GradeEnteredBy(IAuditLog audit, string accession) =>
            audit.GetAuditEventsForEntity("specimen", accession)
                .Where(e => GradeActions.Contains(e.Action, StringComparer.Ordinal))
                .Select(e => e.Operator)
                .Where(o => !string.IsNullOrWhiteSpace(o))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

        /// <summary>Differences between a stored snapshot and the current grid.</summary>
        public static List<string> Compare(IEnumerable<string> before, IEnumerable<string> now)
        {
            static Dictionary<string, string> Map(IEnumerable<string> lines) => lines
                .Select(l => (Key: l[..Math.Max(0, l.LastIndexOf('='))], Value: l[(l.LastIndexOf('=') + 1)..]))
                .Where(x => x.Key.Length > 0)
                .GroupBy(x => x.Key, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.Ordinal);
            var a = Map(before);
            var b = Map(now);
            var changes = new List<string>();
            foreach (var key in a.Keys.Union(b.Keys, StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal))
            {
                a.TryGetValue(key, out var old);
                b.TryGetValue(key, out var cur);
                if (!string.Equals(old, cur, StringComparison.Ordinal))
                    changes.Add($"{key}: {old ?? "(none)"} → {cur ?? "(removed)"}");
            }
            return changes;
        }

        public static GridReviewStatus Status(DatabaseService db, string accession, LabSettings settings)
        {
            var latest = db.GetGridReviews(accession).LastOrDefault();
            var current = Snapshot(db, accession);
            var hash = Hash(current);
            var isCurrent = latest is { IsVerified: true } && latest.GridHash == hash;
            var changed = latest == null || latest.GridHash == hash
                ? new List<string>()
                : Compare(latest.GridSnapshot.Split('\n', StringSplitOptions.RemoveEmptyEntries), current);
            string text;
            if (latest == null)
                text = settings.RequireGridReview
                    ? "Second-technologist review of the grid: REQUIRED, not yet done. Confirmation is blocked until a different technologist verifies the grid."
                    : "Second-technologist review of the grid: not done (optional in this lab).";
            else if (isCurrent)
                text = $"Grid verified by {latest.ReviewedBy} on {latest.ReviewedAt} (second-technologist review).";
            else if (latest.IsVerified)
                text = $"Grid verified by {latest.ReviewedBy} on {latest.ReviewedAt}, but {changed.Count} grade(s) changed since: review again." +
                       (settings.RequireGridReview ? " Confirmation is blocked until then." : "");
            else
                text = $"Grid review by {latest.ReviewedBy} on {latest.ReviewedAt} found discrepancies: " +
                       latest.Discrepancies.Replace("\n", "; ") + ". Correct the grid and review again." +
                       (settings.RequireGridReview ? " Confirmation is blocked until then." : "");
            return new GridReviewStatus { Required = settings.RequireGridReview, Latest = latest, IsCurrent = isCurrent, ChangedSinceReview = changed, Text = text };
        }

        /// <summary>
        /// Refuses a confirmation when the lab requires a second review and the current grid has not
        /// been verified (no review, a discrepant review, or grades changed since the review).
        /// </summary>
        public static void EnsureVerifiedForConfirmation(DatabaseService db, string accession, LabSettings settings)
        {
            if (!settings.RequireGridReview) return;
            var status = Status(db, accession, settings);
            if (!status.IsCurrent)
                throw new GridReviewRequiredException(status.Text);
        }

        /// <summary>The graded cells and phases of the current grid, for the review dialog.</summary>
        public static List<GridReviewRow> Rows(DatabaseService db, string accession)
        {
            var latest = db.GetGridReviews(accession).LastOrDefault();
            var changedKeys = new HashSet<string>(StringComparer.Ordinal);
            if (latest != null)
                foreach (var change in Compare(latest.GridSnapshot.Split('\n', StringSplitOptions.RemoveEmptyEntries), Snapshot(db, accession)))
                    changedKeys.Add(change[..change.LastIndexOf(": ", StringComparison.Ordinal)]);
            var rows = new List<GridReviewRow>();
            foreach (var run in db.GetAllSpecimenRuns(accession).OrderBy(r => r.RunId))
            {
                var runKey = $"{run.RunId.ToString(CultureInfo.InvariantCulture)} {run.PanelName} {run.DisplayLabel}".Trim();
                foreach (var rxn in db.GetReactions(run.RunId).OrderBy(r => r.CellNumber, StringComparer.OrdinalIgnoreCase))
                    foreach (var (phase, value) in Phases(rxn))
                    {
                        var v = (value ?? "NT").Trim();
                        if (v.Length == 0 || ReactionGrade.Normalize(v) == ReactionGrade.NotTested) continue;
                        var key = $"{runKey}|{rxn.CellNumber}|{phase}";
                        rows.Add(new GridReviewRow
                        {
                            Key = key,
                            Run = $"{run.PanelName} ({run.DisplayLabel})",
                            Cell = rxn.CellNumber,
                            Phase = phase,
                            Entered = v,
                            ChangedSinceReview = changedKeys.Contains(key),
                        });
                    }
            }
            return rows;
        }
    }

    // ── Summary for the Specimens tab and reports ───────────────────────────

    /// <summary>
    /// Everything the clinical workflow adds to a specimen, as labeled lines for the Specimens tab and
    /// the clinical report: antibody history, transfusion requirements, medications and RhIG, specimen
    /// age, warm-autoantibody plan and aliquots, eluate interpretation, critical calls and grid review.
    /// </summary>
    public static class ClinicalWorkupSummary
    {
        public static List<string> Lines(DatabaseService db, Specimen s, LabSettings settings, DateTime now)
        {
            var lines = new List<string>();
            if (SpecimenAgeCheck.Warning(s, settings, now) is string age) lines.Add("SPECIMEN AGE: " + age);
            var history = AntibodyHistoryCard.For(db, s, settings.EvanescentAntigenList());
            lines.Add("Antibody history: " + (history.Count == 0 ? "no antibody confirmed for this patient." : string.Join("; ", history.Select(h => h.Display))));
            lines.Add("Transfusion requirements: " + TransfusionRequirementList.Summary(TransfusionRequirementList.For(db, s, settings)) + " (review list, not an order)");
            var medication = db.GetPatientMedication(s.Mrn);
            if (medication?.AntiCd38 == true) lines.Add("Medication: " + medication.Display);
            var doses = db.GetRhigDoses(s.Mrn);
            if (doses.Count > 0)
                lines.Add("RhIG: " + string.Join("; ", doses.Select(d => $"{d.DoseDate} {d.DoseDisplay}")));
            var (plan, aliquots) = WarmAutoWorkup.ForSpecimen(db, s, settings);
            if (plan.Applies) lines.Add("Warm autoantibody: " + plan.Text);
            foreach (var a in aliquots) lines.Add("Adsorbed aliquot: " + a.Text);
            foreach (var e in EluateInterpretation.ForSpecimen(db, s, settings)) lines.Add("Eluate: " + e.Evidence);
            if (s.HasFinalCall || db.GetCriticalResultCalls(s.AccessionNumber).Count > 0)
                lines.Add("Critical-result calls: " + CriticalResultCalls.Status(db, db, s, settings).Replace(Environment.NewLine, "; "));
            if (settings.RequireGridReview || db.GetGridReviews(s.AccessionNumber).Count > 0)
                lines.Add(GridReviewService.Status(db, s.AccessionNumber, settings).Text);
            return lines;
        }
    }
}
