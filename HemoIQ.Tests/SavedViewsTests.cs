using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>Saved investigation searches and Worklist views, per login (#42).</summary>
public class SavedViewsTests
{
    private static string NewPath() => Path.Combine(TestDataRoot.Path, $"saved_{Guid.NewGuid():N}.json");

    [Fact]
    public void Searches_AreKeptPerLogin_AndReplacedByName()
    {
        var path = NewPath();
        SavedViews.SaveSearch("jdoe", new SavedSearch("Anti-K cases", "anti-K"), path);
        SavedViews.SaveSearch("JDOE", new SavedSearch("anti-k CASES", "anti-K jka", LastDays: 30), path); // same login and name, ignoring case
        SavedViews.SaveSearch("asmith", new SavedSearch("Mine", "AS"), path);

        var mine = Assert.Single(SavedViews.Searches("jdoe", path));
        Assert.Equal("anti-K jka", mine.Query);
        Assert.Equal(30, mine.LastDays);
        Assert.Equal("Mine", Assert.Single(SavedViews.Searches("asmith", path)).Name);
        Assert.Empty(SavedViews.Searches("nobody", path));

        Assert.True(SavedViews.DeleteSearch("jdoe", "ANTI-K cases", path));
        Assert.Empty(SavedViews.Searches("jdoe", path));
        Assert.False(SavedViews.DeleteSearch("jdoe", "ANTI-K cases", path));
    }

    [Fact]
    public void RollingWindow_MovesWithToday_FixedDatesDoNot()
    {
        var today = new DateTime(2026, 12, 24);
        Assert.Equal((today.AddDays(-30), today), new SavedSearch("r", "", LastDays: 30).DateRange(today));
        Assert.Equal((new DateTime(2026, 1, 1), (DateTime?)null),
            new SavedSearch("f", "", null, "2026-01-01", null).DateRange(today));
        Assert.Equal(((DateTime?)null, (DateTime?)null), new SavedSearch("bad", "", null, "01/01/2026").DateRange(today));
    }

    [Fact]
    public void Names_AreRequired_AndLimited()
    {
        var path = NewPath();
        Assert.Throws<ArgumentException>(() => SavedViews.SaveSearch("u", new SavedSearch("  ", "q"), path));
        Assert.Throws<ArgumentException>(() => SavedViews.SaveSearch("u", new SavedSearch(new string('n', 61), "q"), path));
        Assert.Throws<ArgumentException>(() => SavedViews.SaveSearch("u", new SavedSearch("n", "q", LastDays: 0), path));
    }

    [Fact]
    public void WorklistViews_KeepOnlyKnownCategories_AndNeedOne()
    {
        var path = NewPath();
        SavedViews.SaveWorklistView("u", new SavedWorklistView("Morning", new[] { "Expired", "Bogus", "Expiring", "Expired" }, " K "), path);
        var v = Assert.Single(SavedViews.WorklistViews("u", path));
        Assert.Equal(new[] { "Expired", "Expiring" }, v.Categories);
        Assert.Equal("K", v.Filter);
        Assert.Throws<ArgumentException>(() =>
            SavedViews.SaveWorklistView("u", new SavedWorklistView("Empty", new[] { "Bogus" }), path));
    }

    [Fact]
    public void UnreadableFile_MeansNoSavedViews_AndIsReplacedOnSave()
    {
        var path = NewPath();
        File.WriteAllText(path, "{ not json");
        Assert.Empty(SavedViews.Searches("u", path));
        SavedViews.SaveSearch("u", new SavedSearch("ok", "q"), path);
        Assert.Single(SavedViews.Searches("u", path));
    }
}
