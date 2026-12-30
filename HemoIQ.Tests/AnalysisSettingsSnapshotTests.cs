using System.Reflection;
using System.Text.Json;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Services.Analysis;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.Validation.Study;

namespace HemoIQ.Tests;

/// <summary>
/// Each analysis run, report, Worklist build and study run takes one copy of the lab settings at
/// its start and reads only that copy, so a Preferences save part-way through cannot give it a mix
/// of old and new values. These tests change the shared settings object (<see cref="AppSettings.Current"/>)
/// from another thread between pipeline stages, so they belong to the PersistentDatabase collection,
/// which never runs beside the analyzer tests.
/// </summary>
[Collection(PersistentDatabaseCollection.Name)]
public class AnalysisSettingsSnapshotTests
{
    // ── LabSettings.Clone ─────────────────────────────────────────────────

    [Fact]
    public void LabSettings_HoldsOnlyStringsAndValueTypes_SoCloneIsADeepCopy()
    {
        var fields = typeof(LabSettings).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotEmpty(fields);
        var referenceFields = fields
            .Where(f => !f.FieldType.IsValueType && f.FieldType != typeof(string))
            .Select(f => $"{f.Name} ({f.FieldType.Name})")
            .ToList();
        Assert.True(referenceFields.Count == 0,
            "LabSettings.Clone is a member-wise copy; a reference-type member would be shared between copies: " +
            string.Join(", ", referenceFields) + ". Copy it explicitly in Clone.");
    }

    [Fact]
    public void Clone_CopiesEveryValue_AndIsIndependent()
    {
        var original = LabSettings.CreateDefault();
        original.ProbabilityThreshold = 0.7;
        original.DefaultMinRuleoutCount = 1;
        original.LabName = "Snapshot lab";
        original.ExtraPhases = "RT";

        var copy = original.Clone();

        Assert.NotSame(original, copy);
        Assert.Equal(JsonSerializer.Serialize(original), JsonSerializer.Serialize(copy));
        copy.ProbabilityThreshold = 0.4;
        copy.LabName = "Changed";
        Assert.Equal(0.7, original.ProbabilityThreshold);
        Assert.Equal("Snapshot lab", original.LabName);
    }

    [Fact]
    public void AnalysisContext_TakesItsOwnCopy_OfTheSettingsItIsGiven()
    {
        var given = LabSettings.CreateDefault();
        var context = new AnalysisContext("COPY", settings: given);
        Assert.NotSame(given, context.Settings);
        given.ProbabilityThreshold = 0.9;
        Assert.Equal(LabSettings.CreateDefault().ProbabilityThreshold, context.Settings.ProbabilityThreshold);

        var fromShared = new AnalysisContext("SHARED");
        Assert.NotSame(AppSettings.Current, fromShared.Settings);
        Assert.Equal(AppSettings.Current.ClinicalSettingsJson(), fromShared.Settings.ClinicalSettingsJson());
    }

    // ── A run's result does not follow a mid-run change ───────────────────

    /// <summary>A stage double that runs an action on another thread, as a Preferences save would.</summary>
    private sealed class ChangeSettingsStage : IAnalysisStage
    {
        private readonly Action _change;
        public ChangeSettingsStage(Action change) => _change = change;
        public string Name => "Test: change shared settings";
        public int Runs { get; private set; }

        public string Execute(AnalysisContext context)
        {
            Task.Run(_change).Wait();
            Runs++;
            return "shared settings changed";
        }
    }

    /// <summary>The pipeline with the hook between every pair of stages (and none after Persist).</summary>
    private static List<IAnalysisStage> StagesWithHook(IAnalysisStage hook)
    {
        var stages = new List<IAnalysisStage>();
        foreach (var stage in AnalysisPipeline.Stages)
        {
            stages.Add(stage);
            if (stage is not PersistStage) stages.Add(hook);
        }
        return stages;
    }

    private static string ResultJson(AnalysisResult r) => JsonSerializer.Serialize(r);

    /// <summary>
    /// Flips every setting STUDY-B8-R04 is sensitive to, plus the threshold, the identification rule
    /// and the likelihood error model, on the shared settings object.
    /// </summary>
    private static void FlipShared(LabSettings before, bool toChanged)
    {
        var s = AppSettings.Current;
        s.DefaultMinRuleoutCount = toChanged ? (before.DefaultMinRuleoutCount == 3 ? 1 : 3) : before.DefaultMinRuleoutCount;
        s.ProbabilityThreshold = toChanged ? (before.ProbabilityThreshold > 0.6 ? 0.4 : 0.8) : before.ProbabilityThreshold;
        s.IdentificationCellCount = toChanged ? (before.IdentificationCellCount == 3 ? 2 : 3) : before.IdentificationCellCount;
        s.LikelihoodFalseNegativePercent = toChanged ? before.LikelihoodFalseNegativePercent + 10 : before.LikelihoodFalseNegativePercent;
        s.AcsRuleoutCount = toChanged ? (before.AcsRuleoutCount == 3 ? 2 : 3) : before.AcsRuleoutCount;
    }

    [Fact]
    public void ChangingTheSharedSettingsBetweenStages_DoesNotChangeThatRunsResult_OrItsStoredSnapshot()
    {
        using var iso = new IsolatedDatabase(sqlServer: false);
        var scenario = StudyScenarios.All.Single(s => s.Id == "B8-R04");
        AntibodyStudyRunner.BuildDatabase(iso.Db, new[] { scenario });
        var sid = AntibodyStudyRunner.SpecimenId(scenario);
        var before = AppSettings.Current.Clone();

        var baseline = iso.Analyzer.AnalyzeSpecimen(sid, updateDb: false);
        try
        {
            // The test means something only if the changed values would change the answer.
            FlipShared(before, toChanged: true);
            var underChanged = iso.Analyzer.AnalyzeSpecimen(sid, updateDb: false);
            Assert.NotEqual(ResultJson(baseline), ResultJson(underChanged));
            FlipShared(before, toChanged: false);

            // Toggle the shared settings from another thread between every pair of stages.
            var flips = 0;
            var hook = new ChangeSettingsStage(() => FlipShared(before, toChanged: ++flips % 2 == 1));
            var context = new AnalysisContext(sid, iso.Db, updateDb: true);
            var hooked = AnalysisPipeline.Run(context, StagesWithHook(hook));

            Assert.True(hook.Runs >= AnalysisPipeline.Stages.Count - 1, $"the hook ran {hook.Runs} time(s)");
            Assert.Equal(ResultJson(baseline), ResultJson(hooked));
            Assert.Equal(before.ClinicalSettingsJson(), hooked.SettingsUsed!.ClinicalSettingsJson());
            // The heterozygous false-negative rate may come from the panel's dosage evidence (round 3 #7);
            // the lab's false-positive and false-negative rates are always the ones the run started with.
            var labRates = LikelihoodErrorModel.From(before).Describe();
            labRates = labRates[..labRates.IndexOf(", heterozygous", StringComparison.Ordinal)];
            Assert.All(hooked.Likelihoods.Values, l => Assert.StartsWith(labRates + ", heterozygous", l.ErrorModel));

            // What was stored is what was used, not whatever the shared object held at Persist.
            var snap = iso.Db.GetLatestAnalysisSnapshot(sid);
            Assert.NotNull(snap);
            Assert.Equal(before.ClinicalSettingsJson(), snap!.SettingsJson);
            Assert.Equal(AnalysisRuleTrace.Serialize(iso.Db.GetAllRules(), before), snap.RulesJson);
        }
        finally
        {
            FlipShared(before, toChanged: false);
        }
        Assert.Equal(before.ClinicalSettingsJson(), AppSettings.Current.ClinicalSettingsJson());
    }

    [Fact]
    public void StoredSnapshot_RecordsTheSettingsTheRunUsed_WhenTheyDifferFromTheWorkstations()
    {
        using var iso = new IsolatedDatabase(sqlServer: false);
        var scenario = StudyScenarios.All.Single(s => s.Id == "B8-R04");
        AntibodyStudyRunner.BuildDatabase(iso.Db, new[] { scenario });
        var sid = AntibodyStudyRunner.SpecimenId(scenario);

        var used = AppSettings.Current.Clone();
        used.DefaultMinRuleoutCount = used.DefaultMinRuleoutCount == 3 ? 1 : 3;
        used.ProbabilityThreshold = 0.75;
        var result = iso.Analyzer.AnalyzeSpecimen(sid, updateDb: true, used);

        var snap = iso.Db.GetLatestAnalysisSnapshot(sid);
        Assert.NotNull(snap);
        Assert.Equal(used.ClinicalSettingsJson(), snap!.SettingsJson);
        Assert.Equal(result.SettingsUsed!.ClinicalSettingsJson(), snap.SettingsJson);
        Assert.NotEqual(AppSettings.Current.ClinicalSettingsJson(), snap.SettingsJson);
        Assert.NotSame(used, result.SettingsUsed);

        // Re-running with the settings the result records gives the same answer.
        var again = iso.Analyzer.AnalyzeSpecimen(sid, updateDb: false, result.SettingsUsed);
        Assert.Equal(ResultJson(result), ResultJson(again));
    }

    // ── Other long operations read the settings once ──────────────────────

    /// <summary>A provider whose every read returns a new object, counting the reads.</summary>
    private sealed class CountingSettingsProvider : ISettingsProvider
    {
        private int _reads;
        public int Reads => _reads;
        public void ResetCount() => _reads = 0;

        public LabSettings Current
        {
            get
            {
                var n = Interlocked.Increment(ref _reads);
                var s = LabSettings.CreateDefault();
                s.LabName = "Lab read " + n;
                return s;
            }
            set { }
        }

        public event EventHandler? Changed { add { } remove { } }
        public void RaiseChanged() { }
        public void Load(string? path = null) { }
        public void Save(string? path = null) { }
    }

    [Fact]
    public void Report_ReadsTheSettingsOnce_PerOperation()
    {
        using var iso = new IsolatedDatabase(sqlServer: false);
        var scenario = StudyScenarios.All.Single(s => s.Id == "B8-R04");
        AntibodyStudyRunner.BuildDatabase(iso.Db, new[] { scenario });
        var sid = AntibodyStudyRunner.SpecimenId(scenario);
        iso.Analyzer.AnalyzeSpecimen(sid);
        var provider = new CountingSettingsProvider();
        var reports = new ReportService(iso.Db, provider);

        var text = reports.GeneratePreviewText(ReportType.ClinicalIdentification, sid);
        Assert.Equal(1, provider.Reads);
        Assert.DoesNotContain("Lab read 2", text, StringComparison.Ordinal);

        provider.ResetCount();
        var pdf = Path.Combine(Path.GetDirectoryName(iso.DbPath)!, "snapshot-report.pdf");
        reports.ExportToPdf(ReportType.ClinicalIdentification, pdf, sid);
        Assert.Equal(1, provider.Reads); // the text, the page template and the audit entry share one copy
        Assert.True(File.Exists(pdf));
    }

    [Fact]
    public void WorklistBuild_ReadsTheSettingsOnce()
    {
        using var iso = new IsolatedDatabase(sqlServer: false);
        var scenario = StudyScenarios.All.Single(s => s.Id == "B8-R04");
        AntibodyStudyRunner.BuildDatabase(iso.Db, new[] { scenario });
        iso.Analyzer.AnalyzeSpecimen(AntibodyStudyRunner.SpecimenId(scenario));
        var provider = new CountingSettingsProvider();
        using var db = new DatabaseService(iso.DbPath, iso.Session, provider);
        provider.ResetCount();

        db.GetWorklistItems();

        Assert.Equal(1, provider.Reads);
    }
}
