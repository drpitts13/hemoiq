using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.ViewModels;
using HemoIQ.Views;

namespace HemoIQ.Tests;

/// <summary>Keyboard grading mode on the Reactions grid (round 2 #40).</summary>
[Collection("PersistentDatabase")]
public class KeyboardGradingTests
{
    private static List<GradeTokenStep> Type(GradeTokenEntry entry, string text) => text.Select(entry.Feed).ToList();

    private static IEnumerable<string> Grades(IEnumerable<GradeTokenStep> steps) =>
        steps.Where(s => s.Outcome == GradeTokenOutcome.Grade).Select(s => s.Grade!);

    [Fact]
    public void Tokens_RecordAGradeAsSoonAsItIsUnambiguous_AndIgnoreTheOptionalRest()
    {
        var entry = new GradeTokenEntry(GradeScale.Default);
        Assert.Equal(new[] { "1+", "0", "w+", "4+", "NT", "H", "MF", "3+", "w+", "2+" },
            Grades(Type(entry, "1+0w+4+NTHMF3w2+")));
        // Upper or lower case; the optional rest is ignored only right after its grade.
        Assert.Equal(new[] { "NT", "NT" }, Grades(Type(entry, "ntN")));
        entry.Reset();
        Assert.Equal(GradeTokenOutcome.Rejected, entry.Feed('+').Outcome); // "+" alone is no grade
        Assert.Equal(GradeTokenOutcome.Rejected, entry.Feed('x').Outcome);
        Assert.Equal(GradeTokenOutcome.Rejected, entry.Feed('5').Outcome);
    }

    [Fact]
    public void Tokens_FollowTheLabScale_AndWaitOnSynonymsThatShareFirstLetters()
    {
        Assert.True(GradeScale.TryCreate("0, 1+, 2+, 3+, 4+, NT", "neg = 0; pos = 2+", null, out var scale, out var problems), string.Join(" ", problems));
        var entry = new GradeTokenEntry(scale);
        Assert.Equal(GradeTokenOutcome.Rejected, entry.Feed('w').Outcome); // w+ is off this scale
        Assert.Equal(GradeTokenOutcome.Rejected, entry.Feed('M').Outcome);

        // "n" could be NT or the start of "neg".
        Assert.Equal(GradeTokenOutcome.Pending, entry.Feed('n').Outcome);
        Assert.Equal("n", entry.Pending);
        var e = entry.Feed('e');
        Assert.Equal(new GradeTokenStep(GradeTokenOutcome.Grade, "0"), e);
        Assert.Equal(GradeTokenOutcome.Swallowed, entry.Feed('g').Outcome);
        Assert.Equal(new GradeTokenStep(GradeTokenOutcome.Grade, "2+"), entry.Feed('p'));
        Assert.Equal(new[] { GradeTokenOutcome.Swallowed, GradeTokenOutcome.Swallowed }, Type(entry, "os").Select(s => s.Outcome));

        // Enter finishes a whole word; Backspace takes back an unfinished letter.
        entry.Feed('N');
        Assert.Equal("NT", entry.Finish());
        Assert.Null(entry.Finish());
        entry.Feed('n');
        Assert.True(entry.Backspace());
        Assert.Equal("", entry.Pending);
        Assert.False(entry.Backspace());
        // An unfinished spelling that goes nowhere starts again from the new character.
        entry.Feed('n');
        Assert.Equal(new GradeTokenStep(GradeTokenOutcome.Grade, "3+"), entry.Feed('3'));
    }

    [Fact]
    public void Cursor_RunsAcrossThePhasesThenDownTheRows()
    {
        var phases = new[] { "IS", "C37", "AHG", "CC" };
        Assert.Equal((0, "C37"), GradeTokenEntry.Next(0, "IS", phases, 3));
        Assert.Equal((1, "IS"), GradeTokenEntry.Next(0, "CC", phases, 3));
        Assert.Null(GradeTokenEntry.Next(2, "CC", phases, 3));
        Assert.Equal((0, "CC"), GradeTokenEntry.Previous(1, "IS", phases));
        Assert.Equal((1, "IS"), GradeTokenEntry.Previous(1, "C37", phases));
        Assert.Null(GradeTokenEntry.Previous(0, "IS", phases));
        Assert.Null(GradeTokenEntry.Next(0, "Nope", phases, 3));
    }

    // ── On the grid ─────────────────────────────────────────────────────────

    private static void OnSta(Action body)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw new Xunit.Sdk.XunitException(error.ToString());
    }

    private static void Flush() =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void TypeText(UIElement target, string text)
    {
        foreach (var ch in text)
        {
            var args = new TextCompositionEventArgs(Keyboard.PrimaryDevice,
                new TextComposition(InputManager.Current, target, ch.ToString()))
            { RoutedEvent = UIElement.PreviewTextInputEvent };
            target.RaiseEvent(args);
            Assert.True(args.Handled, $"'{ch}' was not taken as a grade");
        }
    }

    private static void Press(System.Windows.Media.Visual target, Key key)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key)
        { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        ((UIElement)target).RaiseEvent(args);
    }

    [Fact]
    public void TypingOnTheGrid_GradesAndAdvances_BackspaceGoesBack_AndCtrlZUndoes() => OnSta(() =>
    {
        using var iso = new IsolatedDatabase();
        iso.Db.AddSpecimen("KBD-1", "serum", null);
        var panelId = iso.Db.AddPanel("Kbd panel", "K1", "V", 3, null, false);
        iso.Db.LinkSpecimenPanel("KBD-1", panelId);
        var vm = new ReactionsViewModel(iso.Db, iso.Analyzer,
            (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel)));
        Assert.Equal(3, vm.Rows.Count);

        var view = new ReactionsView { DataContext = vm };
        var window = new Window
        {
            Content = view, Width = 1300, Height = 900,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000,
            ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None,
        };
        try
        {
            window.Show();
            Flush();
            var grid = (DataGrid)view.FindName("ReactionsGrid");
            var toggle = (CheckBox)view.FindName("KeyboardGradingToggle");
            Assert.False(string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(toggle)));
            toggle.IsChecked = true;
            Assert.True(vm.KeyboardGrading);

            var isColumn = grid.Columns.First(c => view.PhaseOf(c) == "IS");
            var blank = vm.Rows[1].GetGrade("IS");
            grid.CurrentCell = new DataGridCellInfo(vm.Rows[0], isColumn);
            Flush();

            // Cell 1: IS 0, 37 °C w+, AHG 2+, CC NT; then cell 2 IS 1+.
            TypeText(grid, "0w+2+NT1+");
            var r1 = vm.Rows[0];
            Assert.Equal(new[] { "0", "w+", "2+", "NT" }, new[] { r1.GetGrade("IS"), r1.GetGrade("C37"), r1.GetGrade("AHG"), r1.GetGrade("CC") });
            Assert.Equal("1+", vm.Rows[1].GetGrade("IS"));
            Assert.Same(vm.Rows[1], grid.CurrentItem);

            // Backspace twice: back to cell 1's CC; the grade is kept until retyped.
            Press(grid, Key.Back);
            Press(grid, Key.Back);
            Assert.Same(vm.Rows[0], grid.CurrentItem);
            TypeText(grid, "4");
            Assert.Equal("4+", r1.GetGrade("CC"));

            // One undo step per typed grade.
            vm.Undo();
            Assert.Equal("NT", r1.GetGrade("CC"));
            vm.Undo();
            Assert.Equal(blank, vm.Rows[1].GetGrade("IS"));
            vm.Redo();
            Assert.Equal("1+", vm.Rows[1].GetGrade("IS"));

            // Off: typed characters are left to the grid as before.
            toggle.IsChecked = false;
            var args = new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, grid, "3"))
            { RoutedEvent = UIElement.PreviewTextInputEvent };
            grid.RaiseEvent(args);
            Assert.False(args.Handled);
        }
        finally
        {
            window.Close();
        }
    });
}
