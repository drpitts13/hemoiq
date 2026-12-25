using System.Text;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Services.Lis;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.ViewModels;

namespace HemoIQ.Tests;

/// <summary>HL7 v2.5 ORU^R01 export of the final identification (#43).</summary>
public class LisExportTests : IDisposable
{
    private readonly IsolatedDatabase _iso = new();
    private readonly SettingsProvider _settings = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "hemoiq_lis_" + Guid.NewGuid().ToString("N"));
    private static readonly DateTime Now = new(2026, 12, 24, 9, 30, 15, 123);

    public LisExportTests()
    {
        Directory.CreateDirectory(_folder);
        var s = _settings.Current;
        s.LisOutboundFolder = _folder;
        s.LisSendingFacility = "MAIN LAB";
        s.LisReceivingApplication = "LIS";
        s.LisReceivingFacility = "HOSP";
    }

    public void Dispose()
    {
        _iso.Dispose();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>A small HL7 v2 reader for the tests: segments by \r, fields by |, components by ^.</summary>
    private sealed class ParsedHl7
    {
        public List<string[]> Segments { get; } = new();

        public static ParsedHl7 Parse(string text)
        {
            Assert.EndsWith("\r", text);
            Assert.DoesNotContain("\n", text);
            var parsed = new ParsedHl7();
            foreach (var seg in text.Split('\r', StringSplitOptions.RemoveEmptyEntries))
            {
                var fields = seg.Split('|');
                if (fields[0] == "MSH")
                {
                    // MSH-1 is the field separator: shift so that index n is MSH-n, as for other segments.
                    var shifted = new List<string> { "MSH", "|" };
                    shifted.AddRange(fields.Skip(1));
                    fields = shifted.ToArray();
                }
                parsed.Segments.Add(fields);
            }
            return parsed;
        }

        public IEnumerable<string[]> All(string id) => Segments.Where(s => s[0] == id);
        public string[] One(string id) => Assert.Single(All(id));

        public static string Field(string[] seg, int n) => n < seg.Length ? seg[n] : "";
        public static string Component(string[] seg, int n, int c) =>
            Field(seg, n).Split('^') is var parts && c - 1 < parts.Length ? parts[c - 1] : "";

        public string[] Obx(string code) => All("OBX").First(o => Component(o, 3, 1) == code);
    }

    private void Seed(string acc = "LIS-1", string antibodies = "Anti-K; anti-E", string? comment = "Anti-K and anti-E identified.\nGive K-, E- units.")
    {
        _iso.Db.AddSpecimen(acc);
        _iso.Db.UpdateSpecimenMrn(acc, "MRN77");
        _iso.Db.UpdateSpecimenCollection(acc, "2026-12-23 07:45", "2026-12-23 08:10");
        _iso.Db.SavePatient(new Patient
        {
            Mrn = "MRN77",
            Name = "O'Brien|Smith, Ann^Marie",
            DateOfBirth = "1961-04-02",
            Sex = PatientSex.Female,
            AntigenNegative = "K, E, Fya",
        });
        _iso.Db.SetSpecimenFinalCall(acc, antibodies, comment, "JD", new DateTime(2026, 12, 24, 9, 0, 0));
    }

    private LisExportService Service() => new(_iso.Db, _settings, () => Now);

    private string[] Files() => Directory.GetFiles(_folder, "*" + LisExportService.FileExtension);

    [Fact]
    public void ConfirmedIdentification_WritesAParseableOruR01()
    {
        using var lis = Service();
        Seed();

        var file = Assert.Single(Files());
        var text = File.ReadAllText(file, Encoding.UTF8);
        var msg = ParsedHl7.Parse(text);

        var msh = msg.One("MSH");
        Assert.Equal(@"^~\&", ParsedHl7.Field(msh, 2));
        Assert.Equal("HemoIQ", ParsedHl7.Field(msh, 3));
        Assert.Equal("MAIN LAB", ParsedHl7.Field(msh, 4));
        Assert.Equal("LIS", ParsedHl7.Field(msh, 5));
        Assert.Equal("HOSP", ParsedHl7.Field(msh, 6));
        Assert.Equal("20261224093015", ParsedHl7.Field(msh, 7));
        Assert.Equal("ORU^R01^ORU_R01", ParsedHl7.Field(msh, 9));
        var controlId = ParsedHl7.Field(msh, 10);
        Assert.Equal(20, controlId.Length);
        Assert.Equal(controlId + ".hl7", Path.GetFileName(file));
        Assert.Equal("P", ParsedHl7.Field(msh, 11));
        Assert.Equal("2.5", ParsedHl7.Field(msh, 12));
        Assert.Equal("UNICODE UTF-8", ParsedHl7.Field(msh, 18));

        var pid = msg.One("PID");
        Assert.Equal("MRN77", ParsedHl7.Component(pid, 3, 1));
        Assert.Equal("MR", ParsedHl7.Component(pid, 3, 5));
        Assert.Equal(@"O'Brien\F\Smith", Hl7Text.Escape("O'Brien|Smith"));
        Assert.Equal("O'Brien|Smith", Hl7Text.Unescape(ParsedHl7.Component(pid, 5, 1)));
        Assert.Equal("Ann^Marie", Hl7Text.Unescape(ParsedHl7.Component(pid, 5, 2)));
        Assert.Equal("19610402", ParsedHl7.Field(pid, 7));
        Assert.Equal("F", ParsedHl7.Field(pid, 8));

        Assert.Equal("LIS-1", ParsedHl7.Component(msg.One("ORC"), 3, 1));
        var obr = msg.One("OBR");
        Assert.Equal("LIS-1", ParsedHl7.Component(obr, 3, 1));
        Assert.Equal("202612230745", ParsedHl7.Field(obr, 7));
        Assert.Equal("202612230810", ParsedHl7.Field(obr, 14));
        Assert.Equal("202612240900", ParsedHl7.Field(obr, 22));
        Assert.Equal("F", ParsedHl7.Field(obr, 25));

        var abs = msg.All("OBX").Where(o => ParsedHl7.Component(o, 3, 1) == Hl7OruBuilder.ObsIdentification).ToList();
        Assert.Equal(2, abs.Count);
        Assert.All(abs, o => Assert.Equal("CWE", ParsedHl7.Field(o, 2)));
        Assert.Equal(new[] { "ANTI-K", "ANTI-E" }, abs.Select(o => ParsedHl7.Component(o, 5, 1)));
        Assert.Equal(new[] { "Anti-K", "anti-E" }, abs.Select(o => ParsedHl7.Component(o, 5, 2)));
        Assert.Equal(new[] { "1", "2" }, abs.Select(o => ParsedHl7.Field(o, 4)));
        Assert.All(abs, o => Assert.Equal("F", ParsedHl7.Field(o, 11)));

        var interp = msg.Obx(Hl7OruBuilder.ObsInterpretation);
        Assert.Equal("FT", ParsedHl7.Field(interp, 2));
        Assert.Contains(@"\.br\", ParsedHl7.Field(interp, 5));
        Assert.Equal("Anti-K and anti-E identified.\nGive K-, E- units.", Hl7Text.Unescape(ParsedHl7.Field(interp, 5)));
        Assert.Equal("E-, K-, Fy(a-)", ParsedHl7.Field(msg.Obx(Hl7OruBuilder.ObsAntigenNegative), 5));
        Assert.Equal("JD", ParsedHl7.Field(msg.Obx(Hl7OruBuilder.ObsConfirmedBy), 5));
        Assert.DoesNotContain(msg.All("OBX"), o => ParsedHl7.Component(o, 3, 1) == Hl7OruBuilder.ObsReviewedBy);

        var obxIds = msg.All("OBX").Select(o => ParsedHl7.Field(o, 1)).ToList();
        Assert.Equal(Enumerable.Range(1, obxIds.Count).Select(i => i.ToString()), obxIds);
        Assert.Contains("decision-support", ParsedHl7.Field(msg.One("NTE"), 3));
        Assert.Equal("NTE", msg.Segments[^1][0]);
    }

    [Fact]
    public void EachMessage_IsAudited_WithControlIdAndFileButNoPatientData()
    {
        using var lis = Service();
        Seed();
        var audit = Assert.Single(_iso.Db.GetAuditEventsByAction(LisExportService.SentAction));
        Assert.Equal("LIS-1", audit.EntityId);
        Assert.Contains("controlId", audit.AfterJson);
        Assert.Contains(".hl7", audit.AfterJson);
        Assert.DoesNotContain("MRN77", audit.AfterJson);
        Assert.DoesNotContain("Brien", audit.AfterJson);
        Assert.DoesNotContain("Anti-K", audit.AfterJson);

        var log = Assert.Single(LisExportService.RecentMessages(_iso.Db));
        Assert.Equal("Sent", log.Outcome);
        Assert.Equal("confirmed", log.Trigger);
        Assert.Equal("F", log.ResultStatus);
        Assert.Equal(Path.GetFileName(Assert.Single(Files())), log.File);
        Assert.Contains(InvestigationTimeline.Build(_iso.Db, _iso.Db.GetSpecimen("LIS-1")!),
            e => e.What.StartsWith("Result sent to the LIS: HL7 message " + log.ControlId + ", status F", StringComparison.Ordinal));
    }

    [Fact]
    public void Escaping_CoversEveryDelimiterAndLineBreaks()
    {
        Assert.Equal(@"a\F\b\S\c\T\d\R\e\E\f\.br\g\.br\h", Hl7Text.Escape("a|b^c&d~e\\f\r\ng\nh"));
        Assert.Equal("a|b^c&d~e\\f\ng\nh", Hl7Text.Unescape(Hl7Text.Escape("a|b^c&d~e\\f\r\ng\rh")));
        Assert.Equal("tab here", Hl7Text.Escape("tab\there"));
        Assert.Equal("", Hl7Text.Escape(null));
        Assert.Equal("Cafe - ok", Hl7Text.ToAscii("Café − ok"));
    }

    [Fact]
    public void Amendment_SendsCorrectedStatus_AndClearSendsWithdrawal()
    {
        using var lis = Service();
        Seed();
        _iso.Db.ClearSpecimenFinalCall("LIS-1", "Wrong panel lot");
        _iso.Db.SetSpecimenFinalCall("LIS-1", "anti-Fya", null, "AB");

        var messages = Files().OrderBy(f => f, StringComparer.Ordinal).Select(f => ParsedHl7.Parse(File.ReadAllText(f))).ToList();
        Assert.Equal(3, messages.Count);
        Assert.Equal(new[] { "F", "C", "C" }, messages.Select(m => ParsedHl7.Field(m.One("OBR"), 25)));

        var withdrawal = messages[1];
        var removed = withdrawal.All("OBX").Where(o => ParsedHl7.Component(o, 3, 1) == Hl7OruBuilder.ObsIdentification).ToList();
        Assert.Equal(new[] { "ANTI-K", "ANTI-E" }, removed.Select(o => ParsedHl7.Component(o, 5, 1)));
        Assert.All(removed, o => Assert.Equal("D", ParsedHl7.Field(o, 11)));
        var note = Hl7Text.Unescape(ParsedHl7.Field(withdrawal.Obx(Hl7OruBuilder.ObsWithdrawn), 5));
        Assert.Contains("Wrong panel lot", note);
        Assert.Contains("No identification is currently confirmed", note);
        Assert.Equal("JD", ParsedHl7.Field(withdrawal.Obx(Hl7OruBuilder.ObsConfirmedBy), 5));

        var amended = messages[2];
        var ab = Assert.Single(amended.All("OBX"), o => ParsedHl7.Component(o, 3, 1) == Hl7OruBuilder.ObsIdentification);
        Assert.Equal("ANTI-Fya", ParsedHl7.Component(ab, 5, 1));
        Assert.Equal("C", ParsedHl7.Field(ab, 11));
        Assert.Equal(new[] { "confirmed", "cleared", "confirmed" },
            LisExportService.RecentMessages(_iso.Db).Select(m => m.Trigger).Reverse());
    }

    [Fact]
    public void ManualSend_AfterReview_NamesTheReviewer_AndAfterClear_ResendsTheWithdrawal()
    {
        using var lis = Service();
        Seed();
        _iso.Db.SetSpecimenSupervisorReview("LIS-1", "SV");
        var sent = lis.SendNow("LIS-1");
        Assert.True(sent.Sent, sent.Error);
        var msg = ParsedHl7.Parse(File.ReadAllText(sent.FilePath!));
        Assert.Equal("SV", ParsedHl7.Field(msg.Obx(Hl7OruBuilder.ObsReviewedBy), 5));
        Assert.Equal("manual", LisExportService.RecentMessages(_iso.Db)[0].Trigger);

        _iso.Db.ClearSpecimenFinalCall("LIS-1", "Recheck");
        var again = lis.SendNow("LIS-1");
        Assert.True(again.Sent, again.Error);
        var withdrawal = ParsedHl7.Parse(File.ReadAllText(again.FilePath!));
        Assert.Equal("C", ParsedHl7.Field(withdrawal.One("OBR"), 25));
        Assert.Contains("Recheck", Hl7Text.Unescape(ParsedHl7.Field(withdrawal.Obx(Hl7OruBuilder.ObsWithdrawn), 5)));
        Assert.True(lis.HasSomethingToSend(_iso.Db.GetSpecimen("LIS-1")));
    }

    [Fact]
    public void ManualSend_WithNothingConfirmed_SaysSo()
    {
        using var lis = Service();
        _iso.Db.AddSpecimen("LIS-2");
        var result = lis.SendNow("LIS-2");
        Assert.False(result.Sent);
        Assert.Contains("no confirmed identification", result.Describe());
        Assert.False(lis.HasSomethingToSend(_iso.Db.GetSpecimen("LIS-2")));
        Assert.False(lis.HasSomethingToSend(null));
        Assert.Throws<ArgumentException>(() => lis.SendNow("NOPE"));
    }

    [Fact]
    public void NoFolder_DisablesExport()
    {
        _settings.Current.LisOutboundFolder = "";
        using var lis = Service();
        Seed();
        Assert.False(lis.IsEnabled);
        Assert.Empty(Files());
        Assert.Empty(_iso.Db.GetAuditEventsByAction(LisExportService.SentAction, LisExportService.FailedAction));
        var manual = lis.SendNow("LIS-1");
        Assert.True(manual.Disabled);
        Assert.Contains("Preferences", manual.Describe());
    }

    [Fact]
    public void UnreachableFolder_IsLoggedAsFailure_AndNeverUndoesTheConfirmation()
    {
        _settings.Current.LisOutboundFolder = Path.Combine(_folder, "missing");
        using var lis = Service();
        Seed();
        Assert.True(_iso.Db.GetSpecimen("LIS-1")!.HasFinalCall);
        var failed = Assert.Single(LisExportService.RecentMessages(_iso.Db));
        Assert.Equal("Failed", failed.Outcome);
        Assert.NotNull(failed.ControlId);
        Assert.Contains("does not exist", failed.Error);
        Assert.False(lis.LastResult!.Sent);
        Assert.Contains("was not written", lis.LastResult.Describe());
        Assert.Contains(InvestigationTimeline.Build(_iso.Db, _iso.Db.GetSpecimen("LIS-1")!),
            e => e.What.Contains("NOT sent", StringComparison.Ordinal));
    }

    [Fact]
    public void AsciiAndTrainingSettings_AreHonoured()
    {
        _settings.Current.LisEncoding = "ASCII";
        _settings.Current.LisProcessingId = "T";
        using var lis = Service();
        Seed(comment: "Réaction faible");
        var bytes = File.ReadAllBytes(Assert.Single(Files()));
        Assert.All(bytes, b => Assert.True(b < 128));
        var msg = ParsedHl7.Parse(Encoding.ASCII.GetString(bytes));
        Assert.Equal("T", ParsedHl7.Field(msg.One("MSH"), 11));
        Assert.Equal("ASCII", ParsedHl7.Field(msg.One("MSH"), 18));
        Assert.Equal("Reaction faible", ParsedHl7.Field(msg.Obx(Hl7OruBuilder.ObsInterpretation), 5));
    }

    [Fact]
    public void ConfirmInsideARolledBackTransaction_SendsNothing_CommittedOneSendsOnce()
    {
        using var lis = Service();
        _iso.Db.AddSpecimen("LIS-3");
        Assert.Throws<InvalidOperationException>(() => _iso.Db.RunInTransaction(() =>
        {
            _iso.Db.SetSpecimenFinalCall("LIS-3", "anti-D", null, "JD");
            throw new InvalidOperationException("abort");
        }));
        Assert.Empty(Files());
        _iso.Db.RunInTransaction(() => _iso.Db.RunInTransaction(() => _iso.Db.SetSpecimenFinalCall("LIS-3", "anti-D", null, "JD")));
        Assert.Single(Files());
    }

    [Fact]
    public void AtomicWrite_RefusesToOverwrite_AndLeavesNoTempFile()
    {
        var path = Path.Combine(_folder, "X.hl7");
        LisExportService.WriteAtomically(path, new byte[] { 1, 2 });
        Assert.Throws<IOException>(() => LisExportService.WriteAtomically(path, new byte[] { 3 }));
        Assert.Equal(new byte[] { 1, 2 }, File.ReadAllBytes(path));
        Assert.Empty(Directory.GetFiles(_folder, "*.tmp"));
    }

    [Fact]
    public void ControlIds_AreUniqueAndTwentyCharacters()
    {
        using var lis = Service();
        var ids = Enumerable.Range(0, 50).Select(_ => lis.NextControlId(Now)).ToList();
        Assert.Equal(50, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.All(ids, id => Assert.Equal(20, id.Length));
    }

    [Fact]
    public void Builder_HelpersAndGuards()
    {
        Assert.Equal(("Doe", "Jane"), Hl7OruBuilder.SplitName("Jane Doe"));
        Assert.Equal(("DOE", "JANE"), Hl7OruBuilder.SplitName("DOE, JANE"));
        Assert.Equal(("Cher", ""), Hl7OruBuilder.SplitName("Cher"));
        Assert.Equal(("", ""), Hl7OruBuilder.SplitName(null));
        Assert.Equal("U", Hl7OruBuilder.Sex(null));
        Assert.Equal("M", Hl7OruBuilder.Sex("male"));
        Assert.Equal("O", Hl7OruBuilder.Sex("other"));
        Assert.Equal("ANTI-k", Hl7OruBuilder.AntibodyCode("anti-k"));
        Assert.Equal("Nonspecific", Hl7OruBuilder.AntibodyCode("Nonspecific"));
        Assert.Equal("", Hl7Text.Timestamp("not a date"));
        Assert.Equal("20260101", Hl7Text.Timestamp("2026-01-01"));
        Assert.Equal("HemoIQ", Hl7Settings.CleanName("  ", "HemoIQ"));
        Assert.Equal("LABX", Hl7Settings.CleanName("LA|B^X", ""));
        var settings = Hl7Settings.From(_settings.Current);
        var none = new LisResult { Specimen = new Specimen { AccessionNumber = "Z" } };
        Assert.Throws<InvalidOperationException>(() => Hl7OruBuilder.Build(none, settings, "ID1", Now));
        Assert.Throws<ArgumentException>(() => Hl7OruBuilder.Build(none, settings, new string('9', 21), Now));
        var noPatient = Hl7OruBuilder.Build(new LisResult { Specimen = new Specimen { AccessionNumber = "Z", FinalAntibodies = "anti-c" } },
            settings, "ID2", Now);
        var pid = ParsedHl7.Parse(noPatient).One("PID");
        Assert.Equal("U", ParsedHl7.Field(pid, 8));
        Assert.Equal("", ParsedHl7.Field(pid, 3));
    }

    [Fact]
    public void ReportsViewModel_SendToLis_SendsTheSelectedSpecimen()
    {
        using var lis = Service();
        Seed();
        var vm = new ReportsViewModel(_iso.Db, null, _iso.Reports, lis) { SelectedReportType = "Clinical Identification" };
        vm.SelectSpecimen("LIS-1");
        Assert.True(vm.ShowSendToLis);
        Assert.True(vm.SendToLisCommand.CanExecute(null));
        var result = vm.SendSelectedToLis();
        Assert.True(result!.Sent);
        Assert.Equal(2, Files().Length);
        vm.SelectedReportType = "All Panels";
        Assert.False(vm.ShowSendToLis);
        Assert.Null(new ReportsViewModel(_iso.Db).SendSelectedToLis());
    }

    [Fact]
    public void LisSettings_TransferWithPreferences_AndBadValuesAreRefused()
    {
        var source = new LabSettings { LisOutboundFolder = @"\\server\hl7\out", LisSendingFacility = "MAIN", LisProcessingId = "T", CheckForUpdatesAtStartup = true };
        var json = PreferenceTransfer.Export(source, Now);
        var preview = PreferenceTransfer.Preview(json, new LabSettings());
        var names = preview.Changes.Select(c => c.Name).ToList();
        Assert.Contains("lisOutboundFolder", names);
        Assert.Contains("lisProcessingId", names);
        Assert.Contains("checkForUpdatesAtStartup", names);

        var bad = json.Replace("\"lisProcessingId\": \"T\"", "\"lisProcessingId\": \"X\"")
                      .Replace("\"lisSendingFacility\": \"MAIN\"", "\"lisSendingFacility\": \"MA|IN\"");
        var refused = PreferenceTransfer.Preview(bad, new LabSettings()).Refused;
        Assert.Contains(refused, r => r.StartsWith("lisProcessingId", StringComparison.Ordinal));
        Assert.Contains(refused, r => r.StartsWith("lisSendingFacility", StringComparison.Ordinal));

        var clamped = new LabSettings { LisProcessingId = "Q", LisEncoding = "EBCDIC", LisSendingApplication = "", UpdateManifestUrl = "http://x" };
        clamped.Clamp();
        Assert.Equal("P", clamped.LisProcessingId);
        Assert.Equal("UTF-8", clamped.LisEncoding);
        Assert.Equal("HemoIQ", clamped.LisSendingApplication);
        Assert.Equal(Services.Updates.UpdateCheckService.DefaultManifestUrl, clamped.UpdateManifestUrl);
    }
}
