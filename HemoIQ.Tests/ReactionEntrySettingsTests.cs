using System.Windows.Input;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.Views;

namespace HemoIQ.Tests;

/// <summary>
/// #29: the lab's reaction grade scale, grade synonyms and method names. They change entry and labels only;
/// grades are still stored as the built-in values the analysis reads.
/// </summary>
[Collection("PersistentDatabase")]
public class ReactionEntrySettingsTests
{
    [Fact]
    public void DefaultScale_OffersEveryBuiltInGrade_InTheUsualOrder()
    {
        Assert.True(GradeScale.TryCreate("", "", null, out var scale, out var problems), string.Join(" ", problems));
        Assert.Equal(ReactionGrade.All, scale.Grades);
        Assert.Equal("NT", scale.Parse(""));
        Assert.Equal("w+", scale.Parse("W"));
        Assert.Null(scale.Parse("strong"));
    }

    [Fact]
    public void Scale_KeepsTheLabsOrder_AndRefusesGradesLeftOff()
    {
        Assert.True(GradeScale.TryCreate("0, 1+, 2+, 3+, 4+, w+, NT", null, null, out var scale, out var problems), string.Join(" ", problems));
        Assert.Equal(new[] { "0", "1+", "2+", "3+", "4+", "w+", "NT" }, scale.Grades);
        Assert.Null(scale.Parse("MF"));
        Assert.Null(scale.Parse("H"));
        Assert.Equal("1+", scale.Parse("1"));
        Assert.False(scale.Allows("MF"));
    }

    [Fact]
    public void Synonyms_MapToBuiltInGrades_IgnoringCase()
    {
        Assert.True(GradeScale.TryCreate(null, "neg = 0; +/- = w+\nmf+ = MF", null, out var scale, out var problems), string.Join(" ", problems));
        Assert.Equal("0", scale.Parse("NEG"));
        Assert.Equal("w+", scale.Parse("+/-"));
        Assert.Equal("MF", scale.Parse("mf+"));
        Assert.Contains("neg = 0", scale.Describe());
        Assert.Equal("neg = 0; +/- = w+; mf+ = MF", GradeScale.FormatSynonyms(scale.Synonyms));
    }

    [Theory]
    [InlineData("0, 1+, 2+", null, "must keep NT")]
    [InlineData("1+, 2+, NT", null, "must keep 0")]
    [InlineData("0, 1+, 1+, NT", null, "listed twice")]
    [InlineData("0, 5+, NT", null, "not a built-in grade")]
    [InlineData(null, "pos = 9+", "not a built-in grade")]
    [InlineData("0, 1+, NT", "weak = w+", "not on the scale")]
    [InlineData(null, "W = 1+", "already means w+")]
    [InlineData(null, "N = 0", "Reactions-grid key for NT")]
    [InlineData(null, "pos = 1+; POS = 2+", "mapped to both")]
    [InlineData(null, "pos", "not in the form")]
    [InlineData(null, "averyveryverylongword = 1+", "longer than 16")]
    public void Scale_RefusesConflictsAndBadEntries(string? grades, string? synonyms, string expected)
    {
        Assert.False(GradeScale.TryCreate(grades, synonyms, null, out var scale, out var problems));
        Assert.Contains(problems, p => p.Contains(expected, StringComparison.Ordinal));
        Assert.Same(GradeScale.Default, scale);
    }

    [Fact]
    public void Scale_CannotDropAGradeUsedInSavedReactions()
    {
        Assert.False(GradeScale.TryCreate("0, 1+, 2+, 3+, 4+, NT", null, new[] { "MF", "2+" }, out _, out var problems));
        Assert.Equal("MF is used in saved reactions and cannot be removed from the scale.", Assert.Single(problems));
        Assert.True(GradeScale.TryCreate("0, 1+, 2+, 3+, 4+, MF, NT", null, new[] { "MF", "2+" }, out _, out _));
    }

    [Fact]
    public void FromSettings_FallsBackToTheValidEntries_WhenTheSettingsAreBroken()
    {
        var settings = new LabSettings { ReactionGradeScale = "0, 1+, NT", ReactionGradeSynonyms = "neg = 0; bad = 4+" };
        var scale = GradeScale.FromSettings(settings);
        Assert.Equal(new[] { "0", "1+", "NT" }, scale.Grades);
        Assert.Equal("0", scale.Parse("neg"));
        Assert.Null(scale.Parse("bad"));
    }

    [Fact]
    public void Paste_UsesTheScale_ForSynonymsAndRefusedGrades()
    {
        Assert.True(GradeScale.TryCreate("0, 1+, 2+, 3+, 4+, w+, NT", "neg = 0", null, out var scale, out _));
        Assert.Equal("0", GradePaste.Strict("neg", scale));
        Assert.Null(GradePaste.Strict("MF", scale));
        Assert.Equal("MF", GradePaste.Strict("MF", null));
    }

    [Fact]
    public void GridKeys_FollowTheScale()
    {
        Assert.True(GradeScale.TryCreate("0, 1+, 2+, 3+, 4+, w+, NT", "P = 2+; 5 = 4+", null, out var scale, out _));
        Assert.Equal("2+", ReactionsView.GradeForKey(Key.D2, scale));
        Assert.Null(ReactionsView.GradeForKey(Key.M, scale)); // MF is off this scale
        Assert.Equal("NT", ReactionsView.GradeForKey(Key.N, scale));
        Assert.Equal("2+", ReactionsView.GradeForKey(Key.P, scale));
        Assert.Equal("4+", ReactionsView.GradeForKey(Key.D5, scale));
        Assert.Null(ReactionsView.GradeForKey(Key.Q, scale));
        Assert.Equal("MF", ReactionsView.GradeForKey(Key.M, GradeScale.Default));
    }

    [Fact]
    public void MethodNames_LabelBuiltInPhasesAndTreatments()
    {
        Assert.True(MethodNames.TryCreate("LISS-IAT = AHG; Enzyme panel = Ficin\nWarm = Prewarm", out var names, out var problems), string.Join(" ", problems));
        Assert.Equal("LISS-IAT", names.Label("AHG"));
        Assert.Equal("LISS-IAT (AHG)", names.LabelWithKey("AHG"));
        Assert.Equal("37°C", names.Label("C37"));
        Assert.Equal("MyPhase", names.Label("MyPhase"));
        Assert.Equal("Enzyme panel", names.Label(nameof(CellTreatment.Ficin)));
        Assert.Equal("Warm", names.Label(nameof(SerumTreatment.Prewarmed)));
        Assert.Equal("AHG", names.KeyFor("liss-iat"));
        Assert.Equal("C37", names.KeyFor("37°C"));
        Assert.Equal("LISS-IAT = AHG; Enzyme panel = Ficin; Warm = Prewarmed", MethodNames.Format(names.ByKey));
    }

    [Theory]
    [InlineData("AHG = IS", "already means AHG")]
    [InlineData("Tube = IS; Tube = AHG", "given to both")]
    [InlineData("A = AHG; B = IAT", "has two names")]
    [InlineData("Spin = Vortex", "not a built-in phase or treatment")]
    [InlineData("37 = AHG", "already means 37°C")]
    public void MethodNames_RefuseConflictingMappings(string text, string expected)
    {
        Assert.False(MethodNames.TryCreate(text, out var names, out var problems));
        Assert.Contains(problems, p => p.Contains(expected, StringComparison.Ordinal));
        Assert.Same(MethodNames.None, names);
    }

    [Fact]
    public void Preferences_ExportAndImport_TheGradeScaleSynonymsAndMethodNames()
    {
        var source = new LabSettings
        {
            ReactionGradeScale = "0, 1+, 2+, 3+, 4+, w+, NT",
            ReactionGradeSynonyms = "neg = 0",
            MethodNames = "LISS-IAT = AHG",
        };
        var json = PreferenceTransfer.Export(source, new DateTime(2026, 12, 1));
        var preview = PreferenceTransfer.Preview(json, new LabSettings());
        Assert.Contains(preview.Changes, c => c.Name == "reactionGradeScale" && c.After == source.ReactionGradeScale);
        Assert.Contains(preview.Changes, c => c.Name == "reactionGradeSynonyms" && c.After == "neg = 0");
        Assert.Contains(preview.Changes, c => c.Name == "methodNames" && c.After == "LISS-IAT = AHG");
        Assert.Empty(preview.Refused);
    }

    [Fact]
    public void PreferencesImport_RefusesAScaleThatDropsAGradeInUse_AndABadMapping()
    {
        var json = PreferenceTransfer.Export(new LabSettings
        {
            ReactionGradeScale = "0, 1+, 2+, 3+, 4+, NT",
            MethodNames = "AHG = IS",
        }, new DateTime(2026, 12, 1));
        var preview = PreferenceTransfer.Preview(json, new LabSettings());
        Assert.Contains(preview.Refused, r => r.StartsWith("methodNames", StringComparison.Ordinal));
        Assert.Contains(preview.Changes, c => c.Name == "reactionGradeScale");

        PreferenceTransfer.CheckGradesInUse(preview, new LabSettings(), new[] { "MF" });
        Assert.DoesNotContain(preview.Changes, c => c.Name == "reactionGradeScale");
        Assert.Contains(preview.Refused, r => r.Contains("MF is used in saved reactions", StringComparison.Ordinal));
    }

    [Fact]
    public void GradesInUse_AreReadFromEverySavedPhase()
    {
        using var iso = new IsolatedDatabase();
        iso.Db.AddSpecimen("GIU-1", "serum", null);
        var panel = iso.Db.AddPanel("GIU", "L", "V", 3, null, false);
        iso.Db.LinkSpecimenPanel("GIU-1", panel);
        iso.Db.SaveReaction("GIU-1", panel, "1", "0", "MF", "2+", "NT");
        iso.Db.SaveReaction("GIU-1", panel, "2", "w+", "0", "0", "2+");
        var inUse = iso.Db.GetGradesInUse();
        Assert.Superset(new HashSet<string> { "0", "MF", "2+", "w+" }, inUse);
        Assert.DoesNotContain("H", inUse);
    }
}
