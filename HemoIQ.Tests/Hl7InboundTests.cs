using System.Text;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Services.Lis;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>HL7 v2 inbound ADT and orders from a watched folder (#26).</summary>
public sealed class Hl7InboundTests : IDisposable
{
    private readonly IsolatedDatabase _iso = new();
    private readonly SettingsProvider _settings = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "hemoiq_in_" + Guid.NewGuid().ToString("N"));
    private static readonly DateTime Now = new(2026, 12, 28, 10, 0, 0);

    public Hl7InboundTests()
    {
        Directory.CreateDirectory(_folder);
        _settings.Current.LisInboundFolder = _folder;
        _settings.Current.LisSendingFacility = "BB LAB";
    }

    public void Dispose()
    {
        _iso.Dispose();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private Hl7InboundService Service() => new(_iso.Db, _settings, () => Now);

    private const string AdtA04 =
        "MSH|^~\\&|ADT|HOSP|HemoIQ|BB|202612280900||ADT^A04^ADT_A01|MSG0001|P|2.5\r" +
        "PID|1||12345^^^HOSP^PI~MRN900^^^HOSP^MR||O\\T\\Brien\\F\\Smith^Ann^Marie||19610402|F\r" +
        "PV1|1|I|WARD7^12^B||||||||||||||||ENC555\r";

    private static string Orm(string control = "NW", string accession = "BB26-0001", string mrn = "MRN900") =>
        "MSH|^~\\&|LIS|HOSP|HemoIQ|BB|202612280905||ORM^O01^ORM_O01|MSG0002|P|2.5\n" +
        $"PID|1||{mrn}^^^HOSP^MR||DOE^JANE||19800115|F\n" +
        "PV1|1|O|CLINIC3^^^MAIN||||||||||||||||ENC777\n" +
        $"ORC|{control}|PL1|{accession}\n" +
        $"OBR|1|PL1|{accession}|ABID^Antibody identification^L|||202612200730|||||||202612200810|SER|1234^Ordering^Olive\n";

    [Fact]
    public void Parser_HandlesRepetitionsComponentsAndEscapes()
    {
        var msg = Hl7Message.Parse(AdtA04);
        Assert.Equal("ADT^A04", msg.MessageType);
        Assert.Equal("MSG0001", msg.ControlId);
        Assert.Equal("2.5", msg.Version);
        var pid = msg.First("PID")!;
        Assert.Equal(2, pid.Repetitions(3).Count);
        Assert.Equal("MRN900", Hl7InboundService.Mrn(pid));
        Assert.Equal("O&Brien|Smith", pid.Get(5, 1));
        Assert.Equal("Ann", pid.Get(5, 2));
        Assert.Equal("^~\\&", msg.Header.Get(2));
        Assert.Equal("2026-12-28", Hl7Message.StoredDate("20261228093015.123+0100", dateOnly: true));
        Assert.Equal("2026-12-28 09:30", Hl7Message.StoredDate("202612280930-0500"));
        Assert.Null(Hl7Message.StoredDate("notadate"));
    }

    [Fact]
    public void Parser_UsesTheMessagesOwnDelimitersAndHexEscapes()
    {
        // Field #, component *, repetition @, escape !, subcomponent $.
        var msg = Hl7Message.Parse("MSH#*@!$#A#B#C#D#20261228##ADT*A08#X1#P#2.5\rPID#1##M1*A*B*C*MR@M2##SMITH!S!JR*J!X41!!E!\r");
        Assert.Equal("ADT^A08", msg.MessageType);
        var pid = msg.First("PID")!;
        Assert.Equal(2, pid.Repetitions(3).Count);
        Assert.Equal("M1", Hl7InboundService.Mrn(pid));
        Assert.Equal("SMITH*JR", pid.Get(5, 1));
        Assert.Equal("JA!", pid.Get(5, 2));
    }

    [Theory]
    [InlineData("")]
    [InlineData("PID|1||X")]
    [InlineData("MSH|^~|bad")]
    public void Parser_RefusesWhatIsNotHl7(string text) =>
        Assert.Throws<Hl7ParseException>(() => Hl7Message.Parse(text));

    [Fact]
    public void AdtA04_CreatesThePatient_AndAcksAA()
    {
        var (result, ack) = Service().Process(AdtA04, "a04.hl7");
        Assert.True(result.Accepted, result.Error);
        var p = _iso.Db.GetPatient("MRN900")!;
        Assert.Equal("O&Brien|Smith, Ann Marie", p.Name);
        Assert.Equal("1961-04-02", p.DateOfBirth);
        Assert.Equal(PatientSex.Female, p.Sex);
        var parsed = Hl7Message.Parse(ack);
        Assert.Equal("ACK^A04", parsed.MessageType);
        Assert.Equal("AA", parsed.First("MSA")!.Get(1));
        Assert.Equal("MSG0001", parsed.First("MSA")!.Get(2));
        Assert.Contains(_iso.Db.GetAuditEventsByAction("add_patient"), e => e.EntityId == "MRN900");
        Assert.Single(_iso.Db.GetAuditEventsByAction(Hl7InboundService.AcceptedAction));
    }

    [Fact]
    public void AdtA08_UpdatesDemographics_ButKeepsLabFields()
    {
        _iso.Db.SavePatient(new Patient { Mrn = "MRN900", Name = "OLD, NAME", AntigenNegative = "K", BloodBankComments = "warm auto" });
        var (result, _) = Service().Process(AdtA04.Replace("ADT^A04", "ADT^A08"), "a08.hl7");
        Assert.True(result.Accepted, result.Error);
        var p = _iso.Db.GetPatient("MRN900")!;
        Assert.StartsWith("O&Brien", p.Name);
        Assert.Equal("K", p.AntigenNegative);
        Assert.Equal("warm auto", p.BloodBankComments);
    }

    [Fact]
    public void OrmO01_CreatesTheSpecimenThroughTheAuditedPaths()
    {
        var (result, ack) = Service().Process(Orm(), "orm.hl7");
        Assert.True(result.Accepted, result.Error);
        var s = _iso.Db.GetSpecimen("BB26-0001")!;
        Assert.Equal("serum", s.Type);
        Assert.Equal("MRN900", s.Mrn);
        Assert.Equal("2026-12-20 07:30", s.CollectedAt);
        Assert.Equal("2026-12-20 08:10", s.ReceivedAt);
        Assert.Equal("Olive Ordering", s.OrderingProvider);
        Assert.Equal("CLINIC3", s.OrderingLocation);
        Assert.Equal("ENC777", s.EncounterNumber);
        Assert.Contains("BB26-0001", result.Accession);
        foreach (var action in new[] { "add_specimen", "update_mrn", "update_collection", "update_origin", "update_encounter" })
            Assert.Contains(_iso.Db.GetAuditEventsByAction(action), e => e.EntityId == "BB26-0001");
        Assert.Equal("AA", Hl7Message.Parse(ack).First("MSA")!.Get(1));
    }

    [Fact]
    public void Order_NeverChangesAConfirmedSpecimen()
    {
        Service().Process(Orm(), "orm.hl7");
        _iso.Db.SetSpecimenFinalCall("BB26-0001", "anti-K", null, "JD", new DateTime(2026, 12, 21, 9, 0, 0));
        var before = _iso.Db.GetSpecimen("BB26-0001")!;
        var (result, ack) = Service().Process(Orm().Replace("202612200730", "202612200700"), "orm2.hl7");
        Assert.False(result.Accepted);
        Assert.Equal("AE", result.AckCode);
        Assert.Contains("confirmed identification", result.Error);
        Assert.Equal(before.CollectedAt, _iso.Db.GetSpecimen("BB26-0001")!.CollectedAt);
        var parsed = Hl7Message.Parse(ack);
        Assert.Equal("AE", parsed.First("MSA")!.Get(1));
        Assert.NotNull(parsed.First("ERR"));
        Assert.Contains(_iso.Db.GetAuditEventsByAction(Hl7InboundService.RefusedAction), e => e.EntityId == "BB26-0001");
    }

    [Fact]
    public void Order_ForAnotherPatientsSpecimen_IsRefused()
    {
        Service().Process(Orm(), "orm.hl7");
        var (result, _) = Service().Process(Orm(mrn: "MRN111"), "orm2.hl7");
        Assert.Equal("AE", result.AckCode);
        Assert.Equal("MRN900", _iso.Db.GetSpecimen("BB26-0001")!.Mrn);
        // The whole message is one transaction: the second patient was not created either.
        Assert.Null(_iso.Db.GetPatient("MRN111"));
    }

    [Fact]
    public void InvalidValue_AppliesNothing()
    {
        var future = Orm().Replace("202612200730", "209912280730");
        var (result, _) = Service().Process(future, "orm.hl7");
        Assert.Equal("AE", result.AckCode);
        Assert.Null(_iso.Db.GetSpecimen("BB26-0001"));
        Assert.Null(_iso.Db.GetPatient("MRN900"));
    }

    [Fact]
    public void Cancel_CancelsAnOpenInvestigation()
    {
        Service().Process(Orm(), "orm.hl7");
        var (result, _) = Service().Process(Orm("CA"), "ca.hl7");
        Assert.True(result.Accepted, result.Error);
        Assert.True(_iso.Db.GetSpecimen("BB26-0001")!.IsCancelled);
    }

    [Theory]
    [InlineData("ORU^R01")]
    [InlineData("ADT^A03")]
    public void UnsupportedTypes_AreRejectedAR(string type)
    {
        var (result, ack) = Service().Process(AdtA04.Replace("ADT^A04^ADT_A01", type), "x.hl7");
        Assert.Equal("AR", result.AckCode);
        Assert.Contains(Hl7AckBuilder.UnsupportedMessageType, ack);
    }

    [Fact]
    public void BadAccession_IsRefused()
    {
        var (result, _) = Service().Process(Orm(accession: "BAD ACC;DROP"), "x.hl7");
        Assert.Equal("AE", result.AckCode);
        Assert.Empty(_iso.Db.GetAllSpecimens());
    }

    [Fact]
    public void ProcessPending_WritesAcksAndMovesFiles_AndTheLogShowsThem()
    {
        File.WriteAllText(Path.Combine(_folder, "1.hl7"), AdtA04, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(_folder, "2.hl7"), "garbage", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(_folder, "ignore.tmp"), "x");
        var results = Service().ProcessPending();
        Assert.Equal(2, results.Count);
        Assert.True(File.Exists(Path.Combine(_folder, Hl7InboundService.ProcessedFolder, "1.hl7")));
        Assert.True(File.Exists(Path.Combine(_folder, Hl7InboundService.ErrorFolder, "2.hl7")));
        Assert.True(File.Exists(Path.Combine(_folder, "ignore.tmp")));
        var acks = Directory.GetFiles(Path.Combine(_folder, Hl7InboundService.AckFolder));
        Assert.Equal(2, acks.Length);
        Assert.Empty(Service().PendingFiles());

        var log = Hl7InboundService.RecentMessages(_iso.Db);
        Assert.Equal(2, log.Count);
        Assert.Contains(log, r => r.Outcome == "Accepted" && r.MessageType == "ADT^A04" && r.File == "1.hl7");
        Assert.Contains(log, r => r.Outcome.StartsWith("Refused (AR)") && r.Error != null);
    }

    [Fact]
    public void NeedsRecordResults()
    {
        _iso.As("adm", () => _iso.Db.SaveUser(new AppUser { Login = "adm", Initials = "AD", Name = "Admin", Role = UserRole.Administrator }));
        _iso.As("nobody", () => Assert.Throws<UnauthorizedAccessException>(() => Service().Process(AdtA04, "a.hl7")));
        Assert.Null(_iso.Db.GetPatient("MRN900"));
    }

    [Fact]
    public void Off_WhenNoFolder()
    {
        _settings.Current.LisInboundFolder = "";
        Assert.False(Service().IsEnabled);
        Assert.Empty(Service().ProcessPending());
    }

    [Theory]
    [InlineData("SER", "serum")]
    [InlineData("PLAS", "plasma")]
    [InlineData("", "serum")]
    [InlineData("XYZ", "serum")]
    public void SpecimenTypeMapping(string code, string expected) =>
        Assert.Equal(expected, Hl7InboundService.SpecimenType(code, "serum"));
}
