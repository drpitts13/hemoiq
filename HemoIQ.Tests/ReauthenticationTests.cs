using System.Text.Json;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>Re-authentication with the Windows password at Confirm ID and supervisor review (#14), with a fake prompt.</summary>
public class ReauthenticationTests
{
    private sealed class FakeReauthenticator : IReauthenticator
    {
        private readonly Queue<ReauthResult> _results = new();
        public List<(string Login, string Message)> Prompts { get; } = new();
        public Exception? Throw { get; set; }

        public FakeReauthenticator Then(ReauthOutcome outcome, string? account = null)
        {
            _results.Enqueue(new ReauthResult(outcome, account));
            return this;
        }

        public ReauthResult Prompt(string expectedLogin, string caption, string message)
        {
            Prompts.Add((expectedLogin, message));
            if (Throw != null) throw Throw;
            return _results.Count > 0 ? _results.Dequeue() : new ReauthResult(ReauthOutcome.Cancelled);
        }
    }

    private static (ReauthenticationGate Gate, FakeReauthenticator Fake) Gate(bool required)
    {
        var settings = new SettingsProvider();
        settings.Current.RequireReauthentication = required;
        var fake = new FakeReauthenticator();
        return (new ReauthenticationGate(fake, settings), fake);
    }

    private const string Action = "confirm the identification for RA-1";

    [Fact]
    public void NotRequired_AllowsWithoutAPrompt()
    {
        using var iso = new IsolatedDatabase();
        var (gate, fake) = Gate(required: false);
        Assert.True(gate.Confirm(iso.Db, Action, "specimen", "RA-1").Allowed);
        Assert.Empty(fake.Prompts);
        Assert.False(new LabSettings().RequireReauthentication); // off by default
    }

    [Fact]
    public void Required_PromptsForTheSessionLogin_AndAllowsWhenVerified()
    {
        using var iso = new IsolatedDatabase();
        var (gate, fake) = Gate(required: true);
        fake.Then(ReauthOutcome.Verified, "tech");
        var decision = iso.As("tech", () => gate.Confirm(iso.Db, Action, "specimen", "RA-1"));
        Assert.True(decision.Allowed);
        var prompt = Assert.Single(fake.Prompts);
        Assert.Equal("tech", prompt.Login);
        Assert.Contains(Action, prompt.Message);
        Assert.Empty(iso.Db.GetAuditEventsByAction(ReauthenticationGate.FailedAuditAction));
    }

    [Fact]
    public void Cancel_RefusesSilently_AndIsNotAFailure()
    {
        using var iso = new IsolatedDatabase();
        var (gate, fake) = Gate(required: true);
        fake.Then(ReauthOutcome.Cancelled);
        var decision = gate.Confirm(iso.Db, Action, "specimen", "RA-1");
        Assert.False(decision.Allowed);
        Assert.Null(decision.Message);
        Assert.Equal(0, gate.ConsecutiveFailures);
        Assert.Empty(iso.Db.GetAuditEventsByAction(ReauthenticationGate.FailedAuditAction));
    }

    [Fact]
    public void WrongPassword_IsRefused_AndAuditedWithoutSecrets()
    {
        using var iso = new IsolatedDatabase();
        var (gate, fake) = Gate(required: true);
        fake.Then(ReauthOutcome.WrongPassword, "tech");
        var decision = iso.As("tech", () => gate.Confirm(iso.Db, Action, "specimen", "RA-1"));
        Assert.False(decision.Allowed);
        Assert.Contains("did not accept the password", decision.Message);
        var ev = Assert.Single(iso.Db.GetAuditEventsByAction(ReauthenticationGate.FailedAuditAction));
        Assert.Equal("specimen", ev.EntityType);
        Assert.Equal("RA-1", ev.EntityId);
        Assert.Equal("tech", ev.Operator);
        using var json = JsonDocument.Parse(ev.AfterJson!);
        Assert.Equal("WrongPassword", json.RootElement.GetProperty("outcome").GetString());
        Assert.Equal(1, json.RootElement.GetProperty("consecutiveFailures").GetInt32());
        Assert.DoesNotContain("password\":", ev.AfterJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PasswordForAnotherAccount_IsRefused_AsWrongUser()
    {
        using var iso = new IsolatedDatabase();
        var (gate, fake) = Gate(required: true);
        fake.Then(ReauthOutcome.Verified, @"LAB\someoneelse");
        var decision = iso.As("tech", () => gate.Confirm(iso.Db, Action, "specimen", "RA-1"));
        Assert.False(decision.Allowed);
        Assert.Contains("different account", decision.Message);
        Assert.Contains("tech", decision.Message);
        var ev = Assert.Single(iso.Db.GetAuditEventsByAction(ReauthenticationGate.FailedAuditAction));
        Assert.Contains("WrongUser", ev.AfterJson);

        // The same account written with a domain or as a UPN is the session user.
        Assert.True(ReauthenticationGate.SameAccount(@"LAB\Tech", "tech"));
        Assert.True(ReauthenticationGate.SameAccount("tech@lab.example", "TECH"));
        Assert.False(ReauthenticationGate.SameAccount("techs", "tech"));
    }

    [Fact]
    public void ThreeFailuresInARow_SayItPlainly_AndASuccessResetsTheCount()
    {
        using var iso = new IsolatedDatabase();
        var (gate, fake) = Gate(required: true);
        fake.Then(ReauthOutcome.WrongPassword).Then(ReauthOutcome.WrongPassword).Then(ReauthOutcome.WrongPassword)
            .Then(ReauthOutcome.Verified).Then(ReauthOutcome.WrongPassword);
        var first = gate.Confirm(iso.Db, Action, "specimen", "RA-1");
        Assert.Contains("Try again", first.Message);
        gate.Confirm(iso.Db, Action, "specimen", "RA-1");
        var third = gate.Confirm(iso.Db, Action, "specimen", "RA-1");
        Assert.Contains("3 attempts in a row have failed", third.Message);
        Assert.Contains("recorded in the audit log", third.Message);
        Assert.Equal(3, gate.ConsecutiveFailures);

        Assert.True(gate.Confirm(iso.Db, Action, "specimen", "RA-1").Allowed);
        Assert.Equal(0, gate.ConsecutiveFailures);
        Assert.Contains("Try again", gate.Confirm(iso.Db, Action, "specimen", "RA-1").Message);
        Assert.Equal(4, iso.Db.GetAuditEventsByAction(ReauthenticationGate.FailedAuditAction).Count);
    }

    [Fact]
    public void APromptThatCannotRun_IsAFailure_NotAPass()
    {
        using var iso = new IsolatedDatabase();
        var (gate, fake) = Gate(required: true);
        fake.Throw = new System.ComponentModel.Win32Exception(5);
        var decision = gate.Confirm(iso.Db, Action, "specimen", "RA-1");
        Assert.False(decision.Allowed);
        Assert.Contains("could not be checked", decision.Message);
        Assert.Contains("Unavailable", Assert.Single(iso.Db.GetAuditEventsByAction(ReauthenticationGate.FailedAuditAction)).AfterJson);
    }

    [Fact]
    public void TheSetting_TransfersWithPreferences_ButOnlyAnAdministratorMayImportAChange()
    {
        using var iso = new IsolatedDatabase();
        iso.As("adm", () =>
        {
            iso.Db.SaveUser(new AppUser { Login = "adm", Initials = "AD", Role = UserRole.Administrator });
            iso.Db.SaveUser(new AppUser { Login = "sup", Initials = "SU", Role = UserRole.Supervisor });
            // Give supervisors Preferences, which still does not cover the password setting.
            iso.Db.SaveRolePermissions(iso.Db.GetRolePermissions().With(UserRole.Supervisor, Permission.ConfigurePreferences, true), "test");
        });
        var source = new LabSettings { RequireReauthentication = true, BackupIntervalHours = 6, BackupKeepCount = 30 };
        var json = PreferenceTransfer.Export(source, DateTime.Now);
        Assert.Contains("\"requireReauthentication\": true", json);
        Assert.Contains("\"backupIntervalHours\": 6", json);

        var target = new LabSettings();
        var preview = PreferenceTransfer.Preview(json, target);
        Assert.Contains(preview.Changes, c => c.Name == PreferenceTransfer.ReauthenticationSetting);
        iso.As("sup", () => Assert.Throws<UnauthorizedAccessException>(() =>
            PreferenceTransfer.Apply(iso.Db, target, preview, "file.json")));
        Assert.False(target.RequireReauthentication);

        iso.As("adm", () => PreferenceTransfer.Apply(iso.Db, target, preview, "file.json"));
        Assert.True(target.RequireReauthentication);
        Assert.Equal(6, target.BackupIntervalHours);
        Assert.Equal(30, target.BackupKeepCount);
    }
}
