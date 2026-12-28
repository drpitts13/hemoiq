using System.Collections.Generic;
using HemoIQ.Models;

namespace HemoIQ.Data.Repositories
{
    /// <summary>
    /// Electronic signature manifestations (#25). Implemented by <see cref="DatabaseService"/>
    /// (DatabaseService.Signatures.cs). Signatures are written by the confirmation and the supervisor
    /// review themselves, never on their own.
    /// </summary>
    public interface ISignatureRepository
    {
        /// <summary>The signatures on a record, oldest first, withdrawn ones included.</summary>
        List<ElectronicSignature> GetSignatures(string entityType, string entityId);
    }
}
