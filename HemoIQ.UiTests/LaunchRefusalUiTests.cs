using System.Diagnostics;

namespace HemoIQ.UiTests;

/// <summary>
/// The ui-test option refuses to run without a throwaway database (#44), before any window opens. The other
/// refusals (a path inside the user's data folder, a drive root, two modes) are unit-tested in-process in
/// HemoIQ.Tests (LaunchOptions tests), so no test here ever names the real data folder.
/// </summary>
[Trait("Category", "UiAutomation")]
public class LaunchRefusalUiTests
{
    [UiFact]
    public void UiTestWithoutADatabasePath_ExitsWithCode2()
    {
        var psi = new ProcessStartInfo(HemoIQSession.FindExe()) { UseShellExecute = false, RedirectStandardError = true };
        psi.ArgumentList.Add("--ui-test");
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("HemoIQ did not start.");
        if (!p.WaitForExit(30_000))
        {
            p.Kill();
            throw new InvalidOperationException("HemoIQ did not refuse the command line within 30 s.");
        }
        Assert.Equal(2, p.ExitCode);
    }
}
