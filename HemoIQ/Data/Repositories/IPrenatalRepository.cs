using System;
using HemoIQ.Models;

namespace HemoIQ.Data.Repositories
{
    /// <summary>
    /// Prenatal (HDFN) details recorded on a specimen.
    /// Implemented by <see cref="DatabaseService"/>; depend on this narrower interface when a class
    /// needs only this area.
    /// </summary>
    public interface IPrenatalRepository
    {
        PrenatalRecord? GetPrenatalRecord(string specimenId);

        /// <summary>Creates or updates the prenatal record of a specimen. Validated and audited.</summary>
        void SavePrenatalRecord(PrenatalRecord record);
    }
}
