using System.Text.Json;
using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 28. When the run stores its result, replaces the specimen's rule-outs and suspected
/// antibodies and saves the analysis snapshot (software version, clinical settings, input
/// fingerprint, rule trace, operator, adsorption audit, additional testing). A preview run
/// stores nothing. The stage trace is not part of the snapshot.
/// </summary>
public sealed class PersistStage : IAnalysisStage
{
    public string Name => "Persist";

    public string Execute(AnalysisContext context)
    {
        if (!context.UpdateDb) return "preview run; nothing stored";
        var result = context.RequireResult();
        UpdateSpecimenAnalysis(context, result.RuledOut, result.Suspected);
        PersistSnapshot(context, result);
        return "rule-outs, suspected list and snapshot stored";
    }

    private static void UpdateSpecimenAnalysis(AnalysisContext context,
        Dictionary<string, int> ruledOut, Dictionary<string, double> suspected)
    {
        var db = context.Database;
        var specimenId = context.SpecimenId;
        db.ClearSpecimenAntibodies(specimenId);
        db.ClearSpecimenRuleouts(specimenId);
        foreach (var (ab, cnt) in ruledOut)
            db.AddSpecimenRuleout(specimenId, ab, cnt);
        foreach (var (ab, prob) in suspected)
            db.AddSpecimenAntibody(specimenId, ab, prob);
        db.SetSpecimenLastAnalyzed(specimenId);
    }

    private static void PersistSnapshot(AnalysisContext context, AnalysisResult result)
    {
        var db = context.Database;
        var settings = context.Settings;
        var settingsJson = settings.ClinicalSettingsJson(); // includes the round 3 evidence settings and priors
        var fingerprint = AntibodyAnalyzer.ComputeInputFingerprint(context.Reactions, context.Runs);
        db.SaveAnalysisSnapshot(
            context.SpecimenId,
            SoftwareIdentity.Version,
            settingsJson,
            fingerprint,
            JsonSerializer.Serialize(result.RuledOut),
            JsonSerializer.Serialize(result.Suspected),
            JsonSerializer.Serialize(new
            {
                result.Acs.IsEligible,
                result.Acs.IsEligibleWithException,
                result.Acs.RequiredRuleoutCount,
                result.Acs.SuggestedCombinedResult
            }),
            AnalysisRuleTrace.EngineVersion,
            AnalysisRuleTrace.Serialize(db.GetAllRules(), settings, context.RuleOverride),
            result.AnalyzedBy,
            JsonSerializer.Serialize(new AdsorptionAudit
            {
                Conclusions = result.AbsorptionConclusions,
                OrdinaryScoreExclusions = result.AdsorptionScoreExclusions
            }),
            JsonSerializer.Serialize(AdditionalTestingNeeds.Compute(result, settings)));
    }
}
