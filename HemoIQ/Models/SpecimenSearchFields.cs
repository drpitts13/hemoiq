namespace HemoIQ.Models
{
    /// <summary>The text of one specimen that the investigation search matches (#48); the rest of the record is read only for a match.</summary>
    public sealed record SpecimenSearchFields(
        string AccessionNumber, string CreatedDate, string? Mrn, string? FinalAntibodies, string? IdentifiedBy,
        string? PreviousAntibodies, string? FinalComment, string? Collector, string? CollectionLocation,
        string? OrderingLocation, string? OrderingProvider, string? EncounterNumber);
}
