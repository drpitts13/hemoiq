namespace HemoIQ.Tests.Infrastructure;

/// <summary>
/// A test that downloads from vendor websites. It needs the internet and depends on files the
/// vendors move or remove as lots turn over, so it runs only when HEMOIQ_LIVE_TESTS=1 and is
/// reported as skipped otherwise.
/// </summary>
public sealed class LiveVendorFactAttribute : FactAttribute
{
    public const string EnvironmentVariable = "HEMOIQ_LIVE_TESTS";

    public LiveVendorFactAttribute()
    {
        if (!Enabled)
            Skip = $"Downloads from vendor websites. Set {EnvironmentVariable}=1 to run.";
    }

    public static bool Enabled =>
        Environment.GetEnvironmentVariable(EnvironmentVariable) == "1";
}
