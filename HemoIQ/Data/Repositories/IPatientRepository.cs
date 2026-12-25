using System;
using System.Collections.Generic;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data.Repositories
{
    /// <summary>
    /// Permanent patient records keyed by MRN.
    /// Implemented by <see cref="DatabaseService"/>; depend on this narrower interface when a class
    /// needs only this area.
    /// </summary>
    public interface IPatientRepository
    {
        List<Patient> GetAllPatients();

        Patient? GetPatient(string? mrn);

        /// <summary>
        /// Creates or updates the permanent patient record for an MRN.
        /// Audited with before and after values; not locked by a specimen's
        /// final call because it spans the patient's specimens.
        /// </summary>
        void SavePatient(Patient patient);
    }
}
