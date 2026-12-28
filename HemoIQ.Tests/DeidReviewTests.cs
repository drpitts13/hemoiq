using System.IO.Compression;
using System.Text.Json;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.Views.Dialogs;

namespace HemoIQ.Tests;

/// <summary>Free-text review, allow-list and manual redaction before a de-identified export (#32).</summary>
public sealed class DeidReviewTests : IDisposable
{
    private readonly string _zip = Path.Combine(Path.GetTempPath(), $"hemoiq-deidrev-{Guid.NewGuid():N}.zip");
    private readonly IsolatedDatabase _iso = new();
    private const string Accession = "REV-2026-0001";
    private const string Mrn = "MRN-RV55102";
    private static readonly DeidExportOptions Options = new(Accession, null, null, DeidDateMode.Shift);

    public DeidReviewTests()
    {
        var db = _iso.Db;
        db.SavePatient(new Patient { Mrn = Mrn, Name = "Kell, Rosamund", DateOfBirth = "1970-05-05" });
        db.AddSpecimen(Accession, "serum", null,
            notes: $"Kell system antibody suspected; Rosamund's sister is Dr Hepzibah; lot 998877665 used; MRN {Mrn}; seen 2026-03-01.");
        db.UpdateSpecimenMrn(Accession, Mrn);
        db.SetSpecimenFinalCall(Accession, "anti-K", "Anti-K (Kell system) confirmed.", "JD", new DateTime(2026, 3, 2, 14, 0, 0));
    }

    public void Dispose()
    {
        _iso.Dispose();
        try { File.Delete(_zip); } catch (IOException) { }
    }

    /// <summary>A review of one confirmed specimen with notes, for the dialog guard tests.</summary>
    internal static DeidReview SampleReview(HemoIQ.Data.DatabaseService db)
    {
        const string acc = "GUARD-DEID-1";
        if (db.GetSpecimen(acc) == null)
        {
            db.AddSpecimen(acc, "serum", null, notes: "Drawn on 2026-03-01 for patient 12345678.");
            db.SetSpecimenFinalCall(acc, "anti-E", "Anti-E confirmed.", "JD", new DateTime(2026, 3, 2, 14, 0, 0));
        }
        return DeidentifiedExport.PrepareReview(db, new DeidExportOptions(acc, null, null, DeidDateMode.Shift));
    }

    private static string Notes(string zip)
    {
        using var archive = ZipFile.OpenRead(zip);
        using var reader = new StreamReader(archive.GetEntry("cases.json")!.Open());
        using var doc = JsonDocument.Parse(reader.ReadToEnd());
        return doc.RootElement.GetProperty("cases")[0].GetProperty("notes").GetString()!;
    }

    private static DeidFreeTextField NotesField(DeidReview review) =>
        review.Fields.Single(f => f.Locations.Contains("Specimen notes"));

    [Fact]
    public void Review_ListsEachValueOnce_WithItsAutomaticRedactions()
    {
        var review = DeidentifiedExport.PrepareReview(_iso.Db, Options);
        Assert.Equal(1, review.Cases);
        // The final comment appears in cases.json and cases.csv but is one value to review.
        Assert.Single(review.Fields, f => f.Original.StartsWith("Anti-K (Kell", StringComparison.Ordinal));
        var notes = NotesField(review);
        var kinds = notes.Segments.Where(s => s.IsRedacted).Select(s => s.Kind).ToList();
        Assert.Contains(DeidRedactionKind.PatientNamePart, kinds);   // "Kell" and "Rosamund"
        Assert.Contains(DeidRedactionKind.LongNumber, kinds);        // 998877665
        Assert.Contains(DeidRedactionKind.Date, kinds);
        Assert.DoesNotContain(Mrn, notes.FinalText);
        Assert.DoesNotContain("Rosamund", notes.FinalText);
        Assert.Contains("Hepzibah", notes.FinalText); // HemoIQ cannot know this name: the reviewer must remove it
    }

    [Fact]
    public void ExportedText_IsTheReviewedText_AndTheReviewIsAudited()
    {
        var review = DeidentifiedExport.PrepareReview(_iso.Db, Options);
        var notes = NotesField(review);
        Assert.Equal(1, notes.Redact("Hepzibah"));
        var number = notes.Segments.First(s => s.Kind == DeidRedactionKind.LongNumber);
        notes.Restore(number, "Reagent lot number, not a patient identifier");
        var expected = notes.FinalText;

        var result = DeidentifiedExport.Export(_iso.Db, review, _zip);
        Assert.Equal(1, result.Cases);
        var exported = Notes(_zip);
        Assert.Equal(expected, exported);
        Assert.Contains("[redacted]", exported);
        Assert.Contains("998877665", exported);
        Assert.DoesNotContain("Hepzibah", exported);

        var audit = _iso.Db.GetAuditEventsByAction(DeidentifiedExport.AuditAction).Single();
        Assert.Contains("\"reviewed\":true", audit.AfterJson);
        Assert.Contains("\"manualRedactions\":1", audit.AfterJson);
        Assert.Contains("Reagent lot number", audit.AfterJson);
        Assert.DoesNotContain("Hepzibah", audit.AfterJson);
        Assert.DoesNotContain("998877665", audit.AfterJson);
    }

    [Fact]
    public void KnownIdentifiersAndDates_CannotBeRestored()
    {
        var review = DeidentifiedExport.PrepareReview(_iso.Db, Options);
        var notes = NotesField(review);
        var mrn = notes.Segments.First(s => s.IsRedacted && s.Original.Contains("RV55102", StringComparison.Ordinal));
        Assert.False(mrn.CanRestore);
        Assert.Throws<InvalidOperationException>(() => notes.Restore(mrn, "because"));
        var date = notes.Segments.First(s => s.Kind == DeidRedactionKind.Date);
        Assert.Throws<InvalidOperationException>(() => notes.Restore(date, "because"));
        var part = notes.Segments.First(s => s.Kind == DeidRedactionKind.PatientNamePart);
        Assert.Throws<ArgumentException>(() => notes.Restore(part, " "));
    }

    [Fact]
    public void AllowList_KeepsSafeTerms()
    {
        _iso.Db.Settings.Current.DeidAllowList = "Kell, Duffy";
        try
        {
            var review = DeidentifiedExport.PrepareReview(_iso.Db, Options);
            var notes = NotesField(review);
            Assert.StartsWith("Kell system antibody", notes.FinalText);
            Assert.DoesNotContain("Rosamund", notes.FinalText);
            Assert.Contains("Kell system", review.Fields.Single(f => f.Original.StartsWith("Anti-K", StringComparison.Ordinal)).FinalText);
        }
        finally
        {
            _iso.Db.Settings.Current.DeidAllowList = "";
        }
        Assert.Equal(new[] { "a", "b c" }, DeidentifiedExport.AllowList(" a ;b c\n,").OrderBy(x => x, StringComparer.Ordinal));
    }

    [Fact]
    public void UndoManualRedaction_AndUnrestore()
    {
        var review = DeidentifiedExport.PrepareReview(_iso.Db, Options);
        var notes = NotesField(review);
        var before = notes.FinalText;
        Assert.Equal(1, review.RedactEverywhere("sister"));
        Assert.NotEqual(before, notes.FinalText);
        notes.Unredact(notes.Segments.Single(s => s.Kind == DeidRedactionKind.Manual));
        Assert.Equal(before, notes.FinalText);
        var part = notes.Segments.First(s => s.Kind == DeidRedactionKind.PatientNamePart);
        notes.Restore(part, "Antigen system name");
        Assert.Equal(1, review.Restorations);
        notes.Unrestore(part);
        Assert.Equal(before, notes.FinalText);
    }

    [Fact]
    public void ChangedData_AfterReview_IsRefused()
    {
        var review = DeidentifiedExport.PrepareReview(_iso.Db, Options);
        var patient = _iso.Db.GetPatient(Mrn)!;
        patient.BloodBankComments = "A new comment written after the review.";
        _iso.Db.SavePatient(patient);
        Assert.Throws<InvalidOperationException>(() => DeidentifiedExport.Export(_iso.Db, review, _zip));
        Assert.False(File.Exists(_zip));
    }

    [Fact]
    public void Review_NeedsTheExportPermission()
    {
        _iso.As("adm", () =>
        {
            _iso.Db.SaveUser(new AppUser { Login = "adm", Initials = "AD", Name = "Admin", Role = UserRole.Administrator });
            _iso.Db.SaveUser(new AppUser { Login = "tech", Initials = "TE", Name = "Tech", Role = UserRole.Technologist });
        });
        _iso.As("tech", () => Assert.Throws<UnauthorizedAccessException>(() => DeidentifiedExport.PrepareReview(_iso.Db, Options)));
    }

    [Fact]
    public void Dialog_ShowsTheValues()
    {
        var review = DeidentifiedExport.PrepareReview(_iso.Db, Options);
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var dlg = new DeidReviewDialog(review);
                Assert.Equal(review.Fields.Count, ((System.Windows.Controls.ListBox)dlg.FindName("FieldsList")).Items.Count);
                Assert.NotEmpty(((System.Windows.Controls.TextBlock)dlg.FindName("PreviewText")).Inlines);
                Assert.Contains("removed automatically", ((System.Windows.Controls.TextBlock)dlg.FindName("SummaryText")).Text);
                dlg.Close();
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw new Xunit.Sdk.XunitException(error.ToString());
    }
}
