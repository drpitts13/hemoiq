using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Tests;

/// <summary>Monthly antibody prevalence (#47): aggregation, the per-patient de-duplication rule, and the Excel export.</summary>
public class AntibodyPrevalenceTests
{
    private static int _n;

    private static Specimen Confirmed(string? mrn, string finalId, string identifiedAt, bool cancelled = false) => new()
    {
        AccessionNumber = $"PV-{Interlocked.Increment(ref _n):000}",
        Mrn = mrn,
        FinalAntibodies = finalId,
        IdentifiedAt = identifiedAt,
        CancelledAt = cancelled ? "2026-03-01" : null,
    };

    [Fact]
    public void APatient_CountsOncePerAntibodyPerMonth()
    {
        var result = AntibodyPrevalenceService.Compute(new[]
        {
            Confirmed("M1", "anti-E", "2026-01-05 10:00"),
            Confirmed("M1", "anti-E; anti-K", "2026-01-20 09:00"), // same patient, same month
            Confirmed("m1 ", "anti-E", "2026-01-25 09:00"),       // the MRN is trimmed and upper-cased
            Confirmed("M2", "anti-E", "2026-01-07 08:00"),
        }, null, null);

        var e = result.SeriesFor("anti-E")!;
        Assert.Equal(new[] { 2 }, e.Counts);
        Assert.Equal(new[] { 1 }, result.SeriesFor("anti-K")!.Counts);
        Assert.Equal(new[] { 2 }, result.PatientsInvestigated);
        Assert.Equal(new[] { 4 }, result.Investigations);
        Assert.Equal(100.0, e.Percents[0]);
        var m1 = result.PatientRows.Single(r => r.Patient == "M1" && r.Antibody == "anti-E");
        Assert.Equal(3, m1.Investigations);
    }

    [Fact]
    public void APatient_ConfirmedInTwoMonths_CountsInBoth_AndEmptyMonthsAreZero()
    {
        var result = AntibodyPrevalenceService.Compute(new[]
        {
            Confirmed("M1", "anti-Fya", "2026-01-31 23:00"),
            Confirmed("M1", "anti-Fya", "2026-03-01 00:30"),
        }, null, null);

        Assert.Equal(new[] { new DateTime(2026, 1, 1), new DateTime(2026, 2, 1), new DateTime(2026, 3, 1) }, result.Months);
        Assert.Equal(new[] { 1, 0, 1 }, result.SeriesFor("anti-Fya")!.Counts);
        Assert.Equal(new[] { 1, 0, 1 }, result.PatientsInvestigated);
        Assert.Equal(0, result.SeriesFor("anti-Fya")!.Percents[1]);
    }

    [Fact]
    public void Percent_IsOfDistinctPatientsInvestigated_IncludingResultsWithNoSpecificity()
    {
        var result = AntibodyPrevalenceService.Compute(new[]
        {
            Confirmed("M1", "anti-D", "2026-02-02"),
            Confirmed("M2", AntigenConstants.AcsResultText, "2026-02-03"),
            Confirmed("M3", AntigenConstants.AcsResultText, "2026-02-04"),
            Confirmed("M4", "warm autoantibody", "2026-02-05"),
        }, null, null);

        var d = Assert.Single(result.Series);
        Assert.Equal("anti-D", d.Antibody);
        Assert.Equal(4, result.PatientsInvestigated[0]);
        Assert.Equal(25.0, d.Percents[0]);
        var point = Assert.Single(result.Points);
        Assert.Equal(25.0, point.Percent);
    }

    [Fact]
    public void AntigenCase_IsKept_SoAntiEAndAntieAreSeparateSeries()
    {
        var result = AntibodyPrevalenceService.Compute(new[]
        {
            Confirmed("M1", "anti-E", "2026-04-01"),
            Confirmed("M2", "Anti-e", "2026-04-02"),
            Confirmed("M3", "anti-e", "2026-04-03"),
        }, null, null);

        Assert.Equal(1, result.SeriesFor("anti-E")!.Total);
        Assert.Equal(2, result.SeriesFor("anti-e")!.Total);
        Assert.Equal("anti-e", result.TopAntibodies(1).Single());
    }

    [Fact]
    public void NoMrn_CountsTheSpecimenAsItsOwnPatient()
    {
        var a = Confirmed(null, "anti-K", "2026-05-01");
        var b = Confirmed("", "anti-K", "2026-05-02");
        var result = AntibodyPrevalenceService.Compute(new[] { a, b }, null, null);
        Assert.Equal(2, result.SeriesFor("anti-K")!.Counts[0]);
        Assert.Contains(result.PatientRows, r => r.Patient == "(no MRN) " + a.AccessionNumber);
    }

    [Fact]
    public void CancelledUndatedAndOutOfRange_AreLeftOut_AndTheRangeSetsTheMonths()
    {
        var result = AntibodyPrevalenceService.Compute(new[]
        {
            Confirmed("M1", "anti-S", "2026-06-10"),
            Confirmed("M2", "anti-S", "2026-06-11", cancelled: true),
            Confirmed("M3", "anti-S", "not a date"),
            Confirmed("M4", "anti-S", "2026-09-01"),
            new Specimen { AccessionNumber = "PV-open", Mrn = "M5", IdentifiedAt = "2026-06-12" }, // no final call
        }, new DateTime(2026, 5, 15), new DateTime(2026, 7, 31));

        Assert.Equal(new[] { new DateTime(2026, 5, 1), new DateTime(2026, 6, 1), new DateTime(2026, 7, 1) }, result.Months);
        Assert.Equal(new[] { 0, 1, 0 }, result.SeriesFor("anti-S")!.Counts);
        Assert.Equal(new[] { 0, 1, 0 }, result.PatientsInvestigated);
    }

    [Fact]
    public void NothingConfirmed_GivesAnEmptyResult()
    {
        var result = AntibodyPrevalenceService.Compute(Array.Empty<Specimen>(), null, null);
        Assert.Empty(result.Months);
        Assert.Empty(result.Series);
    }

    [Fact]
    public void Series_AreOrderedByPatientMonths_ThenName()
    {
        var result = AntibodyPrevalenceService.Compute(new[]
        {
            Confirmed("M1", "anti-K; anti-E", "2026-01-01"),
            Confirmed("M2", "anti-K", "2026-01-02"),
            Confirmed("M3", "anti-C", "2026-02-01"),
        }, null, null);
        Assert.Equal(new[] { "anti-K", "anti-C", "anti-E" }, result.Series.Select(s => s.Antibody));
        Assert.Equal(new[] { "anti-K", "anti-C" }, result.TopAntibodies(2));
    }

    [Fact]
    public void ExcelExport_ReadsBack_WithCountsPercentsAndPerPatientRows()
    {
        var result = AntibodyPrevalenceService.Compute(new[]
        {
            Confirmed("M1", "anti-E", "2026-01-05"),
            Confirmed("M1", "anti-E", "2026-01-06"),
            Confirmed("M2", "anti-K", "2026-01-07"),
            Confirmed("M3", "anti-K", "2026-02-07"),
        }, null, null);
        var sheets = AntibodyPrevalenceService.ToWorksheets(result, null, null, new[] { "anti-E" }, new DateTime(2026, 3, 1, 8, 0, 0));
        var read = XlsxGridReader.ReadSheets(XlsxWriter.ToBytes(sheets));

        Assert.Equal(new[] { "Monthly counts", "Monthly percent", "Series (long form)", "Per-patient counts", "About" },
            read.Select(s => s.Name));
        var counts = read[0].Rows;
        Assert.Equal(new[] { "Month", "Patients investigated", "Confirmed investigations", "anti-E" }, counts[0]);
        Assert.Equal(new[] { "2026-01", "2", "3", "1" }, counts[1]);
        Assert.Equal(new[] { "2026-02", "1", "1", "0" }, counts[2]);
        Assert.Equal(new[] { "2026-01", "2", "50" }, read[1].Rows[1]);
        var patients = read[3].Rows;
        var row = Assert.Single(patients.Skip(1));
        Assert.Equal("M1", row[1]);
        Assert.Equal("anti-E", row[2]);
        Assert.Equal("2", row[4]);
        Assert.Contains(read[4].Rows, r => r[0] == "Counting rule" && r[1] == AntibodyPrevalenceService.CountingRule);
    }

    [Fact]
    public void ExcelExport_WithNoSelection_IncludesEveryAntibody()
    {
        var result = AntibodyPrevalenceService.Compute(new[]
        {
            Confirmed("M1", "anti-E; anti-c", "2026-01-05"),
        }, null, null);
        var read = XlsxGridReader.ReadSheets(XlsxWriter.ToBytes(
            AntibodyPrevalenceService.ToWorksheets(result, null, null, null, DateTime.Now)));
        Assert.Contains("anti-E", read[0].Rows[0]);
        Assert.Contains("anti-c", read[0].Rows[0]);
        Assert.Equal(3, read[3].Rows.Count); // header + two patient rows
    }
}
