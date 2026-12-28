using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using HemoIQ.Data;
using HemoIQ.Services;
using HemoIQ.Validation.Study;
using Xunit.Abstractions;

namespace HemoIQ.UiTests;

/// <summary>
/// The bench workflow through the real user interface (#44): create a specimen, attach a panel, enter grades,
/// analyse, confirm the identification and record the supervisor review, then check what HemoIQ stored.
/// </summary>
[Trait("Category", "UiAutomation")]
public class InvestigationWorkflowUiTests
{
    private const string Accession = "UI-0001";
    private readonly ITestOutputHelper _output;

    public InvestigationWorkflowUiTests(ITestOutputHelper output) => _output = output;

    /// <summary>Cell numbers (in grid order) of the seeded panel that carry E, so an anti-E pattern can be graded.</summary>
    private static List<int> SeedPanel(DatabaseService db, out string panelName)
    {
        var panelId = StudyPanels.Create(db, StudyPanels.PanelA);
        panelName = db.GetAllPanels().Single(p => p.PanelId == panelId).Name;
        var cells = db.GetPanelCells(panelId).Where(c => c.CellNumber != "AC").ToList();
        return cells.Select((c, i) => (c, i))
            .Where(x => x.c.Antigens.TryGetValue("E", out var v) && v == "+")
            .Select(x => x.i)
            .ToList();
    }

    [UiFact]
    public void Investigation_CreateGradeAnalyseConfirmReview()
    {
        List<int> eRows = new();
        var panelName = "";
        using var s = HemoIQSession.Start(db => eRows = SeedPanel(db, out panelName));
        Assert.NotEmpty(eRows);

        // 1. Create the specimen.
        s.SelectTab("Specimens");
        s.Click(s.Main, "Add");
        var dialog = s.Dialog("Add Specimen");
        s.Type(s.TextBox(dialog, "Accession Number"), Accession);
        s.Click(dialog, "Save");
        Log(s.DismissMessageBoxes());

        // 2. Attach the panel.
        s.Click(s.Main, "Attach Panel");
        var select = s.Dialog("Select Panel");
        var list = s.Find(select, c => c.ByControlType(ControlType.List).And(c.ByName("Panels")), "panel list").AsListBox();
        Retry.WhileTrue(() => list.Items.Length == 0, TimeSpan.FromSeconds(10));
        list.Items[0].Select();
        s.Click(select, "Attach");
        Log(s.DismissMessageBoxes());

        // 3. Enter grades: all negative, then 3+ at AHG on the E-positive cells.
        s.Click(s.Main, "Enter Reactions");
        s.Click(s.Main, "Fill 0s");
        Log(s.DismissMessageBoxes());
        var grid = s.Find(s.Main, c => c.ByControlType(ControlType.DataGrid).And(c.ByName("Reactions")), "reactions grid").AsGrid();
        Retry.WhileTrue(() => grid.RowCount == 0, TimeSpan.FromSeconds(10));
        var ahg = HeaderIndex(grid, "AHG");
        foreach (var row in eRows)
        {
            var cell = grid.Rows[row].Cells[ahg];
            cell.Click();
            Keyboard.Type(VirtualKeyShort.KEY_3);
            Wait.UntilInputIsProcessed();
            s.PressKey(VirtualKeyShort.ESCAPE);
        }

        // 4. Save and analyse; the analysis runs in the background, so wait for it to be stored.
        s.Click(s.Main, "Save & Analyze");
        Log(s.DismissMessageBoxes(quietMs: 3000));
        WaitForAnalysis(s);
        using (var saved = new DatabaseService(s.DatabasePath, new SessionContext()))
        {
            var panelId = saved.GetSpecimenPanels(Accession).Single().PanelId;
            var reactions = saved.GetReactions(Accession, panelId).Where(r => r.CellNumber != "AC").ToList();
            var positive = reactions.Where(r => r.AHG == "3+").Count();
            Assert.Equal(eRows.Count, positive);
        }

        // 5. Look at the evidence, then confirm the identification (the technologist's call; nothing is confirmed automatically).
        s.SelectTab("Analysis");
        s.Click(s.Main, "Run Analysis");
        Log(s.DismissMessageBoxes(quietMs: 3000));
        s.SelectTab("Suspected Antibodies");
        var suspected = s.Find(s.Main, c => c.ByControlType(ControlType.DataGrid).And(c.ByName("Suspected antibodies")), "suspected antibodies").AsGrid();
        Retry.WhileTrue(() => suspected.RowCount == 0, TimeSpan.FromSeconds(10));
        Assert.Contains(suspected.Rows, r => r.Cells.Any(c => c.Name.Contains("anti-E", StringComparison.Ordinal) || c.Value?.Contains("anti-E", StringComparison.Ordinal) == true));
        s.Type(s.TextBox(s.Main, "Final ID"), "anti-E");
        s.Type(s.TextBox(s.Main, "Initials"), "UT");
        s.Click(s.Main, "Confirm ID");
        var confirmPrompts = s.DismissMessageBoxes(quietMs: 3000);
        Log(confirmPrompts);
        Assert.DoesNotContain(confirmPrompts, p => p.Contains("has not been analyzed", StringComparison.Ordinal));

        // 6. Supervisor review by someone else.
        s.SelectTab("Specimens");
        s.Click(s.Main, "Supervisor Review…");
        var review = s.Dialog("Reason required", seconds: 10);
        var initials = review.FindFirstDescendant(c => c.ByControlType(ControlType.Edit))?.AsTextBox()
                       ?? throw new InvalidOperationException("The review dialog has no text box.");
        s.Type(initials, "SV");
        s.Click(review, "OK");
        Log(s.DismissMessageBoxes());

        // What HemoIQ stored, read from the throwaway database while the app is still open.
        using var check = new DatabaseService(s.DatabasePath, new SessionContext());
        var specimen = check.GetSpecimen(Accession) ?? throw new InvalidOperationException("The specimen was not saved.");
        Assert.Contains(check.GetSpecimenPanels(Accession), p => p.Name == panelName);
        Assert.Equal("anti-E", specimen.FinalAntibodies);
        Assert.Equal("UT", specimen.IdentifiedBy);
        Assert.Equal("SV", specimen.ReviewedBy);
        Assert.NotNull(specimen.LastAnalyzedAt);
    }

    private static void WaitForAnalysis(HemoIQSession s)
    {
        var done = Retry.WhileFalse(() =>
        {
            using var db = new DatabaseService(s.DatabasePath, new SessionContext());
            return db.GetSpecimen(Accession)?.LastAnalyzedAt != null;
        }, TimeSpan.FromSeconds(60), TimeSpan.FromMilliseconds(500)).Result;
        Assert.True(done, "The analysis was not stored within 60 s.");
    }

    private static int HeaderIndex(Grid grid, string header)
    {
        var headers = grid.Header?.Columns ?? throw new InvalidOperationException("The reactions grid has no header.");
        for (var i = 0; i < headers.Length; i++)
            if (headers[i].Name == header) return i;
        throw new InvalidOperationException($"No '{header}' column: {string.Join(", ", headers.Select(h => h.Name))}");
    }

    private void Log(IEnumerable<string> answered)
    {
        foreach (var a in answered) _output.WriteLine("Answered: " + a);
    }
}
