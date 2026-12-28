using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>
/// Scenarios shared by the SQLite tests (<see cref="Round2SharedDatabaseTests"/>) and the SQL Server
/// tests (SqlServerRound2Tests): optimistic concurrency on every edit (#22), keyed audit hash (#23),
/// in-app accounts (#24), electronic signatures (#25), archiving the inventory (#31) and the
/// reporting views (#34). <c>other</c> is a second workstation on the same database.
/// Only test passwords are used.
/// </summary>
internal static class Round2Scenarios
{
    /// <summary>A test-only password; never a real credential.</summary>
    public const string TestPassword = "test-pass-Alpha-1";
    public const string TestPassword2 = "test-pass-Bravo-2";

    public static void EveryEdit_RefusesAStaleSave(DatabaseService me, DatabaseService other)
    {
        // Patient
        me.SavePatient(new Patient { Mrn = "MRN-CC", Name = "First" });
        var p = me.GetPatient("MRN-CC")!;
        other.SavePatient(new Patient { Mrn = "MRN-CC", Name = "Other", RowVersion = other.GetPatient("MRN-CC")!.RowVersion });
        Assert.Throws<ConcurrencyConflictException>(() =>
            me.SavePatient(new Patient { Mrn = "MRN-CC", Name = "Mine", RowVersion = p.RowVersion }));
        Assert.Equal("Other", me.GetPatient("MRN-CC")!.Name);
        // A save from the version just read goes through.
        me.SavePatient(new Patient { Mrn = "MRN-CC", Name = "Mine", RowVersion = me.GetPatient("MRN-CC")!.RowVersion });
        Assert.Equal("Mine", other.GetPatient("MRN-CC")!.Name);

        // Panel details
        var panelId = me.AddPanel("Lot CC", "L-CC", "V", 3, null, false);
        var panel = me.GetPanel(panelId)!;
        other.UpdatePanel(panelId, "Renamed elsewhere", "L-CC", "V", 3, null, false, expectedRowVersion: other.GetPanel(panelId)!.RowVersion);
        Assert.Throws<ConcurrencyConflictException>(() =>
            me.UpdatePanel(panelId, "Mine", "L-CC", "V", 3, null, false, expectedRowVersion: panel.RowVersion));
        Assert.Equal("Renamed elsewhere", me.GetPanel(panelId)!.Name);

        // Reaction grades
        me.AddSpecimen("CC-1", "serum", null);
        me.LinkSpecimenPanel("CC-1", panelId);
        var runId = me.GetOrCreateDefaultRun("CC-1", panelId);
        var loaded = RunVersion(me, "CC-1", panelId, runId);
        other.SaveReactions(runId, new[] { new ReactionInput("1", "0", "0", "2+", "NT") }, null, RunVersion(other, "CC-1", panelId, runId));
        Assert.Throws<ConcurrencyConflictException>(() =>
            me.SaveReactions(runId, new[] { new ReactionInput("1", "0", "0", "0", "2+") }, null, loaded));
        Assert.Equal("2+", me.GetReactions("CC-1", panelId).Single(r => r.CellNumber == "1").AHG);
        me.SaveReactions(runId, new[] { new ReactionInput("1", "0", "0", "1+", "NT") }, "Corrected", RunVersion(me, "CC-1", panelId, runId));

        // Rules: update and delete
        var ruleId = me.AddRule("CC rule", null, "anti-K", null, false, 3);
        var rule = me.GetRule(ruleId)!;
        other.UpdateRule(ruleId, "CC rule (edited)", null, "anti-K", null, false, 2, expectedRowVersion: other.GetRule(ruleId)!.RowVersion);
        Assert.Throws<ConcurrencyConflictException>(() =>
            me.UpdateRule(ruleId, "CC rule mine", null, "anti-K", null, false, 3, expectedRowVersion: rule.RowVersion));
        Assert.Throws<ConcurrencyConflictException>(() => me.DeleteRule(ruleId, rule.RowVersion));
        Assert.NotNull(me.GetRule(ruleId));
        me.DeleteRule(ruleId, me.GetRule(ruleId)!.RowVersion);
        Assert.Null(other.GetRule(ruleId));

        // Specimen (record edit through the save service's check)
        var spec = me.GetSpecimen("CC-1")!;
        other.UpdateSpecimenMrn("CC-1", "MRN-CC");
        Assert.Throws<ConcurrencyConflictException>(() => SpecimenSaveService.Save(me, new SpecimenEdit
        {
            AccessionNumber = "CC-1", Notes = "mine", ExpectedRowVersion = spec.RowVersion,
        }, isNew: false));
        Assert.Equal("MRN-CC", me.GetSpecimen("CC-1")!.Mrn);
        Assert.NotEqual("mine", me.GetSpecimen("CC-1")!.Notes);
    }

    private static long? RunVersion(DatabaseService db, string acc, int panelId, int runId) =>
        db.GetPanelRuns(acc, panelId).Single(r => r.RunId == runId).RowVersion;

    public static void UsersAndRolePermissions_RefuseAStaleSave(DatabaseService me, DatabaseService other)
    {
        me.As("cc-admin", () =>
        {
            me.SaveUser(new AppUser { Login = "cc-admin", Initials = "CA", Name = "CC Admin", Role = UserRole.Administrator, Active = true });
            me.SaveUser(new AppUser { Login = "cc-tech", Initials = "CT", Name = "CC Tech", Role = UserRole.Technologist, Active = true });
        });
        var shown = me.GetUsers().Single(u => u.Login == "cc-tech");
        other.As("cc-admin", () => other.SaveUser(new AppUser
        {
            Login = "cc-tech", Initials = "CT", Name = "Renamed", Role = UserRole.Technologist, Active = true,
            RowVersion = other.GetUsers().Single(u => u.Login == "cc-tech").RowVersion,
        }));
        Assert.Throws<ConcurrencyConflictException>(() => me.As("cc-admin", () => me.SaveUser(new AppUser
        {
            Login = "cc-tech", Initials = "CT", Name = "Mine", Role = UserRole.Supervisor, Active = true, RowVersion = shown.RowVersion,
        })));
        Assert.Equal("Renamed", me.GetUsers().Single(u => u.Login == "cc-tech").Name);

        var opened = me.GetRolePermissions();
        other.As("cc-admin", () => other.SaveRolePermissions(
            other.GetRolePermissions().With(UserRole.Technologist, Permission.SupervisorReview, true), "Test change elsewhere"));
        Assert.Throws<ConcurrencyConflictException>(() => me.As("cc-admin", () => me.SaveRolePermissions(
            opened.With(UserRole.Technologist, Permission.ExportDeidentifiedCases, true), "Test stale change", opened)));
        Assert.True(me.GetRolePermissions().Grants(UserRole.Technologist, Permission.SupervisorReview));
        Assert.False(me.GetRolePermissions().Grants(UserRole.Technologist, Permission.ExportDeidentifiedCases));
    }

    // ── #24 In-app accounts ──────────────────────────────────────────────

    public static void Accounts_SignIn_Lockout_ForcedChange(DatabaseService db, Func<string> rawUsersAndAudit)
    {
        db.As("acct-admin", () =>
        {
            db.SaveUser(new AppUser { Login = "acct-admin", Initials = "AA", Name = "Account Admin", Role = UserRole.Administrator, Active = true });
            db.SaveUser(new AppUser { Login = "acct-tech", Initials = "AT", Name = "Account Tech", Role = UserRole.Technologist, Active = true });
            // Turning HemoIQ accounts on needs the Administrator's own password first.
            Assert.Throws<InvalidOperationException>(() => db.SetSignInMode(SignInMode.InApp, "Shared bench PCs"));
            db.SetUserPassword("acct-admin", TestPassword, mustChange: false);
            Assert.Throws<ReasonRequiredException>(() => db.SetSignInMode(SignInMode.InApp, " "));
            db.SetSignInMode(SignInMode.InApp, "Shared bench PCs");
            Assert.Throws<ArgumentException>(() => db.SetUserPassword("acct-tech", "short"));
            db.SetUserPassword("acct-tech", TestPassword);
        });
        Assert.True(db.InAppAccountsEnabled);
        // A technologist cannot set passwords.
        Assert.Throws<UnauthorizedAccessException>(() => db.As("acct-tech", () => db.SetUserPassword("acct-admin", TestPassword2)));

        db.Session.CurrentLogin = "";
        // Unknown user and wrong password: refused with the same words; wrong passwords count.
        Assert.Equal(SignInOutcome.UnknownUser, db.SignIn("nobody", TestPassword).Outcome);
        Assert.Equal(SignInOutcome.WrongPassword, db.SignIn("acct-tech", "wrong-password-1").Outcome);
        Assert.Equal("", db.Session.CurrentLogin);
        // The Administrator's first password must be changed before working.
        var first = db.SignIn("acct-tech", TestPassword);
        Assert.Equal(SignInOutcome.MustChangePassword, first.Outcome);
        Assert.Equal("", db.Session.CurrentLogin);
        Assert.Equal(SignInOutcome.WrongPassword, db.ChangeOwnPassword("acct-tech", TestPassword, TestPassword).Outcome);
        Assert.True(db.ChangeOwnPassword("acct-tech", TestPassword, TestPassword2).Succeeded);
        Assert.Equal(SignInOutcome.Success, db.SignIn("acct-tech", TestPassword2).Outcome);
        Assert.Equal("acct-tech", db.Session.CurrentLogin);
        db.SignOut();
        Assert.Equal("", db.Session.CurrentLogin);

        // Five failures in a row lock the account, even against the right password.
        for (var i = 0; i < PasswordPolicy.LockoutThreshold - 1; i++)
            Assert.Equal(SignInOutcome.WrongPassword, db.SignIn("acct-tech", "wrong-password-" + i).Outcome);
        Assert.Equal(SignInOutcome.LockedOut, db.SignIn("acct-tech", "wrong-password-x").Outcome);
        Assert.Equal(SignInOutcome.LockedOut, db.SignIn("acct-tech", TestPassword2).Outcome);
        Assert.Equal("Locked", db.GetUsers().Single(u => u.Login == "acct-tech").PasswordLabel);
        Assert.Single(db.GetAuditEventsByAction("account_locked"));
        db.As("acct-admin", () => db.UnlockAccount("acct-tech"));
        Assert.Equal(SignInOutcome.Success, db.VerifyUserPassword("acct-tech", TestPassword2).Outcome);

        // Audited without the password; nothing stores a password in plain text.
        Assert.NotEmpty(db.GetAuditEventsByAction("sign_in"));
        Assert.NotEmpty(db.GetAuditEventsByAction("sign_in_failed"));
        Assert.NotEmpty(db.GetAuditEventsByAction("set_password"));
        Assert.NotEmpty(db.GetAuditEventsByAction("change_password"));
        var raw = rawUsersAndAudit();
        Assert.DoesNotContain(TestPassword, raw, StringComparison.Ordinal);
        Assert.DoesNotContain(TestPassword2, raw, StringComparison.Ordinal);
        Assert.DoesNotContain("wrong-password", raw, StringComparison.Ordinal);

        // Back to Windows logins.
        db.As("acct-admin", () => db.SetSignInMode(SignInMode.Windows, "Test over"));
        Assert.False(db.InAppAccountsEnabled);
    }

    // ── #25 Electronic signatures ────────────────────────────────────────

    public static void Signatures_AreRecorded_Shown_AndWithdrawn(IsolatedDatabase iso)
    {
        var db = iso.Db;
        db.As("sig-admin", () =>
        {
            db.SaveUser(new AppUser { Login = "sig-admin", Initials = "SA", Name = "Sam Admin", Role = UserRole.Administrator, Active = true });
            db.SaveUser(new AppUser { Login = "sig-tech", Initials = "ST", Name = "Tess Tech", Role = UserRole.Technologist, Active = true });
            db.SaveUser(new AppUser { Login = "sig-sup", Initials = "SS", Name = "Sue Supervisor", Role = UserRole.Supervisor, Active = true });
        });
        db.As("sig-tech", () =>
        {
            db.AddSpecimen("SIG-1", "serum", null);
            db.Session.LastReauthenticatedUtc = DateTime.UtcNow;
            db.SetSpecimenFinalCall("SIG-1", "anti-K", null, "ST");
        });
        var identified = Assert.Single(db.GetSignatures("specimen", "SIG-1"));
        Assert.Equal(ElectronicSignature.IdentifiedBy, identified.Meaning);
        Assert.Equal("Tess Tech", identified.SignerName);
        Assert.Equal("sig-tech", identified.SignerLogin);
        Assert.True(identified.Reauthenticated);
        Assert.Equal("anti-K", identified.Signed);
        Assert.True(DateTime.TryParse(identified.SignedAtUtc, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind, out _));
        Assert.Contains("Identified by Tess Tech (sig-tech)", identified.Manifestation);
        Assert.Contains("UTC", identified.Manifestation);

        db.Session.LastReauthenticatedUtc = null;
        db.As("sig-sup", () => db.SetSpecimenSupervisorReview("SIG-1", "SS"));
        var signatures = db.GetSignatures("specimen", "SIG-1");
        Assert.Equal(2, signatures.Count);
        Assert.Equal(ElectronicSignature.ReviewedBy, signatures[1].Meaning);
        Assert.Equal("Sue Supervisor", signatures[1].SignerName);
        Assert.False(signatures[1].Reauthenticated);
        Assert.Equal(2, db.GetAuditEventsByAction(DatabaseService.SignatureAuditAction).Count);

        var report = iso.Reports.GeneratePreviewText(ReportType.ClinicalIdentification, "SIG-1");
        Assert.Contains("Electronic signatures:", report);
        Assert.Contains("Identified by Tess Tech (sig-tech)", report);
        Assert.Contains("Reviewed by Sue Supervisor (sig-sup)", report);

        db.As("sig-sup", () => db.ClearSpecimenFinalCall("SIG-1", "Re-evaluate"));
        Assert.All(db.GetSignatures("specimen", "SIG-1"), s => Assert.Equal(ElectronicSignature.Withdrawn, s.Status));
        Assert.DoesNotContain("Electronic signatures:", iso.Reports.GeneratePreviewText(ReportType.ClinicalIdentification, "SIG-1"));
    }

    // ── #31 Inventory in archives ────────────────────────────────────────

    public static void Archive_CarriesInventory_AndRestoresIt(DatabaseService db, Func<DatabaseService> openOther)
    {
        db.AddSpecimen("INV-OLD", "serum", null, createdDate: "2020-03-01");
        var vial = db.AddSelectedCell(new SelectedCellVial
        {
            CellLabel = "Jk null test vial", VialCount = 2,
            Antigens = SelectedCellInventory.ParseProfile("Jk(a-b-)"),
        });
        db.AddCompetencyRecord(new CompetencyRecord
        {
            TraineeLogin = "trainee", CompletedAt = "2026-11-20 10:00", Cases = "T01", CaseCount = 1, CorrectCount = 1, ScorePercent = 100,
        });
        var withInventory = Path.Combine(Path.GetTempPath(), $"hemoiq_inv_{Guid.NewGuid():N}.db");
        var without = Path.Combine(Path.GetTempPath(), $"hemoiq_noinv_{Guid.NewGuid():N}.db");
        try
        {
            db.PurgeSpecimensCreatedBefore("2024-01-01", withInventory);
            // They stay live.
            Assert.Single(db.GetSelectedCells());
            Assert.Single(db.GetCompetencyRecords());
            using (var file = new DatabaseService(withInventory))
            {
                Assert.Equal("Jk null test vial", Assert.Single(file.GetSelectedCells()).CellLabel);
                Assert.Single(file.GetCompetencyRecords());
            }

            // Restore into a database without them brings them back; with the option off it does not.
            using (var other = openOther())
            {
                other.RestoreArchive(withInventory, includeInventory: false);
                Assert.Empty(other.GetSelectedCells());
                other.RestoreArchive(withInventory);
                Assert.Single(other.GetSelectedCells());
                Assert.Single(other.GetCompetencyRecords());
                // Restoring again changes nothing: a live row wins.
                other.RestoreArchive(withInventory);
                Assert.Single(other.GetSelectedCells());
            }

            db.AddSpecimen("INV-OLD2", "serum", null, createdDate: "2020-03-01");
            db.PurgeSpecimensCreatedBefore("2024-01-01", without, includeInventory: false);
            using (var file = new DatabaseService(without))
            {
                Assert.Empty(file.GetSelectedCells());
                Assert.Empty(file.GetCompetencyRecords());
            }
            Assert.Contains(db.GetSelectedCells(), v => v.Id == vial);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (var f in new[] { withInventory, without })
                try { File.Delete(f); } catch (IOException) { }
        }
    }

    // ── #34 Reporting views ──────────────────────────────────────────────

    public static void SeedForViews(DatabaseService db)
    {
        db.AddSpecimen("VW-1", "serum", null);
        db.UpdateSpecimenCollection("VW-1", "2026-12-01 08:00", "2026-12-01 09:00");
        db.SetSpecimenFinalCall("VW-1", "anti-E; anti-K", null, "TE", identifiedAt: new DateTime(2026, 12, 1, 15, 30, 0));
        db.AddSpecimen("VW-2", "serum", null);
        db.SetSpecimenFinalCall("VW-2", "anti-K", null, "TE", identifiedAt: new DateTime(2026, 12, 2, 10, 0, 0));
        db.AddSpecimen("VW-3", "serum", null);
    }
}
