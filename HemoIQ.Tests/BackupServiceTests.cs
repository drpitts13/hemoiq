using System.Text.Json;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using Microsoft.Data.Sqlite;

namespace HemoIQ.Tests;

/// <summary>Scheduled backups with a test restore and retention (#18).</summary>
public sealed class BackupServiceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"hemoiq-backups-{Guid.NewGuid():N}");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private LabSettings Settings(int keep = 14, int hours = 24) =>
        new() { BackupFolder = _folder, BackupKeepCount = keep, BackupIntervalHours = hours };

    private static IsolatedDatabase WithData()
    {
        var iso = new IsolatedDatabase();
        var panel = iso.Db.AddPanel("BK", "BK-L", "V", 3, null, false);
        iso.Db.AddSpecimen("BK-1", "serum", null);
        iso.Db.LinkSpecimenPanel("BK-1", panel);
        iso.Db.SaveReaction("BK-1", panel, "1", "0", "0", "2+", "NT");
        return iso;
    }

    [Fact]
    public void Backup_IsWritten_Verified_AndAudited()
    {
        using var iso = WithData();
        var now = new DateTime(2026, 12, 24, 9, 30, 0);
        var result = BackupService.RunBackup(iso.Db, Settings(), now, scheduled: false);
        Assert.True(result.Success, result.Message);
        var expectedName = BackupService.FileName(BackupService.FilePrefix(iso.Db), now);
        Assert.EndsWith("_2026-12-24_093000.db", expectedName);
        Assert.Equal(Path.Combine(_folder, expectedName), result.FilePath);
        Assert.True(File.Exists(result.FilePath));
        Assert.True(result.FileBytes > 0);
        Assert.Equal(1, result.Counts["specimens"]);
        Assert.Equal(1, result.Counts["reactions"]);

        // The copy is a working database with the same data.
        using (var copy = new SqliteConnection($"Data Source={result.FilePath};Mode=ReadOnly;Pooling=False"))
        {
            copy.Open();
            using var cmd = copy.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM specimens WHERE accession_number = 'BK-1'";
            Assert.Equal(1L, (long)cmd.ExecuteScalar()!);
        }
        var ev = Assert.Single(iso.Db.GetAuditEventsByAction(BackupService.CompletedAction));
        using var json = JsonDocument.Parse(ev.AfterJson!);
        Assert.Equal("ok", json.RootElement.GetProperty("integrity").GetString());
        Assert.Equal(1, json.RootElement.GetProperty("counts").GetProperty("specimens").GetInt32());
        Assert.False(json.RootElement.GetProperty("scheduled").GetBoolean());

        var status = BackupService.Status(iso.Db, Settings(), DateTime.UtcNow);
        Assert.True(status.LastSucceeded);
        Assert.False(status.IsProblem);
        Assert.Contains("verified", status.Text);
        Assert.DoesNotContain(iso.Db.GetWorklistItems(), i => i.Kind == WorklistKind.BackupProblem);
    }

    [Fact]
    public void Verify_FailsWhenTheCountsDiffer()
    {
        using var iso = WithData();
        var result = BackupService.RunBackup(iso.Db, Settings(), DateTime.Now, scheduled: true);
        var live = new Dictionary<string, long>(result.Counts) { ["specimens"] = 2 };
        Assert.Contains("specimens 2 live vs 1 in the copy", BackupService.Verify(result.FilePath!, live));
        Assert.Null(BackupService.Verify(result.FilePath!, result.Counts));
    }

    [Fact]
    public void Retention_DeletesOnlyOlderMatchingFiles_OfThisDatabase()
    {
        using var iso = WithData();
        Directory.CreateDirectory(_folder);
        var prefix = BackupService.FilePrefix(iso.Db);
        var old = Enumerable.Range(1, 5).Select(d => BackupService.FileName(prefix, new DateTime(2026, 1, d, 8, 0, 0))).ToList();
        var others = new[]
        {
            "otherdb_2026-01-01_080000.db",          // another database's backup
            prefix + "_2026-01-01_080000.db.keep",   // not the pattern
            prefix + "-notes.txt",
            "readme.txt",
        };
        foreach (var name in old.Concat(others)) File.WriteAllText(Path.Combine(_folder, name), "x");

        var result = BackupService.RunBackup(iso.Db, Settings(keep: 3), new DateTime(2026, 12, 24, 10, 0, 0), scheduled: true);
        Assert.True(result.Success, result.Message);
        // Kept: the new backup and the two newest old ones. Deleted: the three oldest.
        Assert.Equal(old.Take(3).OrderByDescending(n => n), result.DeletedOldBackups);
        foreach (var name in old.Take(3)) Assert.False(File.Exists(Path.Combine(_folder, name)), name);
        foreach (var name in old.Skip(3)) Assert.True(File.Exists(Path.Combine(_folder, name)), name);
        foreach (var name in others) Assert.True(File.Exists(Path.Combine(_folder, name)), name);
        Assert.True(File.Exists(result.FilePath));
    }

    [Fact]
    public void ABackupInTheSameSecond_GetsItsOwnFile()
    {
        using var iso = WithData();
        var now = new DateTime(2026, 12, 24, 11, 0, 0);
        var a = BackupService.RunBackup(iso.Db, Settings(), now, scheduled: true);
        var b = BackupService.RunBackup(iso.Db, Settings(), now, scheduled: true);
        Assert.True(a.Success && b.Success);
        Assert.NotEqual(a.FilePath, b.FilePath);
        Assert.Matches(BackupService.NamePattern(BackupService.FilePrefix(iso.Db)), Path.GetFileName(b.FilePath!));
    }

    [Fact]
    public void Failure_IsRecorded_AndListedOnTheWorklist()
    {
        using var iso = WithData();
        // The "folder" is an existing file, so the backup cannot be written.
        Directory.CreateDirectory(_folder);
        var blocker = Path.Combine(_folder, "not-a-folder");
        File.WriteAllText(blocker, "x");
        var settings = new LabSettings { BackupFolder = blocker, BackupIntervalHours = 24 };

        var result = BackupService.RunBackup(iso.Db, settings, DateTime.Now, scheduled: true);
        Assert.False(result.Success);
        Assert.StartsWith("Backup FAILED", result.Message);
        var ev = Assert.Single(iso.Db.GetAuditEventsByAction(BackupService.FailedAction));
        Assert.Contains("error", ev.AfterJson);

        var status = BackupService.Status(iso.Db, settings, DateTime.UtcNow);
        Assert.True(status.IsProblem);
        Assert.Contains("FAILED", status.Text);
        // A failed automatic backup is retried after an hour, not only after the full interval.
        Assert.False(BackupService.IsDue(status, DateTime.UtcNow.AddMinutes(30), 24));
        Assert.True(BackupService.IsDue(status, DateTime.UtcNow.AddHours(2), 24));
    }

    [Fact]
    public void Schedule_RunsWhenDue_AndNotWhenOff()
    {
        using var iso = WithData();
        Assert.Null(BackupService.RunIfDue(iso.Db, Settings(hours: 0), DateTime.UtcNow));
        var first = BackupService.RunIfDue(iso.Db, Settings(hours: 24), DateTime.UtcNow);
        Assert.NotNull(first);
        Assert.True(first!.Success, first.Message);
        Assert.Null(BackupService.RunIfDue(iso.Db, Settings(hours: 24), DateTime.UtcNow.AddHours(23)));
        Assert.NotNull(BackupService.RunIfDue(iso.Db, Settings(hours: 24), DateTime.UtcNow.AddHours(25)));
        Assert.Equal(2, iso.Db.GetAuditEventsByAction(BackupService.CompletedAction).Count);

        // Overdue: no verified backup within the interval plus the grace period.
        var status = BackupService.Status(iso.Db, Settings(hours: 24), DateTime.UtcNow.AddHours(27));
        Assert.True(status.IsProblem);
        Assert.Contains("OVERDUE", status.Text);
    }

    [Fact]
    public void ExpiryAlert_ShowsABackupProblem_AsUrgent()
    {
        var alert = ExpiryAlerts.Summarize(new[]
        {
            new WorklistItem { Kind = WorklistKind.BackupProblem, KindLabel = "Backup", Title = "Database backup failed or overdue", Detail = "d" },
        }, 14);
        Assert.Contains("backup failed or overdue", alert.Text);
        Assert.True(alert.Urgent);
    }

    [Fact]
    public void BackUpNow_NeedsRecordResults_OnceUsersAreRegistered()
    {
        using var iso = WithData();
        iso.As("adm", () =>
        {
            iso.Db.SaveUser(new AppUser { Login = "adm", Initials = "AD", Role = UserRole.Administrator });
            iso.Db.SaveUser(new AppUser { Login = "view", Initials = "VW", Role = UserRole.ReadOnly });
        });
        iso.As("view", () => Assert.Throws<UnauthorizedAccessException>(() =>
            BackupService.RunBackup(iso.Db, Settings(), DateTime.Now, scheduled: false)));
        // A scheduled backup is housekeeping and runs whoever is signed in.
        Assert.True(iso.As("view", () => BackupService.RunBackup(iso.Db, Settings(), DateTime.Now, scheduled: true)).Success);
    }
}
