using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests.SqlServer;

/// <summary>
/// The queries made faster for the performance budgets (#48) on a throwaway LocalDB database: all
/// patients in one query (row_version included), the search's column projection and the Worklist
/// reading the specimen table once. Skipped when LocalDB is not installed.
/// </summary>
[Trait("Category", LocalDbServer.Category)]
public class SqlServerQueryPerformanceTests
{
    [SqlServerFact]
    public void OptimisedQueries_ReturnTheSameRecords_OnSqlServer()
    {
        using var t = new IsolatedDatabase(sqlServer: true);
        var db = t.Db;
        db.SavePatient(new Patient { Mrn = "MRN-PERF-1", Name = "Doe, Pat", DateOfBirth = "1980-02-03" });
        db.SavePatient(new Patient { Mrn = "MRN-PERF-2", Name = "Roe, Sam" });
        db.AddSpecimen("PERF-1");
        db.UpdateSpecimenMrn("PERF-1", "MRN-PERF-1");
        db.UpdateSpecimenOrigin("PERF-1", "Collector A", "Ward 4", "Clinic B", "Dr Provider");
        db.AddSpecimen("PERF-2");

        var patients = db.GetAllPatients();
        Assert.Equal(new[] { "MRN-PERF-1", "MRN-PERF-2" }, patients.Select(p => p.Mrn).ToArray());
        Assert.Equal("Doe, Pat", patients[0].Name);
        Assert.All(patients, p => Assert.NotNull(p.RowVersion));
        Assert.Equal(db.GetPatient("MRN-PERF-1")!.RowVersion, patients[0].RowVersion);

        var fields = db.GetSpecimenSearchFields().ToDictionary(f => f.AccessionNumber, StringComparer.Ordinal);
        Assert.Equal(2, fields.Count);
        Assert.Equal("MRN-PERF-1", fields["PERF-1"].Mrn);
        Assert.Null(fields["PERF-2"].Mrn);

        Assert.Equal(new[] { "PERF-1" }, InvestigationSearch.Search(db, "Doe").Select(r => r.Accession).ToArray());
        Assert.Equal(new[] { "PERF-1" }, InvestigationSearch.Search(db, "Ward 4").Select(r => r.Accession).ToArray());

        var all = db.GetAllSpecimens();
        Assert.All(all, s => Assert.NotNull(s.RowVersion));
        var worklist = db.GetWorklistItems();
        Assert.Contains(worklist, i => i.AccessionNumber == "PERF-1");
        Assert.Contains(worklist, i => i.AccessionNumber == "PERF-2");
    }
}
