using System;
using System.Collections.Generic;
using HemoIQ.Models;

namespace HemoIQ.Data.Repositories
{
    /// <summary>
    /// Antibody titers recorded on specimens.
    /// Implemented by <see cref="DatabaseService"/>; depend on this narrower interface when a class
    /// needs only this area.
    /// </summary>
    public interface ITiterRepository
    {
        /// <summary>Titers recorded on one specimen, oldest first.</summary>
        List<TiterResult> GetTiterResults(string specimenId);

        /// <summary>Titers recorded on every specimen with this MRN, oldest first.</summary>
        List<TiterResult> GetTiterResultsByMrn(string mrn);

        /// <summary>Every recorded titer, oldest first.</summary>
        List<TiterResult> GetAllTiterResults();

        /// <summary>Records a titer (validated, audited); returns the new id.</summary>
        int AddTiterResult(TiterResult titer);

        /// <summary>Deletes a recorded titer with a reason. Audited.</summary>
        void DeleteTiterResult(int id, string reason);
    }
}
