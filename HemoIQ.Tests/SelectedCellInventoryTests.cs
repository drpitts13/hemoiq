using System.Runtime.CompilerServices;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.ViewModels;

namespace HemoIQ.Tests;

/// <summary>#28: the selected-cell inventory (rare-cell vials): storage, search, stock changes, audit and permission.</summary>
[Collection("PersistentDatabase")]
public class SelectedCellInventoryTests
{
    private static SelectedCellVial Vial(string label, string profile, int vials = 2, string? expires = null) => new()
    {
        CellLabel = label,
        Antigens = SelectedCellInventory.ParseProfile(profile),
        VialCount = vials,
        ExpirationDate = expires ?? DateTime.Today.AddDays(120).ToString("yyyy-MM-dd"),
        Source = "Ref lab",
        LotNumber = "RC-1",
        Location = "Freezer 2 / box 4",
    };

    [Fact]
    public void ParseProfile_ReadsPairsSingleSidesAndCaseSensitiveNames()
    {
        var p = SelectedCellInventory.ParseProfile("Jk(a-b-) K+ k- Lu(b-) Fy(a+b-) E- e+");
        Assert.Equal("-", p["Jka"]);
        Assert.Equal("-", p["Jkb"]);
        Assert.Equal("+", p["K"]);
        Assert.Equal("-", p["k"]);
        Assert.Equal("-", p["Lub"]);
        Assert.False(p.ContainsKey("Lua"));
        Assert.Equal("+", p["Fya"]);
        Assert.Equal("-", p["Fyb"]);
        Assert.Equal("-", p["E"]);
        Assert.Equal("+", p["e"]);
        Assert.Empty(SelectedCellInventory.ParseProfile("  "));
    }

    [Fact]
    public void Search_MatchesAProfile_OrWords_InStockFirst()
    {
        var vials = new[]
        {
            Vial("Jk null A", "Jk(a-b-) K-") , Vial("K+k- donor", "K+ k- Jk(a+b+)"),
            Vial("Jk null B (empty)", "Jk(a-b-)", vials: 0),
        };
        for (var i = 0; i < vials.Length; i++) vials[i].Id = i + 1;

        var jkNull = SelectedCellInventory.Search(vials, "Jk(a-b-)");
        Assert.Equal(new[] { "Jk null A", "Jk null B (empty)" }, jkNull.Select(v => v.CellLabel));
        Assert.Equal(new[] { "Jk null A" }, SelectedCellInventory.Search(vials, "Jk(a-b-)", inStockOnly: true).Select(v => v.CellLabel));
        Assert.Equal(new[] { "K+k- donor" }, SelectedCellInventory.Search(vials, "K+ k-").Select(v => v.CellLabel));
        // k- must not match a K- (case-sensitive antigen names).
        Assert.Empty(SelectedCellInventory.Search(vials, "k- K-"));
        Assert.Equal(3, SelectedCellInventory.Search(vials, "freezer 2").Count);
    }

    [Fact]
    public void AddUseAndStatus_AreStored_Validated_AndAudited()
    {
        using var iso = new IsolatedDatabase();
        var id = iso.Db.AddSelectedCell(Vial("Lu(b-) donor 7", "Lu(a+b-)", vials: 2));
        var stored = iso.Db.GetSelectedCell(id)!;
        Assert.Equal("Lub-", stored.ProfileDisplay.Split(' ').Single(t => t.StartsWith("Lub", StringComparison.Ordinal)));
        Assert.True(stored.IsInStock);
        Assert.Single(iso.Db.GetAuditEventsByAction("add_selected_cell"));

        Assert.Equal(1, iso.Db.UseSelectedCellVials(id, 1, "SPEC-1"));
        Assert.Equal(0, iso.Db.UseSelectedCellVials(id, 1));
        var used = iso.Db.GetSelectedCell(id)!;
        Assert.Equal(SelectedCellVial.UsedUp, used.Status);
        Assert.False(used.IsInStock);
        Assert.Equal(2, iso.Db.GetAuditEventsByAction("use_selected_cell").Count);
        Assert.Contains(iso.Db.GetAuditEventsByAction("use_selected_cell"), a => (a.AfterJson ?? "").Contains("SPEC-1", StringComparison.Ordinal));

        var ex = Assert.Throws<InvalidOperationException>(() => iso.Db.UseSelectedCellVials(id, 1));
        Assert.Contains("only active cells can be used", ex.Message);

        used.VialCount = 3;
        used.Status = SelectedCellVial.Active;
        iso.Db.UpdateSelectedCell(used, "restocked");
        Assert.Throws<InvalidOperationException>(() => iso.Db.UseSelectedCellVials(id, 4));
        iso.Db.SetSelectedCellStatus(id, SelectedCellVial.Expired);
        Assert.Equal("Expired", iso.Db.GetSelectedCell(id)!.StatusDisplay);
        Assert.Single(iso.Db.GetAuditEventsByAction("update_selected_cell"));
        Assert.Single(iso.Db.GetAuditEventsByAction("set_selected_cell_status"));

        // A save that changes nothing writes no audit entry.
        iso.Db.UpdateSelectedCell(iso.Db.GetSelectedCell(id)!);
        Assert.Single(iso.Db.GetAuditEventsByAction("update_selected_cell"));
    }

    [Theory]
    [InlineData("", "Jk(a-b-)", "label is required")]
    [InlineData("A", "", "antigen profile")]
    [InlineData("A", "Jk(a-b-)", "yyyy-MM-dd", "12/31/2026")]
    public void Add_RefusesIncompleteEntries(string label, string profile, string expected, string? expires = null)
    {
        using var iso = new IsolatedDatabase();
        var v = Vial(label, profile);
        if (expires != null) v.ExpirationDate = expires;
        var ex = Assert.Throws<ArgumentException>(() => iso.Db.AddSelectedCell(v));
        Assert.Contains(expected, ex.Message);
        Assert.Empty(iso.Db.GetSelectedCells());
    }

    [Fact]
    public void Add_RefusesAnUnknownAntigen()
    {
        using var iso = new IsolatedDatabase();
        var v = Vial("X", "K-");
        v.Antigens["Kz"] = "+";
        Assert.Contains("not a known antigen", Assert.Throws<ArgumentException>(() => iso.Db.AddSelectedCell(v)).Message);
    }

    [Fact]
    public void ExpiredVials_CannotBeUsed_AndAreOnTheWorklist()
    {
        using var iso = new IsolatedDatabase();
        var old = iso.Db.AddSelectedCell(Vial("Old Vel- cell", "Vel- K-", expires: DateTime.Today.AddDays(-3).ToString("yyyy-MM-dd")));
        iso.Db.AddSelectedCell(Vial("Soon Kp(b-)", "Kp(a+b-)", expires: DateTime.Today.AddDays(2).ToString("yyyy-MM-dd")));
        iso.Db.AddSelectedCell(Vial("Fine Jk null", "Jk(a-b-)"));

        Assert.Contains("expired", Assert.Throws<InvalidOperationException>(() => iso.Db.UseSelectedCellVials(old, 1)).Message);
        Assert.Equal("Expired", iso.Db.GetSelectedCell(old)!.StatusDisplay);

        var items = iso.Db.GetWorklistItems();
        Assert.Contains(items, i => i.Title == "Old Vel- cell" && i.KindLabel == "Expired selected cell" && i.TargetTab == "Panels");
        Assert.Contains(items, i => i.Title == "Soon Kp(b-)" && i.KindLabel == "Expiring selected cell");
        Assert.DoesNotContain(items, i => i.Title == "Fine Jk null");

        var (expired, expiring) = SelectedCellInventory.Expiry(iso.Db.GetSelectedCells(), DateTime.Today, 14);
        Assert.Equal("Old Vel- cell", Assert.Single(expired).CellLabel);
        Assert.Equal("Soon Kp(b-)", Assert.Single(expiring).CellLabel);
    }

    [Fact]
    public void ReadOnlyUser_CanReadTheInventory_ButNotChangeIt()
    {
        using var iso = new IsolatedDatabase();
        var id = iso.Db.AddSelectedCell(Vial("Jk null", "Jk(a-b-)"));
        iso.As("adm", () =>
        {
            iso.Db.SaveUser(new AppUser { Login = "adm", Initials = "AD", Role = UserRole.Administrator });
            iso.Db.SaveUser(new AppUser { Login = "view", Initials = "VW", Role = UserRole.ReadOnly });
        });
        iso.As("view", () =>
        {
            Assert.Single(iso.Db.GetSelectedCells());
            Assert.Throws<UnauthorizedAccessException>(() => iso.Db.AddSelectedCell(Vial("B", "K-")));
            Assert.Throws<UnauthorizedAccessException>(() => iso.Db.UseSelectedCellVials(id, 1));
            Assert.Throws<UnauthorizedAccessException>(() => iso.Db.SetSelectedCellStatus(id, SelectedCellVial.UsedUp));
            Assert.Throws<UnauthorizedAccessException>(() => iso.Db.UpdateSelectedCell(iso.Db.GetSelectedCell(id)!));
        });
        Assert.Equal(2, iso.Db.GetSelectedCell(id)!.VialCount);
    }

    [Fact]
    public void InStockCells_AreSuggestedForTheAnalysis_LikePanelCells()
    {
        using var iso = new IsolatedDatabase();
        // Anti-Jka is a candidate that the panel did not rule out: a Jk(a+b-) cell would help, a used-up one must not show.
        iso.Db.AddSpecimen("INV-1", "serum", null);
        var panelId = iso.Db.AddPanel("Inv panel", "L1", "V", 4, null, false);
        iso.Db.LinkSpecimenPanel("INV-1", panelId);
        var cells = iso.Db.GetPanelCells(panelId);
        foreach (var (cell, jka) in cells.Zip(new[] { "+", "+", "-", "-" }))
        {
            iso.Db.UpdatePanelCellAntigen(cell.Id, "Jka", jka);
            iso.Db.UpdatePanelCellAntigen(cell.Id, "Jkb", "+");
        }
        iso.Db.SaveReaction("INV-1", panelId, "1", "0", "0", "2+", "NT");
        iso.Db.SaveReaction("INV-1", panelId, "2", "0", "0", "2+", "NT");
        iso.Db.SaveReaction("INV-1", panelId, "3", "0", "0", "0", "2+");
        iso.Db.SaveReaction("INV-1", panelId, "4", "0", "0", "0", "2+");
        var result = iso.Analyzer.AnalyzeSpecimen("INV-1", updateDb: false);

        iso.Db.AddSelectedCell(Vial("Jk(a+b-) donor", "Jk(a+b-)"));
        iso.Db.AddSelectedCell(Vial("Jk(a+b-) used", "Jk(a+b-)", vials: 0));

        var panelSuggestions = SelectedCellRecommender.Recommend(result, Array.Empty<(int, string)>(),
            iso.Db.GetSelectedCells().Select(v => (v.ToPanel(), v.ToPanelCell())));
        var matches = SelectedCellInventory.InStockFor(result, iso.Db.GetSelectedCells());
        Assert.DoesNotContain(matches, m => m.Vial.CellLabel == "Jk(a+b-) used");
        Assert.All(matches, m => Assert.True(m.Vial.IsInStock));
        Assert.Equal(panelSuggestions.Count(r => r.PanelId == -iso.Db.GetSelectedCells().Single(v => v.IsInStock).Id), matches.Count);
    }

    [Fact]
    public void ViewModel_SearchesAndRecordsVialUse() => OnSta(() =>
    {
        using var iso = new IsolatedDatabase();
        iso.Db.AddSelectedCell(Vial("Jk null", "Jk(a-b-)", vials: 1));
        iso.Db.AddSelectedCell(Vial("K+k-", "K+ k-"));
        var statuses = new List<string>();
        var vm = new SelectedCellInventoryViewModel(iso.Db, iso.Session, statuses.Add);
        vm.Refresh();
        Assert.Equal(2, vm.Items.Count);
        Assert.StartsWith("Selected cell inventory: 2 in stock", vm.Header);

        vm.Query = "Jk(a-b-)";
        vm.Selected = Assert.Single(vm.Items);
        Assert.True(vm.UseVialCommand.CanExecute(null));
        Assert.True(vm.UseVials(1));
        Assert.Contains("last vial used", statuses.Last());
        vm.InStockOnly = true;
        Assert.Empty(vm.Items);

        vm.Query = "";
        vm.Selected = vm.Items.Single();
        Assert.False(vm.UseVials(5));
        Assert.Contains("2 vial(s) left", statuses.Last());
    });

    private static void OnSta(Action body)
    {
        Exception? error = null;
        var thread = new Thread(() => { try { body(); } catch (Exception ex) { error = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw new Xunit.Sdk.XunitException(error.ToString());
    }
}
