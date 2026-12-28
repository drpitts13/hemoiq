using System.Collections.Generic;
using HemoIQ.Services;

namespace HemoIQ.Data.Repositories
{
    /// <summary>
    /// The keyed audit hash's key periods (#23). Implemented by <see cref="DatabaseService"/>
    /// (DatabaseService.AuditKeys.cs). Key material is never exposed through this interface.
    /// </summary>
    public interface IAuditKeyRepository
    {
        /// <summary>Every key period, oldest first (no key material).</summary>
        List<AuditKeyEpoch> GetAuditKeyEpochs();

        /// <summary>Starts a new key period. Administrator only; needs a reason; audited as <c>audit_key_started</c>.</summary>
        AuditKeyEpoch StartNewAuditKey(string reason, bool renew = true);
    }
}
