using System.Globalization;
using System.Text.Json;
using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>One past case analyzed with the current rules and with the proposed rules.</summary>
public sealed class RuleSandboxCase
{
    public string SpecimenId { get; init; } = string.Empty;
    public string CreatedDate { get; init; } = string.Empty;
    public string FinalId { get; init; } = string.Empty;
    public List<string> CurrentSuspected { get; init; } = new();
    public List<string> ProposedSuspected { get; init; } = new();
    public List<string> CurrentRuledOut { get; init; } = new();
    public List<string> ProposedRuledOut { get; init; } = new();
    /// <summary>Null without a confirmed final identification.</summary>
    public bool? CurrentAgreesWithFinal { get; init; }
    public bool? ProposedAgreesWithFinal { get; init; }

    public List<string> NewlyRuledOut => ProposedRuledOut.Except(CurrentRuledOut, StringComparer.Ordinal).ToList();
    public List<string> NoLongerRuledOut => CurrentRuledOut.Except(ProposedRuledOut, StringComparer.Ordinal).ToList();
    public List<string> NewlySuspected => ProposedSuspected.Except(CurrentSuspected, StringComparer.Ordinal).ToList();
    public List<string> NoLongerSuspected => CurrentSuspected.Except(ProposedSuspected, StringComparer.Ordinal).ToList();

    public bool Changed => NewlyRuledOut.Count + NoLongerRuledOut.Count + NewlySuspected.Count + NoLongerSuspected.Count > 0;
    /// <summary>True when the proposed rules rule out an antibody in the confirmed final identification.</summary>
    public bool RulesOutFinalId => FinalIdAntibodies(FinalId).Any(ab => ProposedRuledOut.Contains(ab, StringComparer.Ordinal));

    public string ChangeSummary
    {
        get
        {
            var parts = new List<string>();
            if (NewlyRuledOut.Count > 0) parts.Add("newly ruled out " + string.Join(", ", NewlyRuledOut));
            if (NoLongerRuledOut.Count > 0) parts.Add("no longer ruled out " + string.Join(", ", NoLongerRuledOut));
            if (NewlySuspected.Count > 0) parts.Add("newly suspected " + string.Join(", ", NewlySuspected));
            if (NoLongerSuspected.Count > 0) parts.Add("no longer suspected " + string.Join(", ", NoLongerSuspected));
            return parts.Count == 0 ? "No change" : string.Join("; ", parts);
        }
    }

    internal static List<string> FinalIdAntibodies(string? finalId) =>
        FinalAntibodyParser.Split(finalId).Select(a => PatientHistory.AntibodyKey(a)).OfType<string>().ToList();
}

/// <summary>The sandbox run: every case and the summary counts.</summary>
public sealed class RuleSandboxRun
{
    public List<RuleSandboxCase> Cases { get; } = new();
    public string Scope { get; init; } = string.Empty;
    public int CasesChanged => Cases.Count(c => c.Changed);
    public int NewlyRuledOutCount => Cases.Sum(c => c.NewlyRuledOut.Count);
    public int NoLongerRuledOutCount => Cases.Sum(c => c.NoLongerRuledOut.Count);
    public int NewlySuspectedCount => Cases.Sum(c => c.NewlySuspected.Count);
    public int NoLongerSuspectedCount => Cases.Sum(c => c.NoLongerSuspected.Count);
    public int FinalIdAgreementLost => Cases.Count(c => c.CurrentAgreesWithFinal == true && c.ProposedAgreesWithFinal == false);
    public int FinalIdAgreementGained => Cases.Count(c => c.CurrentAgreesWithFinal == false && c.ProposedAgreesWithFinal == true);
    public int FinalIdRuledOut => Cases.Count(c => c.RulesOutFinalId);

    public string Summary =>
        $"{Cases.Count} case(s) analyzed with the proposed rules ({Scope}); {CasesChanged} changed. " +
        $"Rule-outs: {NewlyRuledOutCount} added, {NoLongerRuledOutCount} removed. " +
        $"Suspected: {NewlySuspectedCount} added, {NoLongerSuspectedCount} removed. " +
        $"Agreement with the confirmed final ID: {FinalIdAgreementLost} lost, {FinalIdAgreementGained} gained; " +
        $"{FinalIdRuledOut} case(s) where a confirmed antibody would be ruled out. " +
        "Sandbox only: nothing was saved and the current rules are unchanged.";
}

/// <summary>
/// Rule sandbox: a Supervisor runs a proposed rule set (the lab's rule-out and identification rules) against
/// past cases without saving it. Each case is analyzed twice in memory, with the stored rules and with the
/// proposed rules, by the normal pipeline with the Persist stage skipped (and the run marked as a preview),
/// and the suspected, ruled-out and final-ID agreement are compared. The only database write is one audit
/// entry (rule_sandbox_run) with the scope and counts. Requires ConfigureRules (Supervisor or Administrator).
/// </summary>
public static class RuleSandbox
{
    public const int MaximumCases = 500;

    /// <summary>Specimens created within the dates (inclusive, yyyy-MM-dd), oldest first, at most <see cref="MaximumCases"/>.</summary>
    public static List<string> SpecimensInRange(DatabaseService db, DateTime from, DateTime to)
    {
        var a = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var b = to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return db.GetAllSpecimens()
            .Where(s => string.CompareOrdinal(Day(s.CreatedDate), a) >= 0 && string.CompareOrdinal(Day(s.CreatedDate), b) <= 0)
            .OrderBy(s => s.CreatedDate, StringComparer.Ordinal)
            .Take(MaximumCases)
            .Select(s => s.AccessionNumber)
            .ToList();
    }

    /// <summary>
    /// The analysis of one specimen with the given rules in memory; nothing is stored. Like the analyzer,
    /// the specimen's per-analysis identification-rule override (round 3 #31) is applied to a copy of the
    /// lab settings (<paramref name="settings"/>, or the current ones), so the sandbox compares the case as
    /// it is actually analyzed.
    /// </summary>
    public static AnalysisResult Analyze(DatabaseService db, string specimenId, IReadOnlyList<Rule>? rules, LabSettings? settings = null)
    {
        var lab = (settings ?? AppSettings.Current).Clone();
        var ruleOverride = db.GetIdentificationRuleOverride(specimenId);
        var context = new AnalysisContext(specimenId, db, updateDb: false, IdentificationRuleOverrides.Apply(lab, ruleOverride))
        {
            RuleOverride = ruleOverride,
            LabIdentificationRule = ruleOverride == null ? null : IdentificationRuleOverrides.RuleText(lab),
        };
        var stages = AnalysisPipeline.Stages.Where(s => s is not PersistStage).ToList();
        foreach (var stage in stages)
        {
            if (context.Halted) break;
            AnalysisPipeline.RunStage(context, stage);
            if (stage is InputAssemblyStage && rules != null)
                context.Rules = rules.Select(Copy).ToList();
        }
        var result = context.Result ?? new AnalysisResult { SpecimenId = specimenId };
        result.StageTrace = context.Trace;
        result.SettingsUsed = context.Settings;
        IdentificationRuleOverrides.Record(result, context.Settings, context.RuleOverride, context.LabIdentificationRule);
        return result;
    }

    public static RuleSandboxRun Run(DatabaseService db, IReadOnlyList<string> specimenIds, IReadOnlyList<Rule> proposed, string scope)
    {
        AccessControl.Demand(db, Permission.ConfigureRules);
        if (specimenIds.Count == 0) throw new ArgumentException("Choose at least one case.");
        if (specimenIds.Count > MaximumCases) throw new ArgumentException($"At most {MaximumCases} cases can be run at once.");
        // Unknown antibodies are refused; duplicate rules are allowed because the analysis uses the first, as it does for stored rules.
        var unknown = proposed.Where(r => PatientHistory.AntibodyKey(r.Antibody) is not string key
                                          || !AntigenConstants.AllKnownAntigens.Contains(key[5..], StringComparer.Ordinal))
            .Select(r => $"'{r.Antibody}'").ToList();
        if (unknown.Count > 0)
            throw new ArgumentException("The proposed rules name antibodies that are not known antigens in their exact case: " +
                                        string.Join(", ", unknown) + ".");

        var run = new RuleSandboxRun { Scope = scope };
        // One copy of the lab settings for the whole run, so every case is analyzed with the same values.
        var lab = AppSettings.Current.Clone();
        foreach (var id in specimenIds.Distinct(StringComparer.Ordinal))
        {
            var specimen = db.GetSpecimen(id);
            if (specimen == null) continue;
            var current = Analyze(db, id, null, lab);
            var proposedResult = Analyze(db, id, proposed, lab);
            var final = RuleSandboxCase.FinalIdAntibodies(specimen.FinalAntibodies);
            run.Cases.Add(new RuleSandboxCase
            {
                SpecimenId = id,
                CreatedDate = Day(specimen.CreatedDate),
                FinalId = specimen.FinalAntibodies ?? string.Empty,
                CurrentSuspected = Sorted(current.Suspected.Keys),
                ProposedSuspected = Sorted(proposedResult.Suspected.Keys),
                CurrentRuledOut = Sorted(current.RuledOut.Keys),
                ProposedRuledOut = Sorted(proposedResult.RuledOut.Keys),
                CurrentAgreesWithFinal = final.Count == 0 ? null : Agrees(final, current),
                ProposedAgreesWithFinal = final.Count == 0 ? null : Agrees(final, proposedResult),
            });
        }
        db.AppendAudit("rule_sandbox_run", "rules", "sandbox",
            "Rule sandbox run (proposed rules not saved)", null,
            JsonSerializer.Serialize(new
            {
                scope,
                cases = run.Cases.Count,
                changed = run.CasesChanged,
                newlyRuledOut = run.NewlyRuledOutCount,
                noLongerRuledOut = run.NoLongerRuledOutCount,
                newlySuspected = run.NewlySuspectedCount,
                noLongerSuspected = run.NoLongerSuspectedCount,
                finalIdAgreementLost = run.FinalIdAgreementLost,
                finalIdRuledOut = run.FinalIdRuledOut,
                proposedRules = proposed.Count,
            }));
        return run;
    }

    /// <summary>The final ID agrees when each of its antibodies is suspected and none is ruled out.</summary>
    private static bool Agrees(List<string> final, AnalysisResult result) =>
        final.All(ab => result.Suspected.ContainsKey(ab) && !result.RuledOut.ContainsKey(ab));

    private static List<string> Sorted(IEnumerable<string> names) => names.OrderBy(n => n, StringComparer.Ordinal).ToList();

    private static string Day(string? date) => string.IsNullOrEmpty(date) ? string.Empty : date.Split('T', ' ')[0];

    public static Rule Copy(Rule r) => new()
    {
        RuleId = r.RuleId,
        Name = r.Name,
        Description = r.Description,
        Antibody = r.Antibody,
        ExceptionAntigen = r.ExceptionAntigen,
        HeterozygousOk = r.HeterozygousOk,
        MinRuleoutCount = r.MinRuleoutCount,
        SeparationExempt = r.SeparationExempt,
        SeparationExemptFrom = r.SeparationExemptFrom,
    };
}
