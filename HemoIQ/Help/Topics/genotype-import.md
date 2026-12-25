# Import a molecular genotype report

**Tools → Import Molecular Genotype Report…** reads a genotyping report and stores it as the patient's structured genotype.

## The file

A CSV or TSV file with a header row and one row per sample and gene, in the style of common bead-array exports. HemoIQ recognizes these columns:

- **Sample ID** (or Sample, Specimen ID).
- **Gene** or **System** — the ISBT gene prefix (FY, JK, KEL, RHD, RHCE, GYPA, GYPB, DI, DO, CO, LU) or a system name such as Duffy or Kidd.
- **Allele 1** and **Allele 2**, or a **Genotype** column such as FY\*01/FY\*02N.01.
- **Predicted Phenotype** (optional) — the phenotype the report printed, for example Fy(a+b-).

## Steps

1. **Browse…** to the file. Problems in the file (missing columns, rows without a gene or allele) are listed and stop the import.
2. Enter or check the **Patient MRN** (filled in from the selected specimen) and choose the **Sample**. The patient must already have a record or a specimen with that MRN.
3. Review the preview. For each gene: the alleles, the phenotype HemoIQ predicts from the ISBT allele catalog, the phenotype the report printed, and a status:
   - **Unknown allele** — an allele not in the catalog. The gene is stored without a prediction.
   - **Conflict** — the prediction disagrees with the serologic phenotype recorded on the patient's newest specimen that has one, or with the phenotype printed in the report.
4. Tick **I confirm that this sample belongs to this patient**. HemoIQ says whether the sample id is the MRN; if it is not, check the requisition before confirming.
5. **Import** stores every gene in one step. Genes already stored for the patient are replaced; genes not in the report are kept. The import needs permission to record results and is written to the audit log (import_genotype) with the before and after alleles.

The analysis then reads the stored genotype together with the specimen's Genotype field. Predicted phenotypes are evidence for review, not a serologic type or a diagnosis.

## The ISBT allele catalog

Allele names and their predicted antigens are in the embedded data table isbt-allele-catalog.json, which names the ISBT table version and its source. It lists only long-established alleles. The table is checked when HemoIQ starts: an unknown antigen or an allele listed twice is an error in the log.
