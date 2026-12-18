using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>
/// Two workstations on one database, as on a shared SQL Server database. Runs on SQLite by default
/// and on SQL Server when HEMOIQ_TEST_SQLSERVER is set: the rules are the same on both.
/// Each "workstation" is its own DatabaseService (own connection and session); the signed-in
/// Windows login is switched before each step, as two technologists at two benches would be.
/// </summary>
[Collection("PersistentDatabase")]
public class SimultaneousUserTests
{
    private static T As<T>(string login, Func<T> action)
    {
        var previous = AccessControl.CurrentLogin;
        AccessControl.CurrentLogin = login;
        try { return action(); }
        finally { AccessControl.CurrentLogin = previous; }
    }

    private static void As(string login, Action action) => As(login, () => { action(); return 0; });

    private static (int PanelId, int RunId) Setup(IsolatedDatabase iso, string accession)
    {
        iso.Db.AddSpecimen(accession, "serum", null);
        var panelId = iso.Db.AddPanel("Shared panel", "LOT-S", "V", 3, null, false);
        iso.Db.LinkSpecimenPanel(accession, panelId);
        var runId = iso.Db.AddPanelRun(accession, panelId, CellTreatment.None, SerumTreatment.None);
        // Setting up is not "working on it": let either workstation start.
        iso.Db.ReleaseSpecimen(accession);
        return (panelId, runId);
    }

    [Fact]
    public void SecondWorkstation_CannotChangeInvestigation_WhileFirstIsWorkingOnIt()
    {
        using var iso = new IsolatedDatabase();
        var (_, runId) = Setup(iso, "SIM-1");
        using var bench2 = iso.OpenAnotherWorkstation();

        As("tech.a", () => iso.Db.SaveReaction(runId, "1", "0", "0", "2+", "NT"));

        var ex = Assert.Throws<RecordInUseException>(() =>
            As("tech.b", () => bench2.SaveReaction(runId, "2", "0", "0", "1+", "NT")));
        Assert.Equal("tech.a", ex.HeldBy);
        Assert.Contains("in use by tech.a", ex.Message);
        Assert.Equal("tech.a", bench2.GetSpecimenHolder("SIM-1")?.Login);

        // Nothing from the refused save was written.
        Assert.DoesNotContain(iso.Db.GetReactions(runId), r => r.CellNumber == "2");
    }

    [Fact]
    public void SupervisorCannotConfirm_WhileTechnologistIsEnteringResults()
    {
        using var iso = new IsolatedDatabase();
        var (_, runId) = Setup(iso, "SIM-2");
        using var supervisorBench = iso.OpenAnotherWorkstation();

        As("tech.a", () => iso.Db.SaveReaction(runId, "1", "0", "0", "2+", "NT"));

        Assert.Throws<RecordInUseException>(() =>
            As("sup.b", () => supervisorBench.SetSpecimenFinalCall("SIM-2", "anti-K", null, "SB")));
        Assert.False(iso.Db.GetSpecimen("SIM-2")!.HasFinalCall);
    }

    [Fact]
    public void Hold_IsReleased_WhenWorkstationMovesToAnotherInvestigation()
    {
        using var iso = new IsolatedDatabase();
        var (_, runId) = Setup(iso, "SIM-3");
        iso.Db.AddSpecimen("SIM-3B", "serum", null);
        using var bench2 = iso.OpenAnotherWorkstation();

        As("tech.a", () => iso.Db.SaveReaction(runId, "1", "0", "0", "2+", "NT"));
        As("tech.a", () => iso.Db.SetSpecimenActive("SIM-3B", false));

        Assert.Null(bench2.GetSpecimenHolder("SIM-3"));
        As("tech.b", () => bench2.SaveReaction(runId, "2", "0", "0", "1+", "NT"));
        Assert.Contains(iso.Db.GetReactions(runId), r => r.CellNumber == "2" && r.AHG == "1+");
    }

    [Fact]
    public void Hold_IsReleased_WhenHemoIQCloses()
    {
        using var iso = new IsolatedDatabase();
        var (_, runId) = Setup(iso, "SIM-4");
        var bench2 = iso.OpenAnotherWorkstation();

        As("tech.b", () => bench2.SaveReaction(runId, "1", "0", "0", "2+", "NT"));
        bench2.Dispose();

        // Bench 1 set the investigation up earlier, so it must load bench 2's result before saving.
        iso.Db.NoteSpecimenOpened("SIM-4");
        As("tech.a", () => iso.Db.SaveReaction(runId, "2", "0", "0", "1+", "NT"));
        Assert.Equal(2, iso.Db.GetReactions(runId).Count(r => r.AHG != "NT"));
    }

    [Fact]
    public void SamePersonAtSameWorkstation_TakesOverTheirOwnHold()
    {
        // HemoIQ was closed abruptly and opened again: the old session's hold must not lock the user out.
        using var iso = new IsolatedDatabase();
        var (_, runId) = Setup(iso, "SIM-5");
        using var reopened = iso.OpenAnotherWorkstation();

        As("tech.a", () => iso.Db.SaveReaction(runId, "1", "0", "0", "2+", "NT"));
        As("tech.a", () => reopened.SaveReaction(runId, "2", "0", "0", "1+", "NT"));
        Assert.Equal(2, iso.Db.GetReactions(runId).Count(r => r.AHG != "NT"));
    }

    [Fact]
    public void SaveFromOutOfDateScreen_IsRefused_UntilInvestigationIsOpenedAgain()
    {
        using var iso = new IsolatedDatabase();
        var (_, runId) = Setup(iso, "SIM-6");
        using var bench2 = iso.OpenAnotherWorkstation();

        // Bench 1 shows the investigation; then bench 2 records a result and moves on.
        iso.Db.NoteSpecimenOpened("SIM-6");
        As("tech.b", () => bench2.SaveReaction(runId, "1", "0", "0", "3+", "NT"));
        bench2.ReleaseSpecimen("SIM-6");

        // Bench 1's screen predates that result: its save must not overwrite it.
        var ex = Assert.Throws<RecordChangedException>(() =>
            As("tech.a", () => iso.Db.SaveReaction(runId, "1", "0", "0", "0", "NT")));
        Assert.Equal("tech.b", ex.ChangedBy);
        Assert.Equal("3+", iso.Db.GetReactions(runId).Single(r => r.CellNumber == "1").AHG);

        // Still refused on retry until the screen is reloaded.
        Assert.Throws<RecordChangedException>(() =>
            As("tech.a", () => iso.Db.SaveReaction(runId, "1", "0", "0", "0", "NT")));

        iso.Db.NoteSpecimenOpened("SIM-6");
        As("tech.a", () => iso.Db.SaveReaction(runId, "1", "0", "0", "0", "NT"));
        Assert.Equal("0", iso.Db.GetReactions(runId).Single(r => r.CellNumber == "1").AHG);
    }

    [Fact]
    public void OwnSaves_DoNotCountAsSomeoneElsesChange()
    {
        using var iso = new IsolatedDatabase();
        var (_, runId) = Setup(iso, "SIM-7");
        iso.Db.NoteSpecimenOpened("SIM-7");
        As("tech.a", () =>
        {
            iso.Db.SaveReaction(runId, "1", "0", "0", "2+", "NT");
            iso.Db.SaveReaction(runId, "2", "0", "0", "1+", "NT");
            iso.Db.SaveReaction(runId, "3", "0", "0", "0", "NT");
        });
        Assert.Equal(3, iso.Db.GetReactions(runId).Count);
    }

    [Fact]
    public void RefusedWrite_IsNotAudited()
    {
        using var iso = new IsolatedDatabase();
        var (_, runId) = Setup(iso, "SIM-8");
        using var bench2 = iso.OpenAnotherWorkstation();
        As("tech.a", () => iso.Db.SaveReaction(runId, "1", "0", "0", "2+", "NT"));
        var before = iso.Db.GetAuditEvents().Count;

        Assert.Throws<RecordInUseException>(() =>
            As("tech.b", () => bench2.SetSpecimenActive("SIM-8", false)));
        Assert.Equal(before, iso.Db.GetAuditEvents().Count);
        Assert.True(iso.Db.GetSpecimen("SIM-8")!.IsActive);
    }
}
