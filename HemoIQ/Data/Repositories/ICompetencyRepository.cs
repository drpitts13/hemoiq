using System;
using System.Collections.Generic;
using HemoIQ.Models;

namespace HemoIQ.Data.Repositories
{
    /// <summary>
    /// Competency results from training mode, and the training-database marker.
    /// Implemented by <see cref="DatabaseService"/>; depend on this narrower interface when a class
    /// needs only this area.
    /// </summary>
    public interface ICompetencyRepository
    {
        /// <summary>True when this file is a training workspace, never patient data.</summary>
        bool IsTrainingDatabase { get; }

        /// <summary>Marks a new database in the training folder as a training workspace.</summary>
        void MarkAsTrainingDatabase();

        /// <summary>Records a finished competency session (refused on a training database). Audited.</summary>
        int AddCompetencyRecord(CompetencyRecord record);

        /// <summary>Every competency record, newest first.</summary>
        List<CompetencyRecord> GetCompetencyRecords();
    }
}
