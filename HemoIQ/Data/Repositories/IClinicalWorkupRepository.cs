using System.Collections.Generic;
using HemoIQ.Models;

namespace HemoIQ.Data.Repositories
{
    /// <summary>
    /// Clinical workflow records (round 2 #11-19): RhIG doses, anti-CD38 therapy, adsorbed aliquots,
    /// special product requirements, critical-result calls and second-technologist grid reviews.
    /// Implemented by <see cref="DatabaseService"/>; every write is validated, permission-checked and audited.
    /// </summary>
    public interface IClinicalWorkupRepository
    {
        /// <summary>RhIG doses recorded for the patient, oldest first.</summary>
        List<RhigDose> GetRhigDoses(string? mrn);

        /// <summary>Records an RhIG dose (audited); returns the new id.</summary>
        int AddRhigDose(RhigDose dose);

        /// <summary>Deletes an RhIG dose with a reason (audited).</summary>
        void DeleteRhigDose(int id, string reason);

        /// <summary>The patient's medication flags, or null.</summary>
        PatientMedication? GetPatientMedication(string? mrn);

        /// <summary>Saves the patient's anti-CD38 therapy flag (audited).</summary>
        void SavePatientMedication(PatientMedication medication);

        /// <summary>Adsorbed aliquots of the specimen, oldest first.</summary>
        List<AdsorptionAliquot> GetAdsorptionAliquots(string specimenId);

        /// <summary>Records an adsorbed aliquot (audited); returns the new id.</summary>
        int AddAdsorptionAliquot(AdsorptionAliquot aliquot);

        /// <summary>Deletes an adsorbed aliquot record with a reason (audited).</summary>
        void DeleteAdsorptionAliquot(int id, string reason);

        /// <summary>The patient's manual special product requirements.</summary>
        List<SpecialProductRequirement> GetSpecialProductRequirements(string? mrn);

        /// <summary>Adds a special product requirement (audited); returns the new id.</summary>
        int AddSpecialProductRequirement(SpecialProductRequirement requirement);

        /// <summary>Removes a special product requirement with a reason (audited).</summary>
        void RemoveSpecialProductRequirement(int id, string reason);

        /// <summary>Critical-result calls recorded on the specimen.</summary>
        List<CriticalResultCall> GetCriticalResultCalls(string specimenId);

        /// <summary>Every critical-result call.</summary>
        List<CriticalResultCall> GetAllCriticalResultCalls();

        /// <summary>Records a critical-result call (audited); returns the new id.</summary>
        int AddCriticalResultCall(CriticalResultCall call);

        /// <summary>Grid reviews of the specimen, oldest first.</summary>
        List<GridReview> GetGridReviews(string specimenId);

        /// <summary>Records a second-technologist review of the current grid (audited); returns the new id.</summary>
        int RecordGridReview(string specimenId, IReadOnlyList<string> discrepancies, string? notes);
    }
}
