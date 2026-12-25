using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>Item 23: molecular genotype report import (parse, validate, preview, confirm, one audited transaction).</summary>
public class GenotypeReportImportTests
{
    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "Genotype", name));

    private static void Patient(IsolatedDatabase iso, string mrn, string? phenotype)
    {
        iso.Db.SavePatient(new Patient { Mrn = mrn, Name = "Test Patient" });
        iso.Db.AddSpecimen("ACC-" + mrn, "serum", null);
        iso.Db.UpdateSpecimenMrn("ACC-" + mrn, mrn);
        if (phenotype != null)
            iso.Db.UpdateSpecimen("ACC-" + mrn, "serum", null, phenotype: phenotype);
    }

    [Fact]
    public void BeadArrayTsv_ParsesEveryRowAndSample()
    {
        var report = GenotypeReportImport.Parse(Fixture("bead-array-report.tsv"));
        Assert.Empty(report.Errors);
        Assert.Equal(6, report.Rows.Count);
        Assert.Equal(new[] { "MRN-GT1", "OTHER-7" }, report.SampleIds);
        var fy = report.Rows.First(r => r.Gene == "FY");
        Assert.Equal("FY*01", fy.Allele1);
        Assert.Equal("FY*02N.01", fy.Allele2);
        Assert.Equal("Fy(a+b-)", fy.ReportedPhenotype);
    }

    [Fact]
    public void CsvWithSystemNamesAndGenotypeStrings_MapsToGenes()
    {
        var report = GenotypeReportImport.Parse(Fixture("system-genotype-report.csv"));
        Assert.Empty(report.Errors);
        Assert.Equal(new[] { "FY", "JK", "KEL" }, report.Rows.Select(r => r.Gene));
        Assert.Equal("JK*02N.01", report.Rows[1].Allele2);
    }

    [Fact]
    public void MissingColumns_AreErrors()
    {
        var report = GenotypeReportImport.Parse(Fixture("missing-gene-column.csv"));
        Assert.Contains(report.Errors, e => e.Contains("No gene or system column", StringComparison.Ordinal));
        Assert.Empty(report.Rows);
        Assert.Contains("empty", GenotypeReportImport.Parse("").Errors.Single());
    }

    [Fact]
    public void Preview_ShowsPredictions_UnknownAlleles_AndConflictsWithSerology()
    {
        using var iso = new IsolatedDatabase();
        Patient(iso, "MRN-GT1", "Fy(a-b-)");
        var report = GenotypeReportImport.Parse(Fixture("bead-array-report.tsv"));

        var preview = GenotypeReportImport.Preview(report, "MRN-GT1", "MRN-GT1", iso.Db);

        Assert.Empty(preview.Errors);
        Assert.True(preview.CanImport);
        Assert.True(preview.SampleIdIsMrn);
        Assert.Equal(5, preview.Lines.Count);
        var fy = preview.Lines.Single(l => l.Gene == "FY");
        Assert.Equal("Fya+ Fyb-", fy.Predicted);
        Assert.Equal("Conflict", fy.Status);
        Assert.Contains(fy.Conflicts, c => c.Contains("Serologic typing (ACC-MRN-GT1) is Fya- but the genotype predicts Fya+", StringComparison.Ordinal));
        var dob = preview.Lines.Single(l => l.Gene == "DO");
        Assert.Equal("Unknown allele", dob.Status);
        Assert.Equal(new[] { "DO*99.99" }, dob.UnknownAlleles);
        Assert.Equal("OK", preview.Lines.Single(l => l.Gene == "KEL").Status);
        Assert.Equal(1, preview.UnknownCount);
        Assert.Equal(1, preview.ConflictCount);
    }

    [Fact]
    public void Preview_FlagsAReportPhenotypeThatDisagreesWithTheCatalog()
    {
        using var iso = new IsolatedDatabase();
        Patient(iso, "MRN-S100", null);
        var report = GenotypeReportImport.Parse(Fixture("system-genotype-report.csv"));
        var preview = GenotypeReportImport.Preview(report, "S-100", "MRN-S100", iso.Db);
        Assert.False(preview.SampleIdIsMrn);
        Assert.Contains("Confirm that it belongs to MRN MRN-S100", preview.MatchSentence);
        // The file prints K+ k- for KEL*01.01/KEL*02; the catalog predicts K+ k+.
        var kel = preview.Lines.Single(l => l.Gene == "KEL");
        Assert.Contains(kel.Conflicts, c => c.Contains("prints k- but the ISBT catalog predicts k+", StringComparison.Ordinal));
        Assert.Equal("Jka- Jkb-", preview.Lines.Single(l => l.Gene == "JK").Predicted);
    }

    [Fact]
    public void UnknownPatient_CannotBeImported()
    {
        using var iso = new IsolatedDatabase();
        var report = GenotypeReportImport.Parse(Fixture("bead-array-report.tsv"));
        var preview = GenotypeReportImport.Preview(report, "MRN-GT1", "NO-SUCH-MRN", iso.Db);
        Assert.False(preview.CanImport);
        Assert.Throws<InvalidOperationException>(() => GenotypeReportImport.Import(iso.Db, preview, "x.tsv", matchConfirmed: true));
    }

    [Fact]
    public void ConfirmedImport_IsOneAuditedTransaction_AndFeedsTheAnalysis()
    {
        using var iso = new IsolatedDatabase();
        Patient(iso, "MRN-GT1", null);
        var report = GenotypeReportImport.Parse(Fixture("bead-array-report.tsv"));
        var preview = GenotypeReportImport.Preview(report, "MRN-GT1", "MRN-GT1", iso.Db);

        Assert.Throws<InvalidOperationException>(() => GenotypeReportImport.Import(iso.Db, preview, "bead-array-report.tsv", matchConfirmed: false));
        Assert.Empty(iso.Db.GetPatientGenotype("MRN-GT1"));

        GenotypeReportImport.Import(iso.Db, preview, @"C:\reports\bead-array-report.tsv", matchConfirmed: true);

        var stored = iso.Db.GetPatientGenotype("MRN-GT1");
        Assert.Equal(new[] { "DO", "FY", "JK", "KEL", "RHCE" }, stored.Select(g => g.Gene));
        var fy = stored.Single(g => g.Gene == "FY");
        Assert.Equal("FY*01/FY*02N.01", fy.GenotypeText);
        Assert.Equal("Fya+ Fyb-", fy.Predicted);
        Assert.Equal("bead-array-report.tsv", fy.SourceFile);
        Assert.Equal("MRN-GT1", fy.SampleId);
        var audit = Assert.Single(iso.Db.GetAuditEventsByAction("import_genotype"));
        Assert.Equal("MRN-GT1", audit.EntityId);
        Assert.Contains("bead-array-report.tsv", audit.Reason);

        // The analysis reads the imported genotype with the specimen's Genotype field.
        var combined = GenotypeReportImport.CombinedGenotype(null, stored);
        Assert.Contains("FY*01/FY*02N.01", combined);
        Assert.Equal("-", PatientTypingParser.Parse(null, null, null, combined).PredictedAntigens["Fyb"]);
        Assert.Equal("RHCE*ce/ce", GenotypeReportImport.CombinedGenotype("RHCE*ce/ce", new List<PatientGenotypeEntry>()));
    }

    [Fact]
    public void ReImport_ReplacesGenesInTheReport_AndKeepsOthers()
    {
        using var iso = new IsolatedDatabase();
        Patient(iso, "MRN-GT1", null);
        var first = GenotypeReportImport.Preview(GenotypeReportImport.Parse(Fixture("bead-array-report.tsv")), "MRN-GT1", "MRN-GT1", iso.Db);
        GenotypeReportImport.Import(iso.Db, first, "a.tsv", true);
        var second = GenotypeReportImport.Preview(
            GenotypeReportImport.Parse("Sample ID\tGene\tAllele 1\tAllele 2\nMRN-GT1\tFY\tFY*02\tFY*02\n"), "MRN-GT1", "MRN-GT1", iso.Db);
        GenotypeReportImport.Import(iso.Db, second, "b.tsv", true);

        var stored = iso.Db.GetPatientGenotype("MRN-GT1");
        Assert.Equal(5, stored.Count);
        Assert.Equal("FY*02/FY*02", stored.Single(g => g.Gene == "FY").GenotypeText);
        Assert.Equal(2, iso.Db.GetAuditEventsByAction("import_genotype").Count);
    }

    [Fact]
    public void Import_RequiresPermissionToRecordResults()
    {
        using var iso = new IsolatedDatabase();
        Patient(iso, "MRN-GT1", null);
        var preview = GenotypeReportImport.Preview(GenotypeReportImport.Parse(Fixture("bead-array-report.tsv")), "MRN-GT1", "MRN-GT1", iso.Db);
        iso.As("adm", () =>
        {
            iso.Db.SaveUser(new AppUser { Login = "adm", Initials = "AD", Name = "Admin", Role = UserRole.Administrator });
            iso.Db.SaveUser(new AppUser { Login = "viewer1", Initials = "VO", Name = "Viewer", Role = UserRole.ReadOnly });
        });
        Assert.Throws<UnauthorizedAccessException>(() =>
            iso.As("viewer1", () => GenotypeReportImport.Import(iso.Db, preview, "a.tsv", true)));
        Assert.Empty(iso.Db.GetPatientGenotype("MRN-GT1"));
    }
}
