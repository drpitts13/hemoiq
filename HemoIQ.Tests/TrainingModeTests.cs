using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

[Collection("PersistentDatabase")]
public class TrainingModeTests
{
    private static string NewTrainingPath() =>
        Path.Combine(TrainingWorkspace.Folder, $"training_test_{Guid.NewGuid():N}.db");

    private static TrainingCase Case(string id) => TrainingCaseLibrary.LoadEmbedded().Find(id)!;

    [Fact]
    public void EmbeddedLibrary_LoadsKnownAnswerCases()
    {
        var lib = TrainingCaseLibrary.LoadEmbedded();
        Assert.True(lib.Cases.Count >= 10);
        Assert.All(lib.Cases, c =>
        {
            Assert.StartsWith("TRN-", c.Accession);
            Assert.NotEmpty(c.Expected);
            Assert.False(string.IsNullOrWhiteSpace(c.Explanation));
        });
        Assert.Equal(lib.Cases.Count, lib.Cases.Select(c => c.Id).Distinct().Count());
    }

    [Fact]
    public void Workspace_IsAMarkedDatabaseInTheTrainingFolder_AndIsDeletedAfterwards()
    {
        var lib = TrainingCaseLibrary.LoadEmbedded();
        var path = NewTrainingPath();
        try
        {
            TrainingWorkspace.Prepare(lib, new[] { "T01", "T04" }, AppSettings.Instance, path);
            Assert.True(TrainingWorkspace.IsTrainingPath(path));
            using (var db = new DatabaseService(path, new SessionContext()))
            {
                Assert.True(db.IsTrainingDatabase);
                var specimens = db.GetAllSpecimens();
                Assert.Equal(new[] { "TRN-T01", "TRN-T04" }, specimens.Select(s => s.AccessionNumber).OrderBy(a => a));
                Assert.All(specimens, s => Assert.StartsWith(TrainingCaseLibrary.MrnPrefix, s.Mrn));
                Assert.Throws<InvalidOperationException>(() => db.AddCompetencyRecord(new CompetencyRecord
                {
                    TraineeLogin = "x", CompletedAt = "2026-11-20 10:00", Cases = "T01", CaseCount = 1, CorrectCount = 1, ScorePercent = 100,
                }));
                Assert.Throws<InvalidOperationException>(() => db.RestoreArchive("nothing.hemoiq-archive"));
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            TrainingWorkspace.Delete(path);
        }
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Workspace_RefusesAPathOutsideTheTrainingFolder_AndALaboratoryDatabaseIsNotMarked()
    {
        var lib = TrainingCaseLibrary.LoadEmbedded();
        var outside = Path.Combine(Path.GetTempPath(), $"not_training_{Guid.NewGuid():N}.db");
        Assert.Throws<InvalidOperationException>(() => TrainingWorkspace.Prepare(lib, new[] { "T01" }, AppSettings.Instance, outside));
        Assert.False(File.Exists(outside));
        Assert.False(TrainingWorkspace.IsTrainingPath(outside));

        using var iso = new IsolatedDatabase();
        Assert.False(iso.Db.IsTrainingDatabase);
        Assert.Throws<InvalidOperationException>(() => iso.Db.MarkAsTrainingDatabase());
        Assert.Throws<InvalidOperationException>(() => TrainingCaseBuilder.Build(iso.Db, lib, new[] { "T01" }));
        Assert.Empty(iso.Db.GetAllSpecimens());
    }

    [Fact]
    public void TrainingSession_RefusesATrainingDatabaseForResults()
    {
        var lib = TrainingCaseLibrary.LoadEmbedded();
        var path = NewTrainingPath();
        try
        {
            TrainingWorkspace.Prepare(lib, new[] { "T01" }, AppSettings.Instance, path);
            using var db = new DatabaseService(path, new SessionContext());
            Assert.Throws<InvalidOperationException>(() => new TrainingSession(db, lib, new[] { "T01" }, "trainee", path));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            TrainingWorkspace.Delete(path);
        }
    }

    [Fact]
    public void EveryCase_IsSolvableByTheAnalyzer()
    {
        var lib = TrainingCaseLibrary.LoadEmbedded();
        var path = NewTrainingPath();
        try
        {
            TrainingWorkspace.Prepare(lib, null!, AppSettings.Instance, path);
            using var db = new DatabaseService(path, new SessionContext());
            var analyzer = new AntibodyAnalyzer(db);
            var problems = new List<string>();
            foreach (var c in lib.Cases)
            {
                var result = analyzer.AnalyzeSpecimen(c.Accession);
                var suspected = result.Suspected.Keys.Select(PatientHistory.AntibodyKey).OfType<string>().ToHashSet(StringComparer.Ordinal);
                var ruledOut = result.RuledOut.Keys.Select(PatientHistory.AntibodyKey).OfType<string>().ToHashSet(StringComparer.Ordinal);
                foreach (var e in c.Expected.Select(PatientHistory.AntibodyKey).OfType<string>())
                {
                    if (!suspected.Contains(e)) problems.Add($"{c.Id}: {e} not suspected ({string.Join(", ", suspected)})");
                    if (ruledOut.Contains(e)) problems.Add($"{c.Id}: {e} ruled out");
                }
            }
            Assert.True(problems.Count == 0, string.Join("; ", problems));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            TrainingWorkspace.Delete(path);
        }
    }

    [Fact]
    public void Scoring_CorrectPartialMissedAndWronglyRuledOut()
    {
        var single = Case("T01");     // anti-D
        var multi = Case("T09");      // anti-E + anti-K
        Assert.Equal(TrainingVerdict.Correct, TrainingScoring.Score(single, new[] { "anti-D" }, new[] { "anti-E" }).Verdict);
        Assert.Equal(TrainingVerdict.Missed, TrainingScoring.Score(single, new[] { "anti-E" }, Array.Empty<string>()).Verdict);
        Assert.Equal(TrainingVerdict.Missed, TrainingScoring.Score(single, Array.Empty<string>(), Array.Empty<string>()).Verdict);

        var partial = TrainingScoring.Score(multi, new[] { "anti-E" }, new[] { "anti-K" });
        Assert.Equal(TrainingVerdict.PartiallyCorrect, partial.Verdict);
        Assert.Equal(new[] { "anti-K" }, partial.Missed);
        Assert.Equal(new[] { "anti-K" }, partial.WronglyRuledOut);
        Assert.Contains(multi.Explanation, partial.Feedback);

        var extra = TrainingScoring.Score(single, new[] { "anti-D", "anti-C" }, Array.Empty<string>());
        Assert.Equal(TrainingVerdict.PartiallyCorrect, extra.Verdict);
        Assert.Equal(new[] { "anti-C" }, extra.Extra);

        // anti-k is not anti-K.
        Assert.Equal(TrainingVerdict.Missed, TrainingScoring.Score(Case("T04"), new[] { "anti-k" }, Array.Empty<string>()).Verdict);

        var scores = new[] { TrainingScoring.Score(single, new[] { "anti-D" }, Array.Empty<string>()), partial };
        Assert.Equal(75, TrainingScoring.ScorePercent(scores));
    }

    [Fact]
    public void FinishingASession_WritesOneAuditedCompetencyRecordToTheLaboratoryDatabase_Only()
    {
        var lib = TrainingCaseLibrary.LoadEmbedded();
        var path = NewTrainingPath();
        using var lab = new IsolatedDatabase();
        var labSpecimensBefore = lab.Db.GetAllSpecimens().Count;
        try
        {
            TrainingWorkspace.Prepare(lib, new[] { "T01", "T02" }, AppSettings.Instance, path);
            using var training = new DatabaseService(path, new SessionContext());
            var session = new TrainingSession(lab.Db, lib, new[] { "T01", "T02" }, "trainee1", path);

            training.SetSpecimenFinalCall("TRN-T01", "anti-D", null, "TR");
            training.SetSpecimenFinalCall("TRN-T02", "anti-K", null, "TR");
            Assert.Throws<InvalidOperationException>(() => session.ScoreCase(lab.Db, "T01"));
            Assert.Equal(TrainingVerdict.Correct, session.ScoreCase(training, "T01", Array.Empty<string>()).Verdict);
            Assert.Throws<InvalidOperationException>(() => session.Finish(new DateTime(2026, 11, 20, 10, 0, 0)));
            Assert.Equal(TrainingVerdict.Missed, session.ScoreCase(training, "T02", Array.Empty<string>()).Verdict);

            var record = session.Finish(new DateTime(2026, 11, 20, 10, 0, 0));
            Assert.True(session.Finished);
            Assert.Throws<InvalidOperationException>(() => session.Finish(DateTime.Now));

            var stored = Assert.Single(lab.Db.GetCompetencyRecords());
            Assert.Equal(record.Id, stored.Id);
            Assert.Equal("trainee1", stored.TraineeLogin);
            Assert.Equal("T01; T02", stored.Cases);
            Assert.Equal(50, stored.ScorePercent);
            Assert.Single(lab.Db.GetAuditEventsByAction("add_competency"));
            Assert.Empty(training.GetCompetencyRecords());

            // Nothing from training reaches patient records, and the reverse.
            Assert.Equal(labSpecimensBefore, lab.Db.GetAllSpecimens().Count);
            Assert.DoesNotContain(lab.Db.GetAllSpecimens(), s => s.AccessionNumber.StartsWith("TRN-", StringComparison.Ordinal));
            Assert.All(training.GetAllSpecimens(), s => Assert.StartsWith("TRN-", s.AccessionNumber));

            var csv = TrainingScoring.ToCsv(lab.Db.GetCompetencyRecords());
            Assert.StartsWith("Trainee,Completed,Cases", csv);
            Assert.Contains("\"trainee1\"", csv);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            TrainingWorkspace.Delete(path);
        }
    }

    [Fact]
    public void CompetencyRecord_IsValidated()
    {
        using var lab = new IsolatedDatabase();
        Assert.Throws<ArgumentException>(() => lab.Db.AddCompetencyRecord(new CompetencyRecord
        {
            TraineeLogin = "t", CompletedAt = "2026-11-20 10:00", Cases = "T01", CaseCount = 2, CorrectCount = 1, ScorePercent = 50,
        }));
        Assert.Empty(lab.Db.GetCompetencyRecords());
    }

    [Fact]
    public void AppServices_RefuseToOpenATrainingFileAsTheLaboratoryDatabase()
    {
        var lib = TrainingCaseLibrary.LoadEmbedded();
        var path = NewTrainingPath();
        try
        {
            TrainingWorkspace.Prepare(lib, new[] { "T01" }, AppSettings.Instance, path);
            using var provider = AppServices.Build(path, loadSettings: false);
            Assert.Throws<InvalidOperationException>(() =>
                Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<DatabaseService>(provider));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            TrainingWorkspace.Delete(path);
        }
    }

    [Fact]
    public void TrainingReports_CarryTheTrainingBanner()
    {
        var lib = TrainingCaseLibrary.LoadEmbedded();
        var path = NewTrainingPath();
        try
        {
            TrainingWorkspace.Prepare(lib, new[] { "T01" }, AppSettings.Instance, path);
            using var db = new DatabaseService(path, new SessionContext());
            var text = new ReportService(db).GeneratePreviewText(ReportType.SpecimenSummary, "TRN-T01");
            Assert.StartsWith("*** TRAINING MODE: not patient data.", text);
            using var lab = new IsolatedDatabase();
            Assert.DoesNotContain("TRAINING MODE", lab.Reports.GeneratePreviewText(ReportType.AllSpecimens));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            TrainingWorkspace.Delete(path);
        }
    }

    [Fact]
    public void TrainingWorkspace_IsNeverSentToTheLisOrBackedUp()
    {
        var lib = TrainingCaseLibrary.LoadEmbedded();
        var path = NewTrainingPath();
        var outbound = Path.Combine(Path.GetTempPath(), $"hemoiq_training_lis_{Guid.NewGuid():N}");
        var backups = Path.Combine(Path.GetTempPath(), $"hemoiq_training_bak_{Guid.NewGuid():N}");
        try
        {
            TrainingWorkspace.Prepare(lib, new[] { "T01" }, AppSettings.Instance, path);
            var settings = new SettingsProvider();
            settings.Current.LisOutboundFolder = outbound;
            settings.Current.BackupFolder = backups;
            using var training = new DatabaseService(path, new SessionContext());
            using (var lis = new HemoIQ.Services.Lis.LisExportService(training, settings))
            {
                Assert.False(lis.IsEnabled);
                training.SetSpecimenFinalCall("TRN-T01", "anti-D", null, "TR");
                Assert.True(lis.SendNow("TRN-T01").Disabled);
            }
            Assert.False(Directory.Exists(outbound));

            Assert.Null(BackupService.RunIfDue(training, settings.Current, DateTime.UtcNow));
            Assert.False(BackupService.RunBackup(training, settings.Current, DateTime.Now, scheduled: true).Success);
            Assert.False(Directory.Exists(backups));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            TrainingWorkspace.Delete(path);
        }
    }
}
