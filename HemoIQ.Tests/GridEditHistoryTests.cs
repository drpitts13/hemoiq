using System.Runtime.CompilerServices;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.ViewModels;

namespace HemoIQ.Tests;

/// <summary>#39: undo and redo for unsaved Reactions-grid edits.</summary>
[Collection("PersistentDatabase")]
public class GridEditHistoryTests
{
    private static GradeEdit E(string cell, string before, string after, string phase = "AHG") => new(cell, phase, before, after);

    [Fact]
    public void UndoAndRedo_ReturnTheEditsToApply()
    {
        var h = new GridEditHistory();
        h.Record(E("1", "NT", "2+"));
        h.Record(E("2", "NT", "0"));
        Assert.Equal(2, h.UndoCount);

        var undo = Assert.Single(h.Undo());
        Assert.Equal(E("2", "0", "NT"), undo);
        Assert.True(h.CanRedo);
        Assert.Equal(E("2", "NT", "0"), Assert.Single(h.Redo()));
        Assert.False(h.CanRedo);
    }

    [Fact]
    public void SameValue_IsNotAStep_AndANewEditClearsRedo()
    {
        var h = new GridEditHistory();
        h.Record(E("1", "2+", "2+"));
        Assert.False(h.CanUndo);
        h.Record(E("1", "NT", "1+"));
        h.Undo();
        h.Record(E("1", "NT", "3+"));
        Assert.False(h.CanRedo);
        Assert.Equal(1, h.UndoCount);
    }

    [Fact]
    public void Batch_IsOneStep_UndoneLastEditFirst()
    {
        var h = new GridEditHistory();
        using (h.BeginBatch())
        {
            h.Record(E("1", "NT", "0"));
            using (h.BeginBatch()) h.Record(E("2", "NT", "0"));
            h.Record(E("3", "NT", "1+"));
            Assert.False(h.CanUndo); // not until the batch closes
        }
        Assert.Equal(1, h.UndoCount);
        var undo = h.Undo();
        Assert.Equal(new[] { "3", "2", "1" }, undo.Select(e => e.CellNumber));
        Assert.All(undo, e => Assert.Equal("NT", e.After));
        Assert.Equal(3, h.Redo().Count);
    }

    [Fact]
    public void EmptyBatch_AddsNoStep()
    {
        var h = new GridEditHistory();
        using (h.BeginBatch()) { }
        Assert.False(h.CanUndo);
    }

    [Fact]
    public void SavePoint_IsReachedByUndoingEverything_AndForgottenOnReset()
    {
        var h = new GridEditHistory();
        Assert.True(h.IsAtSavePoint);
        h.Record(E("1", "NT", "2+"));
        Assert.False(h.IsAtSavePoint);
        h.Undo();
        Assert.True(h.IsAtSavePoint);
        h.Redo();
        Assert.False(h.IsAtSavePoint);
        h.Reset();
        Assert.True(h.IsAtSavePoint);
        Assert.False(h.CanUndo);
        Assert.False(h.CanRedo);
    }

    [Fact]
    public void History_KeepsAtMostMaxSteps_AndThenCannotReturnToTheSavePoint()
    {
        var h = new GridEditHistory();
        for (var i = 0; i <= GridEditHistory.MaxSteps; i++)
            h.Record(E(i.ToString(), "NT", "0"));
        Assert.Equal(GridEditHistory.MaxSteps, h.UndoCount);
        while (h.CanUndo) h.Undo();
        Assert.False(h.IsAtSavePoint);
    }

    [Fact]
    public void ChangedEvent_FiresForEveryStackChange()
    {
        var h = new GridEditHistory();
        var count = 0;
        h.Changed += (_, _) => count++;
        h.Record(E("1", "NT", "0"));
        h.Undo();
        h.Redo();
        h.Reset();
        Assert.Equal(4, count);
    }

    // ── On the Reactions view model ──

    private static MainViewModel DetachedMain() =>
        (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));

    private static void OnSta(Action body)
    {
        Exception? error = null;
        var thread = new Thread(() => { try { body(); } catch (Exception ex) { error = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw new Xunit.Sdk.XunitException(error.ToString());
    }

    private static ReactionsViewModel Seeded(IsolatedDatabase iso)
    {
        iso.Db.AddSpecimen("UNDO-1", "serum", null);
        var panel = iso.Db.AddPanel("Undo panel", "L1", "V", 3, null, false);
        iso.Db.LinkSpecimenPanel("UNDO-1", panel);
        iso.Db.SaveReaction("UNDO-1", panel, "1", "0", "0", "2+", "NT");
        var vm = new ReactionsViewModel(iso.Db, iso.Analyzer, DetachedMain());
        // Never the workstation's own recovery draft.
        vm.Drafts = new ReactionDraftStore(Path.Combine(Path.GetTempPath(), "hemoiq_undo_" + Guid.NewGuid().ToString("N")));
        return vm;
    }

    [Fact]
    public void GridEdit_UndoesAndRedoes_AndUndoingToTheStoredGradesLeavesNothingUnsaved() => OnSta(() =>
    {
        using var iso = new IsolatedDatabase();
        var vm = Seeded(iso);
        var row = vm.Rows.First(r => r.CellNumber == "1");
        Assert.False(vm.History.CanUndo);

        row.AHG = "4+";
        Assert.True(vm.HasUnsavedGrades);
        Assert.True(vm.UndoCommand.CanExecute(null));

        vm.Undo();
        Assert.Equal("2+", row.AHG);
        Assert.False(vm.HasUnsavedGrades);
        Assert.True(vm.RedoCommand.CanExecute(null));

        vm.Redo();
        Assert.Equal("4+", row.AHG);
        Assert.True(vm.HasUnsavedGrades);
        // Applying history is not itself a new step.
        Assert.Equal(1, vm.History.UndoCount);
        vm.Undo();
    });

    [Fact]
    public void ClearAll_IsOneUndoStep() => OnSta(() =>
    {
        using var iso = new IsolatedDatabase();
        var vm = Seeded(iso);
        vm.ClearAllGrades();
        Assert.All(vm.Rows, r => Assert.Equal("NT", r.AHG));
        Assert.Equal(1, vm.History.UndoCount);
        vm.Undo();
        Assert.Equal("2+", vm.Rows.First(r => r.CellNumber == "1").AHG);
        Assert.Equal("0", vm.Rows.First(r => r.CellNumber == "1").IS);
        Assert.False(vm.HasUnsavedGrades);
    });

    [Fact]
    public void Reloading_ClearsTheHistory() => OnSta(() =>
    {
        using var iso = new IsolatedDatabase();
        var vm = Seeded(iso);
        var row = vm.Rows.First(r => r.CellNumber == "2");
        row.AHG = "1+";
        vm.Undo(); // back to stored grades, so reloading needs no discard prompt
        Assert.True(vm.History.CanRedo);
        vm.LoadCommand.Execute(null);
        Assert.False(vm.History.CanUndo);
        Assert.False(vm.History.CanRedo);
    });
}
