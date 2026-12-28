using System;
using System.Collections.Generic;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data.Repositories
{
    /// <summary>
    /// Specimens: create, read and update specimen records, final calls, supervisor review, cancellation, and the record lock.
    /// Implemented by <see cref="DatabaseService"/>; depend on this narrower interface when a class
    /// needs only this area.
    /// </summary>
    public interface ISpecimenRepository
    {
        void AddSpecimen(string accessionNumber, string type = "serum", string? expirationDate = null, bool? isActive = null,
            string? notes = null, string? phenotype = null, string? previousAntibodies = null, string? datResult = null,
            string? createdDate = null, string? genotype = null);

        Specimen? GetSpecimen(string accessionNumber);

        List<Specimen> GetAllSpecimens();

        List<Specimen> GetActiveSpecimens();

        /// <summary>The searchable text of every specimen (unordered), without the rest of the record (#48).</summary>
        List<SpecimenSearchFields> GetSpecimenSearchFields();

        void UpdateSpecimen(string accessionNumber, string type, string? expirationDate, bool isActive = true,
            string? notes = null, string? phenotype = null, string? previousAntibodies = null, string? datResult = null,
            string? genotype = null);

        /// <summary>
        /// Records which products were transfused and how many units. Kept only while the status is
        /// Transfused. Audited (<c>update_transfusion_products</c>); locked after a confirmed identification.
        /// </summary>
        void UpdateSpecimenTransfusionProducts(string accessionNumber, IEnumerable<string>? products, int? units);

        /// <summary>
        /// Records structured transfusion history. Audited with before and
        /// after values because it changes how patient typing is interpreted.
        /// </summary>
        void UpdateSpecimenTransfusion(string accessionNumber, string? status, string? lastTransfusionDate);

        /// <summary>
        /// Records monospecific IgG and C3 DAT results. NT or blank clears a
        /// value. Audited with before and after values.
        /// </summary>
        void UpdateSpecimenDatSplit(string accessionNumber, string? igg, string? c3);

        /// <summary>Records the specimen's visual hemolysis. Audited; locked after a confirmed identification.</summary>
        void UpdateSpecimenHemolysis(string accessionNumber, string? hemolysis);

        /// <summary>Eluate specimens linked to <paramref name="sourceAccession"/>, oldest first.</summary>
        List<Specimen> GetEluatesFor(string sourceAccession);

        /// <summary>
        /// Links an eluate specimen to the specimen whose red cells were eluted, or clears
        /// the link with null. Only eluate specimens may be linked; the source must exist,
        /// must not be the eluate itself, and must not be another eluate. Audited.
        /// </summary>
        void SetEluateSource(string eluateAccession, string? sourceAccession);

        /// <summary>
        /// Records who collected the specimen, where, and who ordered it from where.
        /// Values are trimmed with inner whitespace collapsed; blank clears a value; each
        /// is at most 128 characters. Audited; locked after a final call.
        /// </summary>
        void UpdateSpecimenOrigin(string accessionNumber, string? collector, string? collectionLocation,
            string? orderingLocation, string? orderingProvider);

        /// <summary>
        /// Records the encounter or account number the specimen was drawn under. Trimmed,
        /// inner whitespace removed; blank clears it; at most 64 characters. Audited as
        /// update_encounter; locked after a final call.
        /// </summary>
        void UpdateSpecimenEncounter(string accessionNumber, string? encounter);

        /// <summary>
        /// Other specimens recorded under the same encounter number (ignoring case),
        /// oldest first. Used to catch an encounter shared across different MRNs.
        /// </summary>
        List<Specimen> GetSpecimensByEncounter(string encounter);

        void UpdateSpecimenCollection(string accessionNumber, string? collectedAt, string? receivedAt);

        /// <summary>
        /// Records pregnancy context and Rh immune globulin. A recent pregnancy requires an
        /// end date; other statuses drop it. Dates may not be in the future. Audited; locked
        /// after a final call.
        /// </summary>
        void UpdateSpecimenPregnancy(string accessionNumber, string? status, string? endDate, string? rhigDate);

        List<Specimen> GetSpecimensByMrn(string mrn);

        /// <summary>
        /// Sets the MRN that links this specimen to the patient's other
        /// specimens. Audited because it changes which history analysis uses.
        /// </summary>
        void UpdateSpecimenMrn(string accessionNumber, string? mrn);

        void SetSpecimenActive(string accessionNumber, bool active);

        /// <summary>
        /// Records (or, with null antibodies, clears) the confirmed identification. With
        /// <paramref name="expectedRowVersion"/>, refused with <see cref="ConcurrencyConflictException"/>
        /// when the specimen changed since that version was read (another workstation, #44).
        /// </summary>
        void SetSpecimenFinalCall(string accessionNumber,
            string? antibodies, string? comment, string? identifiedBy,
            DateTime? identifiedAt = null, IReadOnlyList<string>? overrides = null, long? expectedRowVersion = null);

        /// <summary>
        /// Records a supervisor review of the confirmed identification. The
        /// reviewer must differ from the person who confirmed it. Allowed on a
        /// locked specimen because it signs off the locked record without
        /// changing it. Audited.
        /// </summary>
        void SetSpecimenSupervisorReview(string accessionNumber, string reviewer, string? comment = null);

        /// <summary>
        /// Cancels an investigation (e.g. mislabeled or unacceptable specimen, cancelled order).
        /// Requires a reason and no confirmed identification. The record is kept, locked, and
        /// removed from work queues. Audited.
        /// </summary>
        void CancelInvestigation(string accessionNumber, string reason);

        /// <summary>Reinstates a cancelled investigation. Requires a reason. Audited.</summary>
        void ReinstateInvestigation(string accessionNumber, string reason);

        void ClearSpecimenFinalCall(string accessionNumber, string reason);

        /// <summary>
        /// Deletes a specimen and, by cascade, its panel links, runs, reactions and
        /// analysis. Refused when the specimen has a confirmed identification (cancel the
        /// investigation or clear the identification first) or when eluates name it as
        /// their source. Audited with what was removed. Missing accessions are ignored.
        /// </summary>
        void DeleteSpecimen(string accessionNumber);

        bool IsSpecimenLocked(string specimenId);

        void EnsureSpecimenUnlocked(string specimenId);
    }
}
