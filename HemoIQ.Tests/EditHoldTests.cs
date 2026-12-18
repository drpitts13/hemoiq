using System.Text.RegularExpressions;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.ViewModels;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;

namespace HemoIQ.Tests;

/// <summary>
/// Panels, patients and rules are held for editing: while one workstation has one open for editing,
/// the others can view it but every change from them is refused, until the hold is lifted. Runs on
/// SQLite by default and on SQL Server when HEMOIQ_TEST_SQLSERVER is set.
/// </summary>
[Collection("PersistentDatabase")]
public class EditHoldTests
{
    private static T As<T>(string login, Func<T> action)
    {
        var previous = AccessControl.CurrentLogin;
        AccessControl.CurrentLogin = login;
        try { return action(); }
        finally { AccessControl.CurrentLogin = previous; }
    }

    private static void As(string login, Action action) => As(login, () => { action(); return 0; });

    private static string Key(int id) => id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Makes every hold look as if its workstation stopped renewing it an hour ago.</summary>
    private static void LapseAllHolds(IsolatedDatabase iso)
    {
        var past = DateTime.UtcNow.AddHours(-1).ToString("o");
        const string sql = "UPDATE record_leases SET renewed_at_utc = @past, acquired_at_utc = @past WHERE session_id IS NOT NULL";
        if (iso.Target.Provider == DatabaseProvider.SqlServer)
        {
            using var conn = new SqlConnection(iso.Target.ConnectionString);
            conn.Open();
            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@past", past);
            cmd.ExecuteNonQuery();
        }
        else
        {
            using var conn = new SqliteConnection($"Data Source={iso.DbPath};Pooling=False");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("@past", past);
            cmd.ExecuteNonQuery();
        }
    }

    // ── Panels ──────────────────────────────────────────────────────────

    [Fact]
    public void Panel_HeldByOneWorkstation_IsReadOnlyForAnother()
    {
        using var iso = new IsolatedDatabase();
        var panelId = iso.Db.AddPanel("Shared panel", "LOT-H1", "V", 3, null, false);
        var cellId = iso.Db.GetPanelCells(panelId)[0].Id;
        using var bench2 = iso.OpenAnotherWorkstation();

        Assert.Null(As("tech.a", () => iso.Db.TryHoldForEditing(HeldRecord.Panel, Key(panelId))));

        // The second workstation sees who is editing it and cannot take it.
        var holder = As("tech.b", () => bench2.TryHoldForEditing(HeldRecord.Panel, Key(panelId)));
        Assert.NotNull(holder);
        Assert.Equal("tech.a", holder!.Login);
        Assert.Equal("tech.a", As("tech.b", () => bench2.GetEditHolder(HeldRecord.Panel, Key(panelId)))?.Login);
        Assert.Null(As("tech.a", () => iso.Db.GetEditHolder(HeldRecord.Panel, Key(panelId))));

        // It can still read the panel.
        Assert.Equal("Shared panel", As("tech.b", () => bench2.GetPanel(panelId))!.Name);
        Assert.Equal(3, As("tech.b", () => bench2.GetPanelCells(panelId)).Count);

        var auditBefore = iso.Db.GetAuditEvents(int.MaxValue).Count;
        var refused = new (string Change, Action Write)[]
        {
            ("details", () => bench2.UpdatePanel(panelId, "Renamed", "LOT-H1", "V", 3, null, false)),
            ("one antigen", () => bench2.UpdatePanelCellAntigen(cellId, "K", "+")),
            ("typing", () =>
            {
                var cells = bench2.GetPanelCells(panelId);
                cells[0].SetAntigen("K", "+");
                bench2.SavePanelCellEdits(panelId, cells);
            }),
            ("extra antigen", () => bench2.AddPanelExtraAntigen(panelId, "Doa")),
            ("antigen order", () => bench2.SetPanelAntigenOrder(panelId, new[] { "K", "D" })),
            ("activation", () => bench2.SetPanelActive(panelId, false)),
            ("delete", () => bench2.DeletePanel(panelId)),
        };
        foreach (var (change, write) in refused)
        {
            var ex = Assert.Throws<RecordInUseException>(() => As("tech.b", write));
            Assert.Equal(HeldRecord.Panel, ex.Kind);
            Assert.Equal("tech.a", ex.HeldBy);
            Assert.Contains("open for editing by tech.a", ex.Message);
            Assert.Contains("Shared panel", ex.Message);
            Assert.True(ex.Message.Contains("not saved"), change);
        }

        // Nothing from the refused changes was written or audited.
        var stored = iso.Db.GetPanel(panelId)!;
        Assert.Equal("Shared panel", stored.Name);
        Assert.True(stored.IsActive);
        Assert.False(iso.Db.GetPanelCells(panelId)[0].HasTypedAntigen("K") && iso.Db.GetPanelCells(panelId)[0].Antigens["K"] == "+");
        Assert.Empty(iso.Db.GetPanelExtraAntigens(panelId));
        Assert.Equal(auditBefore, iso.Db.GetAuditEvents(int.MaxValue).Count);

        // The holder's own changes go through.
        As("tech.a", () => iso.Db.UpdatePanelCellAntigen(cellId, "K", "+"));
        Assert.Equal("+", iso.Db.GetPanelCells(panelId)[0].Antigens["K"]);
    }

    [Fact]
    public void Panel_CanBeEditedByTheOtherWorkstation_OnceTheHoldIsLifted()
    {
        using var iso = new IsolatedDatabase();
        var panelId = iso.Db.AddPanel("Lift panel", "LOT-H2", "V", 3, null, false);
        using var bench2 = iso.OpenAnotherWorkstation();

        As("tech.a", () => iso.Db.TryHoldForEditing(HeldRecord.Panel, Key(panelId)));
        Assert.Throws<RecordInUseException>(() =>
            As("tech.b", () => bench2.UpdatePanel(panelId, "B's name", "LOT-H2", "V", 3, null, false)));

        As("tech.a", () => iso.Db.ReleaseEditHold(HeldRecord.Panel, Key(panelId)));

        Assert.Null(As("tech.b", () => bench2.GetEditHolder(HeldRecord.Panel, Key(panelId))));
        Assert.Null(As("tech.b", () => bench2.TryHoldForEditing(HeldRecord.Panel, Key(panelId))));
        As("tech.b", () => bench2.UpdatePanel(panelId, "B's name", "LOT-H2", "V", 3, null, false));
        Assert.Equal("B's name", iso.Db.GetPanel(panelId)!.Name);

        // Now the first workstation is the one that may only view it.
        Assert.Equal("tech.b", As("tech.a", () => iso.Db.TryHoldForEditing(HeldRecord.Panel, Key(panelId)))?.Login);
    }

    [Fact]
    public void HoldingOnePanel_DoesNotBlockAnotherPanel_OrAnotherKindOfRecord()
    {
        using var iso = new IsolatedDatabase();
        var held = iso.Db.AddPanel("Held", "LOT-H3", "V", 3, null, false);
        var free = iso.Db.AddPanel("Free", "LOT-H4", "V", 3, null, false);
        var ruleId = iso.Db.AddRule("Free rule", null, "anti-K", null, false, 1);
        using var bench2 = iso.OpenAnotherWorkstation();

        // One workstation may hold several records at once (unlike investigations).
        As("tech.a", () =>
        {
            Assert.Null(iso.Db.TryHoldForEditing(HeldRecord.Panel, Key(held)));
            Assert.Null(iso.Db.TryHoldForEditing(HeldRecord.Patient, "MRN-H3"));
        });
        Assert.Equal("tech.a", As("tech.b", () => bench2.GetEditHolder(HeldRecord.Panel, Key(held)))?.Login);
        Assert.Equal("tech.a", As("tech.b", () => bench2.GetEditHolder(HeldRecord.Patient, "MRN-H3"))?.Login);

        As("tech.b", () => bench2.UpdatePanel(free, "Free, renamed", "LOT-H4", "V", 3, null, false));
        As("tech.b", () => bench2.UpdateRule(ruleId, "Free rule", "changed", "anti-K", null, false, 1));
        Assert.Equal("Free, renamed", iso.Db.GetPanel(free)!.Name);
    }

    [Fact]
    public void LapsedHold_LetsOthersEdit_AndThenRefusesTheFirstWorkstationsOutOfDateSave()
    {
        using var iso = new IsolatedDatabase();
        var panelId = iso.Db.AddPanel("Lapse panel", "LOT-H5", "V", 3, null, false);
        using var bench2 = iso.OpenAnotherWorkstation();

        As("tech.a", () => iso.Db.TryHoldForEditing(HeldRecord.Panel, Key(panelId)));
        // Workstation A stops renewing (HemoIQ was closed abruptly, or the network dropped).
        LapseAllHolds(iso);

        Assert.Null(As("tech.b", () => bench2.GetEditHolder(HeldRecord.Panel, Key(panelId))));
        Assert.Null(As("tech.b", () => bench2.TryHoldForEditing(HeldRecord.Panel, Key(panelId))));
        As("tech.b", () => bench2.UpdatePanel(panelId, "B's name", "LOT-H5", "V", 3, null, false));
        As("tech.b", () => bench2.ReleaseEditHold(HeldRecord.Panel, Key(panelId)));

        // A's renewal fails, and A's save from what it showed before B's change is refused.
        Assert.False(As("tech.a", () => iso.Db.RenewEditHold(HeldRecord.Panel, Key(panelId))));
        var ex = Assert.Throws<RecordChangedException>(() =>
            As("tech.a", () => iso.Db.UpdatePanel(panelId, "A's name", "LOT-H5", "V", 3, null, false)));
        Assert.Contains("tech.b", ex.Message);
        Assert.Contains("open it again", ex.Message);
        Assert.Equal("B's name", iso.Db.GetPanel(panelId)!.Name);

        // Opening it again starts from B's version, and A's change then goes through.
        Assert.Null(As("tech.a", () => iso.Db.TryHoldForEditing(HeldRecord.Panel, Key(panelId))));
        As("tech.a", () => iso.Db.UpdatePanel(panelId, "A's name", "LOT-H5", "V", 3, null, false));
        Assert.Equal("A's name", iso.Db.GetPanel(panelId)!.Name);
    }

    [Fact]
    public void RenewedHold_IsStillHeld()
    {
        using var iso = new IsolatedDatabase();
        var panelId = iso.Db.AddPanel("Renew panel", "LOT-H6", "V", 3, null, false);
        using var bench2 = iso.OpenAnotherWorkstation();

        As("tech.a", () => iso.Db.TryHoldForEditing(HeldRecord.Panel, Key(panelId)));
        LapseAllHolds(iso);
        Assert.True(As("tech.a", () => iso.Db.RenewEditHold(HeldRecord.Panel, Key(panelId))));
        Assert.Equal("tech.a", As("tech.b", () => bench2.GetEditHolder(HeldRecord.Panel, Key(panelId)))?.Login);
    }

    [Fact]
    public void Holds_AreReleased_WhenHemoIQCloses()
    {
        using var iso = new IsolatedDatabase();
        var panelId = iso.Db.AddPanel("Close panel", "LOT-H7", "V", 3, null, false);
        var bench1 = iso.OpenAnotherWorkstation();
        using var bench2 = iso.OpenAnotherWorkstation();

        As("tech.a", () => bench1.TryHoldForEditing(HeldRecord.Panel, Key(panelId)));
        As("tech.a", () => bench1.TryHoldForEditing(HeldRecord.Patient, "MRN-H7"));
        Assert.NotNull(As("tech.b", () => bench2.GetEditHolder(HeldRecord.Panel, Key(panelId))));
        bench1.Dispose();

        Assert.Null(As("tech.b", () => bench2.GetEditHolder(HeldRecord.Panel, Key(panelId))));
        Assert.Null(As("tech.b", () => bench2.GetEditHolder(HeldRecord.Patient, "MRN-H7")));
    }

    [Fact]
    public void EditHold_ReleasesWhenTheEditorCloses()
    {
        using var iso = new IsolatedDatabase();
        var panelId = iso.Db.AddPanel("Editor panel", "LOT-H8", "V", 3, null, false);
        using var bench2 = iso.OpenAnotherWorkstation();

        var hold = As("tech.a", () => EditHold.Begin(iso.Db, HeldRecord.Panel, Key(panelId), out var h1));
        Assert.NotNull(hold);
        var second = As("tech.b", () => EditHold.Begin(bench2, HeldRecord.Panel, Key(panelId), out var h2));
        Assert.Null(second);

        As("tech.b", () =>
        {
            EditHold.Begin(bench2, HeldRecord.Panel, Key(panelId), out var holder);
            var notice = EditHold.ReadOnlyNotice(bench2.DescribeHeldRecord(HeldRecord.Panel, Key(panelId)), holder!);
            Assert.StartsWith("Read-only: Panel #", notice);
            Assert.Contains("Editor panel, lot LOT-H8", notice);
            Assert.Contains("tech.a on ", notice);
        });

        As("tech.a", () => hold!.Dispose());
        using var nowB = As("tech.b", () => EditHold.Begin(bench2, HeldRecord.Panel, Key(panelId), out var h3));
        Assert.NotNull(nowB);
    }

    [Fact]
    public void SamePersonAtSameWorkstation_IsNotLockedOutByTheirOwnHold()
    {
        using var iso = new IsolatedDatabase();
        var panelId = iso.Db.AddPanel("Own panel", "LOT-H9", "V", 3, null, false);
        using var secondWindow = iso.OpenAnotherWorkstation();

        As("tech.a", () => iso.Db.TryHoldForEditing(HeldRecord.Panel, Key(panelId)));
        // For example after HemoIQ was closed abruptly and opened again.
        Assert.Null(As("tech.a", () => secondWindow.TryHoldForEditing(HeldRecord.Panel, Key(panelId))));
        As("tech.a", () => secondWindow.UpdatePanel(panelId, "Own, renamed", "LOT-H9", "V", 3, null, false));
    }

    // ── Patients ────────────────────────────────────────────────────────

    [Fact]
    public void Patient_HeldByOneWorkstation_IsReadOnlyForAnother_WhateverTheMrnsCase()
    {
        using var iso = new IsolatedDatabase();
        iso.Db.SavePatient(new Patient { Mrn = "MRN-P1", Name = "Doe, Jane" });
        using var bench2 = iso.OpenAnotherWorkstation();

        Assert.Null(As("tech.a", () => iso.Db.TryHoldForEditing(HeldRecord.Patient, " mrn-p1 ")));
        Assert.Equal("tech.a", As("tech.b", () => bench2.TryHoldForEditing(HeldRecord.Patient, "MRN-P1"))?.Login);
        Assert.Equal("Doe, Jane", As("tech.b", () => bench2.GetPatient("MRN-P1"))!.Name);

        var ex = Assert.Throws<RecordInUseException>(() =>
            As("tech.b", () => bench2.SavePatient(new Patient { Mrn = "mrn-p1", Name = "Changed by B" })));
        Assert.Equal(HeldRecord.Patient, ex.Kind);
        Assert.Contains("Patient MRN-P1 is open for editing by tech.a", ex.Message);
        Assert.Equal("Doe, Jane", iso.Db.GetPatient("MRN-P1")!.Name);

        As("tech.a", () => iso.Db.SavePatient(new Patient { Mrn = "MRN-P1", Name = "Changed by A" }));
        As("tech.a", () => iso.Db.ReleaseEditHold(HeldRecord.Patient, "MRN-P1"));
        As("tech.b", () => bench2.SavePatient(new Patient { Mrn = "MRN-P1", Name = "Changed by B" }));
        Assert.Equal("Changed by B", iso.Db.GetPatient("MRN-P1")!.Name);
    }

    [Fact]
    public void NewPatient_BeingEntered_CannotBeCreatedByAnotherWorkstationAtTheSameTime()
    {
        using var iso = new IsolatedDatabase();
        using var bench2 = iso.OpenAnotherWorkstation();

        As("tech.a", () => iso.Db.TryHoldForEditing(HeldRecord.Patient, "MRN-NEW"));
        Assert.Throws<RecordInUseException>(() =>
            As("tech.b", () => bench2.SavePatient(new Patient { Mrn = "MRN-NEW", Name = "From B" })));
        As("tech.a", () => iso.Db.SavePatient(new Patient { Mrn = "MRN-NEW", Name = "From A" }));
        Assert.Equal("From A", iso.Db.GetPatient("MRN-NEW")!.Name);
    }

    // ── Rules ───────────────────────────────────────────────────────────

    [Fact]
    public void Rule_HeldByOneWorkstation_IsReadOnlyForAnother()
    {
        using var iso = new IsolatedDatabase();
        var ruleId = iso.Db.AddRule("Held rule", "original", "anti-K", null, false, 1);
        using var bench2 = iso.OpenAnotherWorkstation();

        As("sup.a", () => iso.Db.TryHoldForEditing(HeldRecord.Rule, Key(ruleId)));
        Assert.Equal("sup.a", As("sup.b", () => bench2.GetEditHolder(HeldRecord.Rule, Key(ruleId)))?.Login);

        var update = Assert.Throws<RecordInUseException>(() =>
            As("sup.b", () => bench2.UpdateRule(ruleId, "Held rule", "changed by B", "anti-K", null, false, 1)));
        Assert.Contains("Rule 'Held rule' is open for editing by sup.a", update.Message);
        Assert.Throws<RecordInUseException>(() => As("sup.b", () => bench2.DeleteRule(ruleId)));

        // A rule import from the other workstation changes nothing either.
        var file = RuleTransfer.Export(new[] { new Rule
        {
            RuleId = ruleId, Name = "Held rule", Description = "imported by B", Antibody = "anti-K", MinRuleoutCount = 1,
        } }, DateTime.Now);
        var preview = RuleTransfer.Preview(file, bench2.GetAllRules(), bench2.GetKnownAntigens());
        Assert.ThrowsAny<InvalidOperationException>(() => As("sup.b", () => RuleTransfer.Apply(bench2, preview)));

        var stored = iso.Db.GetRule(ruleId)!;
        Assert.Equal("original", stored.Description);

        As("sup.a", () => iso.Db.ReleaseEditHold(HeldRecord.Rule, Key(ruleId)));
        As("sup.b", () => bench2.UpdateRule(ruleId, "Held rule", "changed by B", "anti-K", null, false, 1));
        Assert.Equal("changed by B", iso.Db.GetRule(ruleId)!.Description);
    }

    // ── Every writer checks ─────────────────────────────────────────────

    private static readonly (string Method, string Reason)[] Reviewed =
    {
        ("AddPanel", "creates a new panel, which no one else can have open yet"),
        ("AddRule", "creates a new rule, which no one else can have open yet"),
    };

    private static List<string> UnguardedWriters()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HemoIQ", "HemoIQ.csproj")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var src = File.ReadAllText(Path.Combine(dir!.FullName, "HemoIQ", "Data", "DatabaseService.cs"));
        var methods = Regex.Split(src, @"\n(?=        (?:public|private|internal)[^\n]*\()");
        var bodies = new Dictionary<string, string>();
        foreach (var body in methods)
        {
            var m = Regex.Match(body, @"^\s*(?:public|private|internal)[^\n(]*?(\w+)\s*\(");
            if (m.Success) bodies[m.Groups[1].Value] = bodies.GetValueOrDefault(m.Groups[1].Value) + body;
        }
        var writes = new Regex(
            @"(INSERT(?: OR \w+)? INTO|UPDATE|DELETE FROM)\s+(patients|panels|panel_cells|panel_extra_antigens|panel_cell_extra_antigens|panel_antigen_order|rules)\b");
        bool Guarded(string body) => body.Contains("GuardPanelWrite(") || body.Contains("GuardRecordWrite(");

        // Private helpers that write: each public method that reaches one must be guarded itself.
        var writers = bodies.Where(b => writes.IsMatch(b.Value)).Select(b => b.Key).ToHashSet();
        bool changed;
        do
        {
            changed = false;
            foreach (var (name, body) in bodies)
            {
                if (writers.Contains(name) || Guarded(body)) continue;
                if (writers.Any(w => Regex.IsMatch(body, $@"(?<!\.)\b{w}\(") && w != name))
                {
                    writers.Add(name);
                    changed = true;
                }
            }
        } while (changed);

        return methods
            .Select(b => Regex.Match(b, @"^\s*public[^\n(]*?(\w+)\s*\("))
            .Where(m => m.Success && writers.Contains(m.Groups[1].Value))
            .Select(m => m.Groups[1].Value)
            .Distinct()
            .Where(n => !Guarded(bodies[n]))
            .ToList();
    }

    [Fact]
    public void EveryPanelPatientAndRuleWriter_RespectsAnotherWorkstationsHold()
    {
        var unguarded = UnguardedWriters().Where(n => Reviewed.All(r => r.Method != n)).ToList();
        Assert.True(unguarded.Count == 0,
            "These DatabaseService methods change a panel, patient or rule without GuardPanelWrite or GuardRecordWrite, " +
            "so on a shared database they could overwrite a record someone else has open for editing: " +
            string.Join(", ", unguarded));
    }

    [Fact]
    public void ReviewedList_HasNoStaleEntries()
    {
        var current = UnguardedWriters();
        var stale = Reviewed.Where(r => !current.Contains(r.Method)).Select(r => r.Method).ToList();
        Assert.True(stale.Count == 0, "Remove reviewed entries that are now guarded or gone: " + string.Join(", ", stale));
    }
}
