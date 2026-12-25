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
    }
}
