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

        /// <summary>The patient's structured molecular genotype, one entry per gene, in gene order.</summary>
        List<PatientGenotypeEntry> GetPatientGenotype(string? mrn);

        /// <summary>
        /// Stores the genes of one confirmed molecular genotyping report for a patient in one transaction,
        /// replacing earlier entries for the same genes. Requires RecordResults; audited with before and
        /// after values. Genes not in the report are kept.
        /// </summary>
        void SavePatientGenotype(string mrn, string sampleId, string sourceFile, IReadOnlyList<PatientGenotypeEntry> entries);
    }
}
