using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using HemoIQ.Models;
using HemoIQ.Views.Dialogs;

namespace HemoIQ.Tests;

/// <summary>
/// A panel, patient or rule that another workstation is editing opens in its usual dialog for
/// viewing only: nothing can be changed or saved, Help still works, and a notice names the holder.
/// </summary>
[Collection("PersistentDatabase")]
public class ReadOnlyDialogTests
{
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

    private static IEnumerable<DependencyObject> All(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var d in All(child)) yield return d;
        }
    }

    private static void AssertReadOnly(Window dialog, string notice)
    {
        ReadOnlyDialog.Apply(dialog, notice);
        var elements = All(dialog).ToList();

        Assert.EndsWith("(read-only)", dialog.Title);
        Assert.Contains(elements.OfType<TextBlock>(), t => t.Text == notice);

        var boxes = elements.OfType<TextBox>().ToList();
        Assert.NotEmpty(boxes);
        Assert.All(boxes, b => Assert.True(b.IsReadOnly));
        Assert.All(elements.OfType<ToggleButton>(), c => Assert.False(c.IsEnabled));
        Assert.All(elements.OfType<ComboBox>(), c => Assert.False(c.IsEnabled));

        var buttons = elements.OfType<Button>().ToList();
        Assert.All(buttons.Where(b => b.IsDefault), b => Assert.Equal(Visibility.Collapsed, b.Visibility));
        Assert.Contains(buttons, b => b.IsCancel && (string)b.Content == "Close");
        Assert.Contains(buttons, b => (string)b.Content == "Help" && b.IsEnabled);
        Assert.DoesNotContain(buttons, b => b.Visibility == Visibility.Visible && b.IsEnabled
                                            && !b.IsCancel && (string)b.Content != "Help");
    }

    [Fact]
    public void PatientDialog_ShownReadOnly()
    {
        OnSta(() => AssertReadOnly(
            new PatientDialog("MRN-R1", new Patient { Mrn = "MRN-R1", Name = "Doe, Jane" }),
            "Read-only: Patient MRN-R1 is open for editing by tech.a on BENCH-1 since 10:00."));
    }

    [Fact]
    public void RuleDialog_ShownReadOnly()
    {
        OnSta(() => AssertReadOnly(
            new RuleDialog(new Rule { RuleId = 1, Name = "Rule", Antibody = "anti-K", MinRuleoutCount = 1 }),
            "Read-only: Rule 'Rule' is open for editing by sup.a on BENCH-1 since 10:00."));
    }

    [Fact]
    public void PanelDialog_ShownReadOnly()
    {
        OnSta(() => AssertReadOnly(
            new PanelDialog(new HemoIQ.Models.Panel { PanelId = 1, Name = "Panel", LotNumber = "L1", NumCells = 11, StartCell = 1 }),
            "Read-only: Panel #1 (Panel, lot L1) is open for editing by tech.a on BENCH-1 since 10:00."));
    }
}
