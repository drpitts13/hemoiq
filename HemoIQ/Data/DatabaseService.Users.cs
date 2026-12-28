using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using HemoIQ.Data.Providers;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data
{
    /// <summary>Registered users and their roles.</summary>
    public partial class DatabaseService
    {
        public List<AppUser> GetUsers()
        {
            var list = new List<AppUser>();
            using var cmd = CreateCommand();
            // SELECT * so the optional columns of later migrations (row_version, the in-app account
            // state) are read when present; the password hash and salt are never put on AppUser.
            cmd.CommandText = "SELECT * FROM users ORDER BY active DESC, login";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new AppUser
                {
                    Login = r.GetString(r.GetOrdinal("login")),
                    RowVersion = SafeGetLong(r, "row_version"),
                    Initials = r.GetString(r.GetOrdinal("initials")),
                    Name = SafeGetString(r, "name") ?? string.Empty,
                    Role = r.GetString(r.GetOrdinal("role")),
                    Active = SafeGetInt(r, "active", 1) != 0,
                    HasPassword = !string.IsNullOrEmpty(SafeGetString(r, "password_hash")),
                    MustChangePassword = SafeGetInt(r, "must_change_password") != 0,
                    FailedSignIns = SafeGetInt(r, "failed_sign_ins"),
                    LockedUntilUtc = SafeGetString(r, "locked_until_utc"),
                });
            return list;
        }

        /// <summary>
        /// Adds or updates a registered user. Requires Manage users (always allowed while
        /// no user exists). The first active user must be an Administrator, and the last
        /// active Administrator cannot be demoted or deactivated. Audited.
        /// </summary>
        public void SaveUser(AppUser user)
        {
            Services.AccessControl.Demand(this, Services.Permission.ManageUsers);
            var login = (user.Login ?? string.Empty).Trim();
            var initials = LabSettings.NormalizeInitials(user.Initials);
            if (login.Length == 0) throw new ArgumentException("Windows login is required.");
            if (initials.Length == 0) throw new ArgumentException("Initials are required.");
            if (!UserRole.IsValid(user.Role)) throw new ArgumentException($"Unknown role '{user.Role}'.");

            var users = GetUsers();
            var before = users.FirstOrDefault(u => string.Equals(u.Login, login, StringComparison.OrdinalIgnoreCase));
            if (before != null && user.RowVersion is long expected && before.RowVersion is long current && expected != current)
                throw new ConcurrencyConflictException(
                    $"User {login} was changed at another workstation after you opened it. Your changes were not saved. " +
                    "The list will be reloaded as it is now; review it and make your change again.");
            var otherActiveAdmins = users.Count(u => u.Active && u.Role == UserRole.Administrator &&
                !string.Equals(u.Login, login, StringComparison.OrdinalIgnoreCase));
            var willBeActiveAdmin = user.Active && user.Role == UserRole.Administrator;
            if (otherActiveAdmins == 0 && !willBeActiveAdmin)
                throw new InvalidOperationException(before == null && !users.Any(u => u.Active)
                    ? "The first user must be an active Administrator."
                    : "At least one active Administrator is required; this change would leave none.");
            if (users.Any(u => u.Active && string.Equals(u.Initials, initials, StringComparison.OrdinalIgnoreCase) &&
                               !string.Equals(u.Login, login, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException($"Initials {initials} already belong to another active user.");

            using var cmd = CreateCommand();
            cmd.CommandText = Sql(@"
                INSERT INTO users (login, initials, name, role, active) VALUES ($l, $i, $n, $r, $a)
                ON CONFLICT(login) DO UPDATE SET initials = $i, name = $n, role = $r, active = $a", @"
                UPDATE users WITH (UPDLOCK, SERIALIZABLE) SET initials = $i, name = $n, role = $r, active = $a WHERE login = $l;
                IF @@ROWCOUNT = 0
                    INSERT INTO users (login, initials, name, role, active) VALUES ($l, $i, $n, $r, $a);");
            cmd.Parameters.AddWithValue("$l", login);
            cmd.Parameters.AddWithValue("$i", initials);
            cmd.Parameters.AddWithValue("$n", (object?)(string.IsNullOrWhiteSpace(user.Name) ? null : user.Name.Trim()) ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$r", user.Role);
            cmd.Parameters.AddWithValue("$a", user.Active ? 1 : 0);
            cmd.ExecuteNonQuery();
            AppendAudit(before == null ? "add_user" : "update_user", "user", login, null,
                before == null ? null : JsonSerializer.Serialize(new { before.Initials, before.Name, before.Role, before.Active }),
                JsonSerializer.Serialize(new { Initials = initials, user.Name, user.Role, user.Active }));
        }

        // ── Configurable role permissions (#17) ─────────────────────────────

        /// <summary>The role-permission matrix last read from <c>role_permissions</c>; null until read or after a change.</summary>
        private volatile RolePermissionMatrix? _rolePermissions;

        /// <summary>
        /// The configured role-permission matrix (<c>role_permissions</c>). Cached; the cache is
        /// refreshed when <see cref="SaveRolePermissions"/> changes it.
        /// </summary>
        public RolePermissionMatrix GetRolePermissions()
        {
            var cached = _rolePermissions;
            if (cached != null) return cached;
            var grants = new List<(string, Permission)>();
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = "SELECT role, permission FROM role_permissions";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    if (Enum.TryParse<Permission>(r.GetString(1), ignoreCase: false, out var p) && Enum.IsDefined(p))
                        grants.Add((r.GetString(0), p));
            }
            return _rolePermissions = new RolePermissionMatrix(grants);
        }

        /// <summary>
        /// Replaces the role-permission matrix. Requires Manage users and a reason. Refused when the
        /// Administrator would lose user and role administration or the Read-only role would gain a
        /// permission that changes data (<see cref="AccessControl.Problem"/>). Audited with the
        /// matrix before and after; a save that changes nothing writes nothing.
        /// </summary>
        public void SaveRolePermissions(RolePermissionMatrix matrix, string reason, RolePermissionMatrix? expectedBefore = null)
        {
            ArgumentNullException.ThrowIfNull(matrix);
            Services.AccessControl.Demand(this, Services.Permission.ManageUsers);
            if (string.IsNullOrWhiteSpace(reason))
                throw new ReasonRequiredException("Enter the reason for changing role permissions.", new[] { "role permissions" });
            if (Services.AccessControl.Problem(matrix) is string problem)
                throw new InvalidOperationException(problem);
            _rolePermissions = null; // compare with what is stored now, not this workstation's cache
            var before = GetRolePermissions();
            if (expectedBefore != null && !before.SameAs(expectedBefore))
                throw new ConcurrencyConflictException(
                    "Role permissions were changed at another workstation after you opened Roles and Permissions. " +
                    "Your changes were not saved. The grid will be reloaded as it is now; review it and make your change again.");
            if (before.SameAs(matrix)) return;
            try
            {
                RunInTransaction(() =>
                {
                    ExecNonQuery("DELETE FROM role_permissions");
                    InsertRolePermissions(matrix);
                    AppendAudit("update_role_permissions", "role_permissions", "matrix", reason.Trim(),
                        before.ToJson(), matrix.ToJson());
                });
            }
            finally
            {
                _rolePermissions = null;
            }
        }

        private void InsertRolePermissions(RolePermissionMatrix matrix)
        {
            foreach (var (role, permission) in matrix.AllGrants())
            {
                using var cmd = CreateCommand();
                cmd.CommandText = "INSERT INTO role_permissions (role, permission) VALUES ($r, $p)";
                cmd.Parameters.AddWithValue("$r", role);
                cmd.Parameters.AddWithValue("$p", permission.ToString());
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Migration: the users table accepts the Medical Director role, and role_permissions holds
        /// the role-permission matrix, seeded with the grants that were fixed in code before.
        /// </summary>
        private void MigrateRolePermissions()
        {
            ExecNonQuery(@"
                CREATE TABLE users_v3 (
                    login TEXT PRIMARY KEY COLLATE NOCASE CHECK (length(login) BETWEEN 1 AND 128),
                    initials TEXT NOT NULL CHECK (length(initials) BETWEEN 1 AND 12),
                    name TEXT,
                    role TEXT NOT NULL CHECK (role IN ('technologist','supervisor','medical_director','administrator','readonly')),
                    active INTEGER NOT NULL DEFAULT 1
                )");
            ExecNonQuery("INSERT INTO users_v3 (login, initials, name, role, active) SELECT login, initials, name, role, active FROM users");
            ExecNonQuery("DROP TABLE users");
            ExecNonQuery("ALTER TABLE users_v3 RENAME TO users");
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS role_permissions (
                    role TEXT NOT NULL CHECK (role IN ('technologist','supervisor','medical_director','administrator','readonly')),
                    permission TEXT NOT NULL CHECK (length(permission) BETWEEN 1 AND 64),
                    PRIMARY KEY (role, permission)
                )");
            _rolePermissions = null;
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*) FROM role_permissions";
                if (Convert.ToInt64(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) > 0)
                    return; // a re-run keeps the matrix the laboratory configured
            }
            InsertRolePermissions(RolePermissionMatrix.Defaults);
        }
    }
}
