namespace HemoIQ.Models
{
    /// <summary>
    /// One gene of a patient's structured molecular genotype, imported from a genotyping report:
    /// the two alleles, the phenotype HemoIQ predicts from the ISBT allele catalog, and the phenotype
    /// the report itself printed. Predicted phenotype is evidence, not a serologic type.
    /// </summary>
    public sealed class PatientGenotypeEntry
    {
        public string Mrn { get; set; } = string.Empty;
        /// <summary>Gene prefix of the ISBT allele names (FY, JK, KEL, RHD, RHCE, GYPA, GYPB, DI, DO, CO, LU).</summary>
        public string Gene { get; set; } = string.Empty;
        public string Allele1 { get; set; } = string.Empty;
        public string Allele2 { get; set; } = string.Empty;
        /// <summary>Antigens predicted from the catalog, e.g. "Fya+ Fyb-"; empty when the alleles do not predict.</summary>
        public string Predicted { get; set; } = string.Empty;
        /// <summary>The predicted phenotype as printed in the report, kept for comparison.</summary>
        public string ReportedPhenotype { get; set; } = string.Empty;
        public string SampleId { get; set; } = string.Empty;
        public string SourceFile { get; set; } = string.Empty;
        public string ImportedAt { get; set; } = string.Empty;
        public string ImportedBy { get; set; } = string.Empty;

        /// <summary>The alleles as free-text genotype, e.g. "FY*01/FY*02N.01", for the typing parser.</summary>
        public string GenotypeText => string.IsNullOrWhiteSpace(Allele2) ? Allele1 : $"{Allele1}/{Allele2}";
    }
}
