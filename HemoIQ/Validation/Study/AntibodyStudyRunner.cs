using System.Text;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Validation.Study;

public enum StudyVerdict { Correct, Partial, Miss }

public sealed class StudyOutcome
{
    public StudyScenario Scenario { get; init; } = null!;
    public StudyVerdict Verdict { get; set; }
    public List<string> Suspected { get; init; } = new();
    public List<string> Confirmed { get; init; } = new();
    /// <summary>Antibodies meeting 3+3 whose multiple-antibody separation criterion falls short.</summary>
    public List<string> Unseparated { get; init; } = new();
    public List<string> FalselyRuledOut { get; init; } = new();
    public List<string> NotFound { get; init; } = new();
    public List<string> Outranking { get; init; } = new();
    public List<string> NotExcluded { get; init; } = new();
    public List<string> Problems { get; init; } = new();
    public List<string> Patterns { get; init; } = new();
    public List<string> PhaseOnly { get; init; } = new();
    public List<string> SecondPass { get; init; } = new();
    public string? Leading { get; set; }
    public List<string> RuleoutCells { get; init; } = new();
    public string Reason { get; set; } = string.Empty;
}

/// <summary>
/// Builds the study database (panels, specimens, reactions), runs the real analyzer on
/// every scenario, scores the result against the expected antibodies, and checks that
/// everything reads back the same from a freshly opened database.
/// </summary>
public static class AntibodyStudyRunner
{
    private static readonly string[] Ladder = { "0", "w+", "1+", "2+", "3+", "4+" };

    public static string SpecimenId(StudyScenario s) => "STUDY-" + s.Id;

    /// <summary>A run token: panel key plus cell or serum treatment ("A", "A:Ficin", "A:Prewarm").</summary>
    public sealed record StudyRun(string Token, string PanelKey, CellTreatment Cell, SerumTreatment Serum)
    {
        public static StudyRun Parse(string token)
        {
            var parts = token.Split(':');
            var (cell, serum) = parts.Length < 2 ? (CellTreatment.None, SerumTreatment.None) : parts[1] switch
            {
                "Ficin" => (CellTreatment.Ficin, SerumTreatment.None),
                "Papain" => (CellTreatment.Papain, SerumTreatment.None),
                "DTT" => (CellTreatment.DTT, SerumTreatment.None),
                "Prewarm" => (CellTreatment.None, SerumTreatment.Prewarmed),
                "AutoAdsorb" => (CellTreatment.None, SerumTreatment.AutoAdsorption),
                _ => throw new ArgumentException("Unknown treatment " + parts[1]),
            };
            return new StudyRun(token, parts[0], cell, serum);
        }

        public StudyPanels.PanelSpec Panel => StudyPanels.All.First(p => p.Key == PanelKey);
    }

    public sealed class StudyBuild
    {
        public Dictionary<string, int> PanelIds { get; } = new();
        public Dictionary<(string Specimen, string Token), int> RunIds { get; } = new();
    }

    public static StudyBuild BuildDatabase(DatabaseService db, IEnumerable<StudyScenario> scenarios)
    {
        var build = new StudyBuild();
        foreach (var p in StudyPanels.All)
            build.PanelIds[p.Key] = StudyPanels.Create(db, p);
        foreach (var s in scenarios)
        {
            var sid = SpecimenId(s);
            var autoPositive = s.Antibodies.Any(a => a.Antigen == StudyAb.WarmAuto);
            db.AddSpecimen(sid, s.SpecimenType, DateTime.Now.AddDays(3).ToString("yyyy-MM-dd"),
                notes: $"{s.Title}. {s.ClinicalNote}", phenotype: s.Phenotype, previousAntibodies: s.History,
                datResult: autoPositive ? "Positive" : "Negative");
            var linked = new HashSet<int>();
            foreach (var token in s.Panels)
            {
                var run = StudyRun.Parse(token);
                var panelId = build.PanelIds[run.PanelKey];
                if (linked.Add(panelId)) db.LinkSpecimenPanel(sid, panelId);
                var runId = db.AddPanelRun(sid, panelId, run.Cell, run.Serum, run.Token);
                build.RunIds[(sid, token)] = runId;
                foreach (var cell in db.GetPanelCells(panelId))
                {
                    var g = React(cell.CellNumber, AntigensOrNull(CellSpecOf(run.Panel, cell.CellNumber)), s.Antibodies, run);
                    db.SaveReaction(runId, cell.CellNumber, g.IS, g.C37, g.AHG, g.CC);
                }
            }
        }
        return build;
    }

    /// <summary>The spec of a panel cell; the autocontrol ("AC") gets an all-negative spec.</summary>
    private static StudyPanels.CellSpec? CellSpecOf(StudyPanels.PanelSpec panel, string cellNumber) =>
        cellNumber == "AC" ? null : panel.Cells[int.Parse(cellNumber) - 1];

    // Textbook treatment effects (AABB Technical Manual), kept independent of the app's own table.
    private static readonly HashSet<string> EnzymeDestroyed = new() { "M", "N", "Fya", "Fyb", "Xga" };
    private static readonly HashSet<string> EnzymeWeakened = new() { "S", "s" };
    private static readonly HashSet<string> EnzymeEnhanced = new() { "D", "C", "c", "E", "e", "f", "Cw", "V", "Jka", "Jkb", "Lea", "Leb", "P1" };
    private static readonly HashSet<string> DttDestroyed = new() { "K", "k", "Kpa", "Kpb", "Jsa", "Jsb", "Lua", "Lub" };

    /// <summary>
    /// The grades a cell gives with the scenario's antibodies (strongest per phase) on one run.
    /// <paramref name="antigens"/> is null-safe: the autocontrol carries no antigen.
    /// </summary>
    public static (string IS, string C37, string AHG, string CC) React(
        string cellNumber, Dictionary<string, string>? antigens, IEnumerable<StudyAb> abs, StudyRun run)
    {
        bool isAc = cellNumber == "AC";
        bool enzyme = run.Cell is CellTreatment.Ficin or CellTreatment.Papain;
        bool prewarm = run.Serum == SerumTreatment.Prewarmed;
        int isG = 0, c37G = 0, ahgG = 0;
        foreach (var ab in abs)
        {
            int grade;
            if (ab.IsPanSpecific)
            {
                if (ab.Antigen is StudyAb.Htla or StudyAb.HtlaEnzymeSensitive or StudyAb.Dara && isAc) continue;
                if (ab.Antigen == StudyAb.Dara && run.Cell == CellTreatment.DTT) continue;
                // Autoadsorption removes the autoantibody; ficin and papain destroy Ch/Rg.
                if (ab.Antigen == StudyAb.WarmAuto && run.Serum == SerumTreatment.AutoAdsorption) continue;
                if (ab.Antigen == StudyAb.HtlaEnzymeSensitive && enzyme) continue;
                grade = ab.Antigen is StudyAb.Htla or StudyAb.HtlaEnzymeSensitive && !isAc && int.Parse(cellNumber) % 2 == 0
                    ? Rank(ab.Het ?? ab.Homo) : Rank(ab.Homo);
            }
            else
            {
                if (isAc || antigens == null || antigens[ab.Antigen] != "+") continue;
                grade = Rank(ab.Het != null && !Homozygous(antigens, ab.Antigen) ? ab.Het : ab.Homo);
                if (enzyme && EnzymeDestroyed.Contains(ab.Antigen)) continue;
                if (enzyme && EnzymeWeakened.Contains(ab.Antigen)) grade -= 2;
                if (enzyme && EnzymeEnhanced.Contains(ab.Antigen) && grade > 0) grade = Math.Min(5, grade + 1);
                if (enzyme && EnzymeEnhanced.Contains(ab.Antigen) && grade == 0 && ab.Het != null) grade = 1;
                if (run.Cell == CellTreatment.DTT && DttDestroyed.Contains(ab.Antigen)) continue;
            }
            if (grade <= 0) continue;
            switch (ab.Class)
            {
                case AbClass.IgG:
                    ahgG = Math.Max(ahgG, grade);
                    break;
                case AbClass.IgG37:
                    c37G = Math.Max(c37G, Math.Max(1, grade - 1));
                    ahgG = Math.Max(ahgG, grade);
                    break;
                case AbClass.IgM:
                    if (prewarm) break;
                    isG = Math.Max(isG, grade);
                    c37G = Math.Max(c37G, Math.Max(0, grade - 2));
                    break;
                case AbClass.IgMIgG:
                    ahgG = Math.Max(ahgG, Math.Max(1, grade - 1));
                    if (prewarm) break;
                    isG = Math.Max(isG, grade);
                    c37G = Math.Max(c37G, Math.Max(1, grade - 1));
                    break;
            }
        }
        var cc = ahgG == 0 ? "2+" : "NT";
        return (Ladder[isG], Ladder[c37G], Ladder[ahgG], cc);
    }

    private static Dictionary<string, string>? AntigensOrNull(StudyPanels.CellSpec? spec) =>
        spec == null ? null : StudyPanels.Antigens(spec);

    private static bool Homozygous(Dictionary<string, string> antigens, string antigen) =>
        !AntigenConstants.AntitheticalPairs.TryGetValue(antigen, out var partner)
        || !antigens.TryGetValue(partner, out var v) || v == "-";

    private static int Rank(string grade) => Array.IndexOf(Ladder, grade) is var i && i >= 0 ? i : 0;

    public static StudyOutcome Score(StudyScenario s, AnalysisResult r)
    {
        // Score against the settings the analysis itself used, not whatever is current now.
        var settings = r.SettingsUsed ?? AppSettings.Current.Clone();
        double ScoreOf(string ab) =>
            r.SuspectedStatistics.TryGetValue(ab, out var st) ? st.CombinedScore
            : r.Suspected.TryGetValue(ab, out var p) ? p : 0;

        var o = new StudyOutcome
        {
            Scenario = s,
            Suspected = r.Suspected.OrderByDescending(kv => ScoreOf(kv.Key)).ThenBy(kv => kv.Key)
                .Select(kv => $"{kv.Key} {ScoreOf(kv.Key):0.00}").ToList(),
            Confirmed = r.SuspectedStatistics.Where(kv => kv.Value.MeetsIdentificationRule)
                .Select(kv => kv.Key).OrderBy(k => k).ToList(),
            Unseparated = r.SeparationEvaluations.Where(e => !e.MeetsCriterion).Select(e => e.Antibody).ToList(),
        };
        o.Patterns.AddRange(r.ReactionPatterns.Select(p => p.Kind).Distinct());
        o.SecondPass.AddRange(r.ResidualFindings.Select(f => f.Antibody));
        o.Leading = r.Suspected.Where(kv => !r.ResidualFindings.Any(f => f.Antibody == kv.Key))
            .OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => kv.Key).FirstOrDefault();
        bool patternFound = s.ExpectedPattern != null && o.Patterns.Contains(s.ExpectedPattern);
        var acs = settings.AcsAntigenList().Select(a => "anti-" + a).ToHashSet();
        o.NotExcluded.AddRange(acs
            .Where(ab => !r.RuledOut.ContainsKey(ab) && !s.Expected.Contains(ab) && !r.Suspected.ContainsKey(ab))
            .OrderBy(a => a));

        if (s.Expected.Length == 0 && s.ExpectedPattern != null)
        {
            var falseAllo = o.Confirmed.ToList();
            o.Verdict = !patternFound ? StudyVerdict.Miss
                : falseAllo.Count > 0 ? StudyVerdict.Partial : StudyVerdict.Correct;
            if (!patternFound)
                o.Problems.Add($"{s.ExpectedPattern} pattern not reported");
            if (falseAllo.Count > 0)
                o.Problems.Add("alloantibody wrongly meets 3+3: " + string.Join(", ", falseAllo));
            if (!patternFound)
                o.Reason = $"Reported patterns: {(o.Patterns.Count == 0 ? "none" : string.Join(", ", o.Patterns))}; the {s.ExpectedPattern} classifier did not fire for this reaction picture";
            return o;
        }
        if (s.Expected.Length == 0)
        {
            o.Verdict = r.Suspected.Count == 0 ? StudyVerdict.Correct : StudyVerdict.Miss;
            if (r.Suspected.Count > 0)
                o.Reason = "Antibody suspected on an all-negative panel: " + string.Join(", ", r.Suspected.Keys);
            return o;
        }

        foreach (var ab in s.Expected)
        {
            if (r.RuledOut.ContainsKey(ab))
            {
                o.FalselyRuledOut.Add(ab);
                if (r.DetailedRuleouts.TryGetValue(ab, out var cells))
                    o.RuleoutCells.Add($"{ab} on " + string.Join(", ", cells.Select(c =>
                        $"run '{c.RunLabel}' cell {c.CellNumber} ({c.IS}/{c.C37}/{c.AHG})")));
            }
            if (!r.Suspected.ContainsKey(ab)) o.NotFound.Add(ab);
        }
        var weakestExpected = s.Expected.Where(r.Suspected.ContainsKey).Select(ScoreOf).DefaultIfEmpty(1).Min();
        o.Outranking.AddRange(r.Suspected.Keys
            .Where(ab => !s.Expected.Contains(ab) && ScoreOf(ab) > weakestExpected)
            .OrderBy(a => a));
        var unconfirmed = s.Expected.Where(ab => r.Suspected.ContainsKey(ab) && !o.Confirmed.Contains(ab)).ToList();

        var phaseOnly = o.NotFound
            .Select(ab => (ab, phases: r.PhraseProbabilities
                .Where(ph => ph.Value.TryGetValue(ab, out var pp) && pp > settings.ProbabilityThreshold)
                .Select(ph => $"{ph.Key} {ph.Value[ab]:0.00}").ToList()))
            .Where(x => x.phases.Count > 0).ToList();
        foreach (var (ab, phases) in phaseOnly)
            o.PhaseOnly.Add($"{ab} ({string.Join(", ", phases)})");
        if (o.NotFound.Count > 0 && o.FalselyRuledOut.Count == 0 && phaseOnly.Count == o.NotFound.Count)
        {
            o.Verdict = StudyVerdict.Partial;
            o.Problems.Add("missing from the main list, found only in the phase-specific probabilities: " + string.Join(", ", o.PhaseOnly));
        }
        else if (o.NotFound.Count > 0 && o.FalselyRuledOut.Count == 0 && patternFound)
        {
            o.Verdict = StudyVerdict.Partial;
            o.Problems.Add($"not named, but the {s.ExpectedPattern} pattern was reported: " + string.Join(", ", o.NotFound));
        }
        else if (o.NotFound.Count > 0 || o.FalselyRuledOut.Count > 0)
        {
            o.Verdict = StudyVerdict.Miss;
            if (o.FalselyRuledOut.Count > 0)
                o.Problems.Add("ruled out although present: " + string.Join(", ", o.FalselyRuledOut));
            if (o.NotFound.Count > 0)
                o.Problems.Add("not suspected: " + string.Join(", ", o.NotFound));
        }
        else if (o.Outranking.Count > 0 || unconfirmed.Count > 0)
        {
            o.Verdict = StudyVerdict.Partial;
            if (o.Outranking.Count > 0)
                o.Problems.Add("ranked above the true antibody: " + string.Join(", ", o.Outranking));
            if (unconfirmed.Count > 0)
                o.Problems.Add("found but does not meet the 3+3 rule: " + string.Join(", ", unconfirmed.Select(ab =>
                    r.SuspectedStatistics.TryGetValue(ab, out var st) && st.NotMetReason.Length > 0
                        ? $"{ab} (app: {st.NotMetReason})" : ab)));
        }
        else if (s.ExpectedPattern != null && !patternFound)
        {
            o.Verdict = StudyVerdict.Partial;
            o.Problems.Add($"antibodies found, but the {s.ExpectedPattern} pattern was not reported");
        }
        else
        {
            o.Verdict = StudyVerdict.Correct;
        }
        o.Reason = ProbableReason(s, o, unconfirmed);
        return o;
    }

    /// <summary>The scenario's untreated test cells: (antigen values, reactive?) for every cell on its panels.</summary>
    private static List<(Dictionary<string, string> Ag, bool Reactive)> TestCells(StudyScenario s)
    {
        var runs = s.Panels.Select(StudyRun.Parse).ToList();
        var plain = runs.Where(r => r.Cell == CellTreatment.None && r.Serum == SerumTreatment.None).ToList();
        if (plain.Count == 0) plain = runs;
        return plain.SelectMany(run => run.Panel.Cells.Select((spec, i) =>
        {
            var ag = StudyPanels.Antigens(spec);
            var g = React((i + 1).ToString(), ag, s.Antibodies, run);
            return (ag, g.IS != "0" || g.C37 != "0" || g.AHG != "0");
        })).ToList();
    }

    /// <summary>A probable reason for a miss or partial, from the panel cells and the other antibodies.</summary>
    public static string ProbableReason(StudyScenario s, StudyOutcome o, List<string> unconfirmed)
    {
        var cells = TestCells(s);
        var reasons = new List<string>();
        string Ag(string ab) => ab["anti-".Length..];
        foreach (var ab in o.NotFound.Concat(unconfirmed).Distinct().Except(o.FalselyRuledOut))
        {
            var ag = Ag(ab);
            int pos = cells.Count(c => c.Ag[ag] == "+");
            int neg = cells.Count - pos;
            var others = s.Expected.Where(e => e != ab).Select(Ag).ToList();
            var isolated = cells.Count(c => c.Ag[ag] == "+" && others.All(x => c.Ag[x] == "-"));
            var explainedElsewhere = cells.Count(c => c.Reactive && c.Ag[ag] == "-");
            var pan = s.Antibodies.FirstOrDefault(a => a.IsPanSpecific);
            if (pan != null && o.NotFound.Contains(ab))
                reasons.Add($"{ab}: masked by a {(pan.Antigen == StudyAb.WarmAuto ? "warm autoantibody" : pan.Antigen == StudyAb.ColdAuto ? "cold autoantibody" : pan.Antigen == StudyAb.Dara ? "daratumumab (anti-CD38)" : "HTLA antibody")} reacting with every cell; {(pan.Antigen == StudyAb.Dara ? "only the DTT-treated run shows it, and the analyzer still scores it on the panreactive untreated run" : "an adsorbed (or prewarmed) aliquot is needed to see it")}");
            else if (neg == 0)
                reasons.Add($"{ab}: no {ag}-negative cell on the panel(s), so the pattern is panreactive and no specificity can be scored (needs selected {ag}-negative cells)");
            else if (o.NotFound.Contains(ab) && others.Count > 0 && isolated == 0)
                reasons.Add($"{ab}: masked; every {ag}+ cell also carries {string.Join("/", others)}, so its reactivity is fully explained by the other antibody (needs {ag}+ cells negative for {string.Join("/", others)}, or patient phenotype)");
            else if (o.NotFound.Contains(ab) && explainedElsewhere > 0)
            {
                var lead = o.Leading;
                var remaining = lead == null ? 0 : cells.Count(c => c.Ag.TryGetValue(lead[5..], out var v) && v == "-");
                reasons.Add(lead == null
                    ? $"{ab}: nothing scored high enough to lead, so the second pass had no starting point ({explainedElsewhere} reactive {ag}-negative cells from {string.Join("/", others)})"
                    : !s.Expected.Contains(lead)
                        ? $"{ab}: the leading suspect {lead} is not present (its antigen tracks the true ones), so the second pass set aside the wrong cells"
                        : remaining < 4
                            ? $"{ab}: once {lead} is set aside only {remaining} cell(s) remain, too few for the second pass to score {ag}"
                            : $"{ab}: {explainedElsewhere} reactive {ag}-negative cells come from {string.Join("/", others)}; after {lead} was set aside the {remaining} remaining cells did not single out {ag} ({isolated} carry it alone)");
            }
            else if (pos < 3)
                reasons.Add($"{ab}: only {pos} {ag}+ cell(s) on the panel(s); 3+3 needs selected {ag}+ cells (panel limitation, flagged Incomplete as it should be)");
            else if (neg < 3 || cells.Count(c => c.Ag[ag] == "-" && !c.Reactive) < 3)
                reasons.Add($"{ab}: fewer than 3 nonreactive {ag}-negative cells ({cells.Count(c => c.Ag[ag] == "-" && !c.Reactive)}); 3+3 needs selected {ag}-negative cells (panel limitation)");
            else
                reasons.Add($"{ab}: {pos} {ag}+ / {neg} {ag}- cells; reactive {ag}+ cells partly counted against it by another antibody");
        }
        foreach (var ab in o.Outranking)
        {
            var ag = Ag(ab);
            var reactive = cells.Where(c => c.Reactive).ToList();
            reasons.Add($"{ab}: {ag} is on {reactive.Count(c => c.Ag[ag] == "+")} of {reactive.Count} reactive cells, co-inherited with the true antigens; the analyzer does not weigh antigen frequency or haplotype linkage");
        }
        foreach (var ab in o.FalselyRuledOut)
        {
            var where = o.RuleoutCells.FirstOrDefault(x => x.StartsWith(ab + " ")) ?? ab;
            var prewarmed = s.Panels.Any(t => t.EndsWith(":Prewarm"));
            reasons.Add(prewarmed
                ? $"FALSE RULE-OUT: {where}. Prewarming removes cold (IgM) reactivity, so a nonreactive cell in the prewarmed run cannot exclude a cold antibody; the analyzer counts it as a rule-out anyway"
                : $"FALSE RULE-OUT: {where}. Check dosage and treatment on those cells");
        }
        return string.Join(" ", reasons);
    }

    /// <summary>
    /// Reopens the database and checks that panels, reactions and the stored analysis read back
    /// as written, and that analysis of the reloaded data gives the same answer. Returns problems.
    /// </summary>
    public static List<string> VerifyPersistence(
        string dbPath, IReadOnlyList<StudyScenario> scenarios,
        IReadOnlyDictionary<string, AnalysisResult> before, StudyBuild build) =>
        VerifyPersistence(() => new DatabaseService(dbPath), scenarios, before, build);

    /// <inheritdoc cref="VerifyPersistence(string, IReadOnlyList{StudyScenario}, IReadOnlyDictionary{string, AnalysisResult}, StudyBuild)"/>
    public static List<string> VerifyPersistence(
        Func<DatabaseService> reopen, IReadOnlyList<StudyScenario> scenarios,
        IReadOnlyDictionary<string, AnalysisResult> before, StudyBuild build)
    {
        var problems = new List<string>();
        using var db = reopen();
        var analyzer = new AntibodyAnalyzer(db);
        foreach (var spec in StudyPanels.All)
        {
            var cells = db.GetPanelCells(build.PanelIds[spec.Key]).Where(c => c.CellNumber != "AC")
                .OrderBy(c => int.Parse(c.CellNumber)).ToList();
            if (cells.Count != spec.Cells.Length)
            {
                problems.Add($"Panel {spec.Key}: {cells.Count} cells read back, {spec.Cells.Length} written");
                continue;
            }
            for (int i = 0; i < cells.Count; i++)
                foreach (var (ag, value) in StudyPanels.Antigens(spec.Cells[i]))
                    if (cells[i].GetAntigen(ag) != value)
                        problems.Add($"Panel {spec.Key} cell {i + 1} {ag}: read {cells[i].GetAntigen(ag)}, wrote {value}");
        }

        foreach (var s in scenarios)
        {
            var sid = SpecimenId(s);
            var specimen = db.GetSpecimen(sid);
            if (specimen == null) { problems.Add($"{sid}: specimen missing after reopen"); continue; }
            if (specimen.Type != s.SpecimenType || (specimen.PreviousAntibodies ?? "") != (s.History ?? ""))
                problems.Add($"{sid}: specimen type or antibody history not read back as written");
            if ((specimen.Phenotype ?? "") != (s.Phenotype ?? ""))
                problems.Add($"{sid}: phenotype read back \"{specimen.Phenotype}\", wrote \"{s.Phenotype}\"");
            var reactions = db.GetAllSpecimenReactions(sid);
            var runs = db.GetAllSpecimenRuns(sid);
            if (runs.Count != s.Panels.Length)
                problems.Add($"{sid}: {runs.Count} runs read back, {s.Panels.Length} written");
            foreach (var token in s.Panels)
            {
                var run = StudyRun.Parse(token);
                var runId = build.RunIds[(sid, token)];
                var stored = runs.FirstOrDefault(x => x.RunId == runId);
                if (stored == null || stored.CellTreatment != run.Cell || stored.SerumTreatment != run.Serum)
                    problems.Add($"{sid} run {token}: treatment not read back as written");
                var rows = reactions.Where(x => x.RunId == runId).ToList();
                if (rows.Count != run.Panel.Cells.Length + 1)
                    problems.Add($"{sid} run {token}: {rows.Count} reactions read back, {run.Panel.Cells.Length + 1} written");
                foreach (var cell in db.GetPanelCells(build.PanelIds[run.PanelKey]))
                {
                    var want = React(cell.CellNumber, AntigensOrNull(CellSpecOf(run.Panel, cell.CellNumber)), s.Antibodies, run);
                    var got = rows.FirstOrDefault(x => x.CellNumber == cell.CellNumber);
                    if (got == null) { problems.Add($"{sid} run {token} cell {cell.CellNumber}: reaction missing"); continue; }
                    if (got.IS != want.IS || got.C37 != want.C37 || got.AHG != want.AHG || got.CC != want.CC)
                        problems.Add($"{sid} run {token} cell {cell.CellNumber}: read {got.IS}/{got.C37}/{got.AHG}/{got.CC}, wrote {want.IS}/{want.C37}/{want.AHG}/{want.CC}");
                }
            }

            var prior = before[sid];
            var storedAbs = db.GetSpecimenAntibodies(sid).Select(a => a.Antibody).OrderBy(a => a).ToList();
            var storedRo = db.GetSpecimenRuleouts(sid).Select(a => a.Antibody).OrderBy(a => a).ToList();
            if (!storedAbs.SequenceEqual(prior.Suspected.Keys.OrderBy(a => a)))
                problems.Add($"{sid}: stored suspected [{string.Join(", ", storedAbs)}] differ from analysis [{string.Join(", ", prior.Suspected.Keys)}]");
            if (!storedRo.SequenceEqual(prior.RuledOut.Keys.OrderBy(a => a)))
                problems.Add($"{sid}: stored rule-outs differ from analysis");

            // Re-analyze with the settings the first analysis used, so a Preferences change in
            // between (STUDY-B8-R04) cannot make the two differ.
            var again = analyzer.AnalyzeSpecimen(sid, updateDb: false, prior.SettingsUsed);
            if (!again.Suspected.Keys.OrderBy(a => a).SequenceEqual(prior.Suspected.Keys.OrderBy(a => a))
                || !again.RuledOut.Keys.OrderBy(a => a).SequenceEqual(prior.RuledOut.Keys.OrderBy(a => a)))
                problems.Add($"{sid}: analysis after reopen differs from the first analysis");
        }
        return problems;
    }

    public static string Report(IReadOnlyList<StudyOutcome> outcomes, IReadOnlyList<string> persistence, string dbPath)
    {
        int correct = outcomes.Count(o => o.Verdict == StudyVerdict.Correct);
        int partial = outcomes.Count(o => o.Verdict == StudyVerdict.Partial);
        int miss = outcomes.Count(o => o.Verdict == StudyVerdict.Miss);
        var sb = new StringBuilder();
        sb.AppendLine("# HemoIQ antibody identification study");
        sb.AppendLine();
        sb.AppendLine($"Run {DateTime.Now:yyyy-MM-dd HH:mm}. Database: `{dbPath}`");
        sb.AppendLine();
        sb.AppendLine($"**Score: {correct} / {outcomes.Count} correct** ({100.0 * correct / outcomes.Count:0}%), {partial} partial, {miss} missed.");
        sb.AppendLine();
        var extraConfirmed = outcomes
            .Select(o => (o, extra: o.Confirmed.Where(c => !o.Scenario.Expected.Contains(c)).ToList()))
            .Where(x => x.extra.Count > 0).ToList();
        var extraIdentified = extraConfirmed
            .Select(x => (x.o, extra: x.extra.Where(a => !x.o.Unseparated.Contains(a)).ToList()))
            .Where(x => x.extra.Count > 0).ToList();
        int falseRuleouts = outcomes.Count(o => o.FalselyRuledOut.Count > 0);
        var added = outcomes.SelectMany(o => o.SecondPass.Select(a => (o, a))).ToList();
        var wrongAdds = added.Where(x => !x.o.Scenario.Expected.Contains(x.a)).ToList();
        sb.AppendLine($"Second pass (reactivity the leading antibody cannot explain): added {added.Count} antibodies, " +
            $"{added.Count - wrongAdds.Count} present and {wrongAdds.Count} absent" +
            (wrongAdds.Count > 0 ? $" ({string.Join(", ", wrongAdds.Select(x => $"{x.a} in {x.o.Scenario.Id}"))})." : ".") );
        sb.AppendLine();
        sb.AppendLine($"False rule-outs of a present antibody: **{falseRuleouts}** scenario(s). " +
            $"Absent antibodies that still meet 3+3: **{extraConfirmed.Count}** scenario(s) " +
            $"({string.Join(", ", extraConfirmed.SelectMany(x => x.extra).GroupBy(a => a).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} ×{g.Count()}"))}). " +
            $"Of those, absent antibodies that also pass the separation criterion, so look fully identified: **{extraIdentified.Count}** scenario(s) " +
            $"({string.Join(", ", extraIdentified.SelectMany(x => x.extra).GroupBy(a => a).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} ×{g.Count()}"))}).");
        sb.AppendLine();
        foreach (var batch in outcomes.GroupBy(o => o.Scenario.Id.Split('-')[0]))
            sb.Append($"{batch.Key}: {batch.Count(o => o.Verdict == StudyVerdict.Correct)}/{batch.Count()} correct. ");
        sb.AppendLine();
        sb.AppendLine();
        var hard = outcomes.Where(o => o.Scenario.KnownLimit != null).ToList();
        if (hard.Count > 0)
        {
            sb.AppendLine("Hard cases the app cannot fully resolve from the runs given (scored as usual; the expected outcome is stated):");
            sb.AppendLine();
            foreach (var o in hard)
                sb.AppendLine($"- {o.Scenario.Id} {o.Scenario.Title}: **{o.Verdict}**. {o.Scenario.KnownLimit}");
            sb.AppendLine();
        }
        sb.AppendLine(persistence.Count == 0
            ? "Persistence: every panel, reaction and stored analysis read back unchanged after the database was closed and reopened, and re-analysis gave the same result."
            : $"Persistence: **{persistence.Count} problem(s)**: " + string.Join("; ", persistence.Take(20)));
        sb.AppendLine();
        sb.AppendLine("| # | Scenario | Runs | Expected | Verdict | HemoIQ suspected (score) | Meets 3+3 | Patterns | Problem | Probable reason |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|");
        foreach (var o in outcomes)
        {
            sb.AppendLine($"| {o.Scenario.Id} | {o.Scenario.Title} | {string.Join(" ", o.Scenario.Panels)} | {Join(o.Scenario.Expected.Concat(o.Scenario.ExpectedPattern is string ep ? new[] { ep + " pattern" } : Array.Empty<string>()))} | {o.Verdict} | " +
                $"{Join(o.Suspected)} | {Join(o.Confirmed)} | {Join(o.Patterns)} | {string.Join("; ", o.Problems)} | {o.Reason} |");
        }
        return sb.ToString();
    }

    private static string Join(IEnumerable<string> items)
    {
        var list = items.ToList();
        return list.Count == 0 ? "none" : string.Join(", ", list);
    }
}
