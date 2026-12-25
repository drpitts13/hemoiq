using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;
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
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT login, initials, name, role, active FROM users ORDER BY active DESC, login";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new AppUser
                {
                    Login = r.GetString(0),
                    Initials = r.GetString(1),
                    Name = r.IsDBNull(2) ? string.Empty : r.GetString(2),
                    Role = r.GetString(3),
                    Active = r.GetInt32(4) != 0,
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

            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO users (login, initials, name, role, active) VALUES ($l, $i, $n, $r, $a)
                ON CONFLICT(login) DO UPDATE SET initials = $i, name = $n, role = $r, active = $a";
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
    }
}
