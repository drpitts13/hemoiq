using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>
/// Deleting or purging a specimen removes its titer and prenatal rows (foreign keys with ON DELETE
/// CASCADE), and an archive carries the patient-linked clinical data of the purged specimens:
/// titers, prenatal records, the patient record and the molecular genotype (#44 data gaps).
/// Inventory (selected_cells) and staff competency records are not patient data: they stay live, and an
/// archive carries a snapshot of them unless the purge leaves them out (#31).
/// </summary>
public class DatabaseCascadeTests
{
    /// <summary>Shared with the SQL Server run: deleting a specimen cascades to its titers and prenatal record.</summary>
    internal static void AssertCascade(DatabaseService db)
    {
        db.AddSpecimen("CAS-1", "serum", null, createdDate: "2026-06-01");
        db.AddTiterResult(new TiterResult { SpecimenId = "CAS-1", Antibody = "anti-D", Titer = 8, Method = "Tube IAT (saline)", TestedOn = "2026-06-02" });
        db.SavePrenatalRecord(new PrenatalRecord { SpecimenId = "CAS-1", GestationalWeeks = 22 });
        Assert.Single(db.GetTiterResults("CAS-1"));
        Assert.NotNull(db.GetPrenatalRecord("CAS-1"));

        db.DeleteSpecimen("CAS-1");

        Assert.Null(db.GetSpecimen("CAS-1"));
        Assert.Empty(db.GetTiterResults("CAS-1"));
        Assert.Null(db.GetPrenatalRecord("CAS-1"));
    }

    [Fact]
    public void Deleting_a_specimen_removes_its_titers_and_prenatal_record()
    {
        using var iso = new IsolatedDatabase();
        AssertCascade(iso.Db);
    }

    [Fact]
    public void Purging_a_specimen_removes_its_titers_and_prenatal_record()
    {
        using var iso = new IsolatedDatabase();
        iso.Db.AddSpecimen("CAS-OLD", "serum", null, createdDate: "2020-03-01");
        iso.Db.AddTiterResult(new TiterResult { SpecimenId = "CAS-OLD", Antibody = "anti-c", Titer = 4, Method = "Tube IAT (saline)", TestedOn = "2020-03-02" });
        iso.Db.SavePrenatalRecord(new PrenatalRecord { SpecimenId = "CAS-OLD", GestationalWeeks = 30 });

        Assert.Equal(1, iso.Db.PurgeSpecimensCreatedBefore("2024-01-01").SpecimensDeleted);

        Assert.Empty(iso.Db.GetTiterResults("CAS-OLD"));
        Assert.Null(iso.Db.GetPrenatalRecord("CAS-OLD"));
    }

    [Fact]
    public void Archive_round_trip_keeps_patient_record_and_genotype_and_inventory_only_when_asked()
    {
        using var iso = new IsolatedDatabase();
        iso.Db.AddSpecimen("GAP-OLD", "serum", null, createdDate: "2020-03-01");
        iso.Db.UpdateSpecimenMrn("GAP-OLD", "MRN-GAP");
        iso.Db.SavePatient(new Patient { Mrn = "MRN-GAP", Name = "Gap Patient", AntigenNegative = "K" });
        iso.Db.SavePatientGenotype("MRN-GAP", "S-1", "report.csv", new[]
        {
            new PatientGenotypeEntry { Gene = "FY", Allele1 = "FY*01", Allele2 = "FY*02N.01", Predicted = "Fy(a+b-)" },
        });
        iso.Db.AddTiterResult(new TiterResult { SpecimenId = "GAP-OLD", Antibody = "anti-K", Titer = 32, Method = "Tube IAT (saline)", TestedOn = "2020-03-02" });

        var archive = Path.Combine(Path.GetTempPath(), $"hemoiq_gap_{Guid.NewGuid():N}.db");
        try
        {
            iso.Db.PurgeSpecimensCreatedBefore("2024-01-01", archive, includeInventory: false);
            // The patient record stays live too: other specimens of the patient may use it.
            Assert.NotNull(iso.Db.GetPatient("MRN-GAP"));

            using (var file = new DatabaseService(archive))
            {
                Assert.Equal("Gap Patient", file.GetPatient("MRN-GAP")?.Name);
                var genes = file.GetPatientGenotype("MRN-GAP");
                Assert.Single(genes);
                Assert.Equal("FY*02N.01", genes[0].Allele2);
                Assert.Single(file.GetTiterResults("GAP-OLD"));
                Assert.Empty(file.GetSelectedCells(activeOnly: false));
            }

            // Restoring into a database that lost the patient record brings it back; a live one wins.
            using var other = new IsolatedDatabase();
            var restored = other.Db.RestoreArchive(archive);
            Assert.Equal(1, restored.SpecimensRestored);
            Assert.Equal("Gap Patient", other.Db.GetPatient("MRN-GAP")?.Name);
            Assert.Single(other.Db.GetPatientGenotype("MRN-GAP"));
            Assert.Single(other.Db.GetTiterResults("GAP-OLD"));

            iso.Db.SavePatient(new Patient { Mrn = "MRN-GAP", Name = "Renamed live" });
            iso.Db.RestoreArchive(archive);
            Assert.Equal("Renamed live", iso.Db.GetPatient("MRN-GAP")?.Name);
            Assert.Single(iso.Db.GetPatientGenotype("MRN-GAP"));
        }
        finally
        {
            try { File.Delete(archive); } catch (IOException) { }
        }
    }

    [Fact]
    public void Tables_left_out_of_archives_are_documented()
    {
        Assert.DoesNotContain("selected_cells", DatabaseService.TablesNotArchived.Keys);
        Assert.Contains("competency_records", DatabaseService.InventoryTables);
        using var iso = new IsolatedDatabase();
        var archived = DatabaseService.ArchiveSelection.Select(a => a.Table).Concat(DatabaseService.InventoryTables).ToHashSet(StringComparer.Ordinal);
        var unaccounted = iso.Db.GetTableNames()
            .Where(t => !archived.Contains(t) && !DatabaseService.TablesNotArchived.ContainsKey(t)
                        && !DatabaseService.SqlServerOnlyTables.Contains(t) && t != "sqlite_sequence")
            .ToList();
        Assert.True(unaccounted.Count == 0, "Decide whether these tables belong in an archive: " + string.Join(", ", unaccounted));
    }
}
