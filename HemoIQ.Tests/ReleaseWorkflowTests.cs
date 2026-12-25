using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>The CI release pipeline (#10): the files exist and keep their safety properties.</summary>
public class ReleaseWorkflowTests
{
    private static string Root() => Path.GetDirectoryName(Path.GetDirectoryName(DatabaseServiceSource.DataDirectory())!)!;

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root() }.Concat(parts).ToArray()));

    [Fact]
    public void ReleaseWorkflow_BuildsFromTags_TestsSignsAndDrafts()
    {
        var yml = Read(".github", "workflows", "release.yml");
        Assert.Contains("tags: [\"v*\"]", yml);
        Assert.Contains("workflow_dispatch:", yml);
        Assert.Contains("--filter \"Category!=Network\"", yml);
        Assert.Contains("-p:Version=", yml);
        Assert.Contains("--draft", yml);
        Assert.Contains("choco install innosetup", yml);
        foreach (var secret in new[] { "SIGNING_CERT_PFX_BASE64", "SIGNING_CERT_PASSWORD", "MANIFEST_SIGNING_KEY" })
            Assert.Contains("secrets." + secret, yml);
        Assert.Contains("Write-ReleaseManifest.ps1", yml);
        Assert.Contains("Verify-Release.ps1", yml);
        // The certificate password reaches signtool through the environment, never on a logged command line.
        Assert.DoesNotContain("/p ${{", yml);
        Assert.DoesNotContain("echo ${{ secrets", yml);
    }

    [Fact]
    public void ReleaseScripts_AndInstallerVersioning_Exist()
    {
        Assert.Contains("PublicKeySpkiBase64", Read("build", "Write-ReleaseManifest.ps1"));
        Assert.Contains("Refusing to sign", Read("build", "Write-ReleaseManifest.ps1"));
        Assert.Contains("exit 1", Read("build", "Verify-Release.ps1"));
        Assert.Contains("SIGNING_CERT_PASSWORD", Read("build", "Sign-File.ps1"));
        var iss = Read("installer", "HemoIQ.iss");
        Assert.Contains("#ifndef MyAppVersion", iss);
        Assert.Contains("OutputBaseFilename=HemoIQ-Setup-{#MyAppVersion}", iss);
        Assert.Contains("DefaultDirName={autopf}", iss);
        Assert.Contains("PrivilegesRequired=admin", iss);
        Assert.Contains("RELEASING", Read("docs", "developer-conventions.md"));
        Assert.Contains("MANIFEST_SIGNING_KEY", Read("docs", "RELEASING.md"));
    }
}
