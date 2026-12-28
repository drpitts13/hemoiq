using System;
using System.Collections.Generic;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data.Repositories
{
    /// <summary>
    /// Registered users and their roles.
    /// Implemented by <see cref="DatabaseService"/>; depend on this narrower interface when a class
    /// needs only this area.
    /// </summary>
    public interface IUserRepository
    {
        List<AppUser> GetUsers();

        /// <summary>
        /// Adds or updates a registered user. Requires Manage users (always allowed while
        /// no user exists). The first active user must be an Administrator, and the last
        /// active Administrator cannot be demoted or deactivated. Audited.
        /// </summary>
        void SaveUser(AppUser user);

        /// <summary>The configured role-permission matrix (cached; refreshed when it changes).</summary>
        RolePermissionMatrix GetRolePermissions();

        /// <summary>
        /// Replaces the role-permission matrix. Requires Manage users and a reason; refuses a matrix that
        /// takes user administration from the Administrator or gives the Read-only role a write
        /// permission. Audited with before and after.
        /// </summary>
        /// <remarks>With <paramref name="expectedBefore"/> (the matrix the screen showed), refused with
        /// <see cref="ConcurrencyConflictException"/> when another workstation changed it meanwhile.</remarks>
        void SaveRolePermissions(RolePermissionMatrix matrix, string reason, RolePermissionMatrix? expectedBefore = null);
    }
}
