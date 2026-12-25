using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using Microsoft.Data.Sqlite;

namespace HemoIQ.Tests;

/// <summary>Configurable role-permission matrix and the Medical Director role (#17).</summary>
public class RolePermissionTests
{
    /// <summary>The grants that were fixed in AccessControl before the matrix became configurable.</summary>
    private static readonly Dictionary<Permission, string[]> OldFixedGrants = new()
    {
        [Permission.SupervisorReview] = new[] { UserRole.Supervisor, UserRole.Administrator },
        [Permission.ClearIdentification] = new[] { UserRole.Supervisor, UserRole.Administrator },
        [Permission.ReinstateInvestigation] = new[] { UserRole.Supervisor, UserRole.Administrator },
        [Permission.ConfigurePreferences] = new[] { UserRole.Administrator },
        [Permission.ConfigureRules] = new[] { UserRole.Supervisor, UserRole.Administrator },
        [Permission.ManageUsers] = new[] { UserRole.Administrator },
        [Permission.PurgeData] = new[] { UserRole.Administrator },
        [Permission.RecordResults] = new[] { UserRole.Technologist, UserRole.Supervisor, UserRole.Administrator },
    };

    private static IsolatedDatabase WithRegistry()
    {
        var iso = new IsolatedDatabase();
        iso.Db.AddSpecimen("RP-1", "serum", null);
        iso.As("adm", () =>
        {
            iso.Db.SaveUser(new AppUser { Login = "adm", Initials = "AD", Name = "Admin", Role = UserRole.Administrator });
            iso.Db.SaveUser(new AppUser { Login = "sup", Initials = "SU", Name = "Sup", Role = UserRole.Supervisor });
            iso.Db.SaveUser(new AppUser { Login = "md", Initials = "MD", Name = "Director", Role = UserRole.MedicalDirector });
            iso.Db.SaveUser(new AppUser { Login = "tech", Initials = "TE", Name = "Tech", Role = UserRole.Technologist });
            iso.Db.SaveUser(new AppUser { Login = "view", Initials = "VW", Name = "Viewer", Role = UserRole.ReadOnly });
        });
        return iso;
    }

    [Fact]
    public void StoredDefaults_EqualTheOldFixedMatrix_ForTheExistingRoles()
    {
        using var iso = new IsolatedDatabase();
        var matrix = iso.Db.GetRolePermissions();
        Assert.True(matrix.SameAs(RolePermissionMatrix.Defaults));
        var oldRoles = new[] { UserRole.Technologist, UserRole.Supervisor, UserRole.Administrator, UserRole.ReadOnly };
        foreach (var (permission, roles) in OldFixedGrants)
            foreach (var role in oldRoles)
                Assert.True(roles.Contains(role) == matrix.Grants(role, permission), $"{role} / {permission}");
        // The new permission: Supervisor and above.
        Assert.Equal(new[] { UserRole.Supervisor, UserRole.MedicalDirector, UserRole.Administrator },
            matrix.RolesWith(Permission.ExportDeidentifiedCases));
        Assert.All(Enum.GetValues<Permission>(), p => Assert.False(matrix.Grants(UserRole.ReadOnly, p)));
    }

    [Fact]
    public void MedicalDirector_HasTheSupervisorsPermissions_ButNotUserAdministration()
    {
        var m = RolePermissionMatrix.Defaults;
        foreach (var p in Enum.GetValues<Permission>())
            Assert.Equal(m.Grants(UserRole.Supervisor, p), m.Grants(UserRole.MedicalDirector, p));
        Assert.False(m.Grants(UserRole.MedicalDirector, Permission.ManageUsers));

        using var iso = WithRegistry();
        iso.As("tech", () => iso.Db.SetSpecimenFinalCall("RP-1", "anti-E", null, "TE"));
        iso.As("md", () => iso.Db.SetSpecimenSupervisorReview("RP-1", "MD"));
        Assert.Equal("MD", iso.Db.GetSpecimen("RP-1")!.ReviewedBy);
        iso.As("md", () => Assert.Throws<UnauthorizedAccessException>(() =>
            iso.Db.SaveUser(new AppUser { Login = "x", Initials = "XX", Role = UserRole.Technologist })));
    }

    [Fact]
    public void AnEdit_TakesEffectAtOnce_AndIsAudited()
    {
        using var iso = WithRegistry();
        Assert.False(iso.As("tech", () => AccessControl.Can(iso.Db, Permission.ConfigureRules)));
        var edited = iso.Db.GetRolePermissions().With(UserRole.Technologist, Permission.ConfigureRules, true);
        iso.As("adm", () => iso.Db.SaveRolePermissions(edited, "technologists maintain rules here"));
        Assert.True(iso.As("tech", () => AccessControl.Can(iso.Db, Permission.ConfigureRules)));

        var ev = Assert.Single(iso.Db.GetAuditEventsByAction("update_role_permissions"));
        Assert.Equal("adm", ev.Operator);
        Assert.Equal("technologists maintain rules here", ev.Reason);
        Assert.DoesNotContain("ConfigureRules", Section(ev.BeforeJson!, UserRole.Technologist));
        Assert.Contains("ConfigureRules", Section(ev.AfterJson!, UserRole.Technologist));

        // A fresh database object on the same file reads the stored matrix.
        using var again = new DatabaseService(iso.DbPath, new SessionContext("tech"));
        Assert.True(AccessControl.Can(again, Permission.ConfigureRules));

        // Saving the same matrix again writes nothing.
        iso.As("adm", () => iso.Db.SaveRolePermissions(edited, "again"));
        Assert.Single(iso.Db.GetAuditEventsByAction("update_role_permissions"));
    }

    private static string Section(string json, string role)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        return doc.RootElement.GetProperty(role).GetRawText();
    }

    [Fact]
    public void RemovingAGrant_IsEnforced_WithAMessageNamingTheRolesThatHoldIt()
    {
        using var iso = WithRegistry();
        var edited = iso.Db.GetRolePermissions().With(UserRole.Supervisor, Permission.ClearIdentification, false);
        iso.As("adm", () => iso.Db.SaveRolePermissions(edited, "only the director clears"));
        iso.As("tech", () => iso.Db.SetSpecimenFinalCall("RP-1", "anti-E", null, "TE"));
        var ex = iso.As("sup", () => Assert.Throws<UnauthorizedAccessException>(() => iso.Db.ClearSpecimenFinalCall("RP-1", "wrong")));
        Assert.Contains("This requires the Medical Director or Administrator role.", ex.Message);
        iso.As("md", () => iso.Db.ClearSpecimenFinalCall("RP-1", "wrong"));
        Assert.False(iso.Db.GetSpecimen("RP-1")!.HasFinalCall);
    }

    [Fact]
    public void LockoutGuards_AdministratorKeepsUserAdministration_ReadOnlyNeverWrites()
    {
        using var iso = WithRegistry();
        var current = iso.Db.GetRolePermissions();
        iso.As("adm", () =>
        {
            var noAdmin = Assert.Throws<InvalidOperationException>(() =>
                iso.Db.SaveRolePermissions(current.With(UserRole.Administrator, Permission.ManageUsers, false), "oops"));
            Assert.Contains("must keep Manage users and roles", noAdmin.Message);
            foreach (var write in AccessControl.WritePermissions)
                Assert.Throws<InvalidOperationException>(() =>
                    iso.Db.SaveRolePermissions(current.With(UserRole.ReadOnly, write, true), "oops"));
        });
        Assert.Empty(iso.Db.GetAuditEventsByAction("update_role_permissions"));
        Assert.True(iso.Db.GetRolePermissions().SameAs(current));
        Assert.True(AccessControl.FixedGrant(UserRole.Administrator, Permission.ManageUsers));
        Assert.False(AccessControl.FixedGrant(UserRole.ReadOnly, Permission.RecordResults));
        Assert.Null(AccessControl.FixedGrant(UserRole.ReadOnly, Permission.ExportDeidentifiedCases));
    }

    [Fact]
    public void OnlyUserAdministrators_MayChangeTheMatrix_AndAReasonIsRequired()
    {
        using var iso = WithRegistry();
        var edited = iso.Db.GetRolePermissions().With(UserRole.Technologist, Permission.PurgeData, true);
        iso.As("sup", () => Assert.Throws<UnauthorizedAccessException>(() => iso.Db.SaveRolePermissions(edited, "because")));
        iso.As("md", () => Assert.Throws<UnauthorizedAccessException>(() => iso.Db.SaveRolePermissions(edited, "because")));
        iso.As("adm", () => Assert.Throws<ReasonRequiredException>(() => iso.Db.SaveRolePermissions(edited, "  ")));
        Assert.Empty(iso.Db.GetAuditEventsByAction("update_role_permissions"));
    }

    [Fact]
    public void RestoreDefaults_PutsTheShippedMatrixBack()
    {
        using var iso = WithRegistry();
        iso.As("adm", () =>
        {
            iso.Db.SaveRolePermissions(RolePermissionMatrix.Defaults.With(UserRole.Technologist, Permission.PurgeData, true), "trial");
            iso.Db.SaveRolePermissions(RolePermissionMatrix.Defaults, "restore defaults");
        });
        Assert.True(iso.Db.GetRolePermissions().SameAs(RolePermissionMatrix.Defaults));
        Assert.Equal(2, iso.Db.GetAuditEventsByAction("update_role_permissions").Count);
    }

    [Fact]
    public void OldDatabase_UsersKeepTheirRoles_AndAcceptTheMedicalDirectorRole()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hemoiq-md-{Guid.NewGuid():N}.db");
        try
        {
            using (var conn = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
                    CREATE TABLE users (
                        login TEXT PRIMARY KEY COLLATE NOCASE CHECK (length(login) BETWEEN 1 AND 128),
                        initials TEXT NOT NULL CHECK (length(initials) BETWEEN 1 AND 12),
                        name TEXT,
                        role TEXT NOT NULL CHECK (role IN ('technologist','supervisor','administrator','readonly')),
                        active INTEGER NOT NULL DEFAULT 1);
                    INSERT INTO users (login, initials, name, role, active) VALUES ('adm', 'AD', 'Admin', 'administrator', 1),
                                                                               ('view', 'VW', NULL, 'readonly', 1);";
                cmd.ExecuteNonQuery();
            }
            using var db = new DatabaseService(path);
            Assert.Equal(2, db.GetUsers().Count);
            Assert.True(db.GetRolePermissions().SameAs(RolePermissionMatrix.Defaults));
            db.As("adm", () => db.SaveUser(new AppUser { Login = "md", Initials = "MD", Role = UserRole.MedicalDirector }));
            Assert.Equal(UserRole.MedicalDirector, db.GetUsers().Single(u => u.Login == "md").Role);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try { File.Delete(path); } catch (IOException) { }
        }
    }
}
