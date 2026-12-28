using HemoIQ.Localization;

namespace HemoIQ.Tests.Infrastructure;

/// <summary>
/// Switches the application's UI language (<see cref="LocalizedStrings.Instance"/>) for one test and
/// restores it afterwards (round 2 #35). Use it only in a collection that does not run in parallel
/// (<see cref="PersistentDatabaseCollection"/>), because every open view reads the same instance.
/// </summary>
public sealed class UiLanguageScope : IDisposable
{
    /// <summary>The languages layout and accessibility tests run under: English, Spanish and pseudo-localization.</summary>
    public static TheoryData<string> All => new() { UiLanguages.Default, UiLanguages.Spanish, UiLanguages.Pseudo };

    private readonly string _previous;

    public UiLanguageScope(string language)
    {
        _previous = LocalizedStrings.Instance.Language;
        LocalizedStrings.Instance.SetLanguage(language);
    }

    public void Dispose() => LocalizedStrings.Instance.SetLanguage(_previous);
}
