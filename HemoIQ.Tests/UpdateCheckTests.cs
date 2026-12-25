using System.Net.Http;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using HemoIQ.Services;
using HemoIQ.Services.Updates;

namespace HemoIQ.Tests;

/// <summary>
/// The opt-in update check against a signed release manifest (#12). The signing key pair is made
/// for each test run here; no key material is stored anywhere. No test touches the network.
/// </summary>
public class UpdateCheckTests
{
    private const string Url = "https://example.test/releases/latest/download/release-manifest.json";

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
        public List<HttpRequestMessage> Requests { get; } = new();
        public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var response = _respond(request);
            response.RequestMessage ??= request;
            return Task.FromResult(response);
        }
    }

    private static readonly ECDsa Key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private static string PublicKey => Convert.ToBase64String(Key.ExportSubjectPublicKeyInfo());

    private static byte[] Manifest(string version = "2.5.0") => Encoding.UTF8.GetBytes($$"""
        {
          "schema": "hemoiq-release-manifest",
          "schemaVersion": 1,
          "product": "HemoIQ",
          "version": "{{version}}",
          "tag": "v{{version}}",
          "date": "2026-12-24T09:00:00Z",
          "releaseNotesUrl": "https://example.test/releases/tag/v{{version}}",
          "installer": "HemoIQ-Setup-{{version}}.exe",
          "files": [
            { "name": "HemoIQ-Setup-{{version}}.exe", "size": 1234, "sha256": "ab12cd34ef56" }
          ]
        }
        """);

    private static byte[] Sign(byte[] data) =>
        Encoding.ASCII.GetBytes(Convert.ToBase64String(Key.SignData(data, HashAlgorithmName.SHA256)));

    private static FakeHandler Serve(byte[] manifest, byte[] signature) => new(req =>
        new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(req.RequestUri!.AbsolutePath.EndsWith(".sig", StringComparison.Ordinal) ? signature : manifest),
        });

    private static SettingsProvider Settings(bool atStartup = true, string? lastCheck = null)
    {
        var s = new SettingsProvider();
        s.Current.CheckForUpdatesAtStartup = atStartup;
        s.Current.UpdateManifestUrl = Url;
        s.Current.LastUpdateCheckUtc = lastCheck;
        return s;
    }

    private static UpdateCheckService Service(SettingsProvider settings, HttpMessageHandler handler, string? key = null,
        string current = "2.0.0", DateTimeOffset? now = null) =>
        new(settings, handler, key ?? PublicKey, () => now ?? new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero), current);

    [Fact]
    public async Task ValidSignature_NewerVersion_ShowsNoticeWithInstallerHash()
    {
        var m = Manifest();
        var handler = Serve(m, Sign(m));
        using var svc = Service(Settings(), handler);
        var result = await svc.CheckAsync();
        Assert.Equal(UpdateCheckOutcome.UpdateAvailable, result.Outcome);
        Assert.Contains("HemoIQ 2.5.0 is available", result.Message);
        Assert.Contains("ab12cd34ef56", result.Message);
        Assert.Contains("https://example.test/releases/tag/v2.5.0", result.Message);
        Assert.Contains("does not download or install", result.Message);

        // Only the manifest and its signature are requested, with a generic User-Agent and no query string.
        Assert.Equal(new[] { Url, Url + ".sig" }, handler.Requests.Select(r => r.RequestUri!.ToString()));
        Assert.All(handler.Requests, r =>
        {
            Assert.Equal(HttpMethod.Get, r.Method);
            Assert.Equal("", r.RequestUri!.Query);
            Assert.Equal("HemoIQ-UpdateCheck/1", r.Headers.UserAgent.ToString());
            Assert.Null(r.Content);
        });
    }

    [Fact]
    public async Task SameOrOlderVersion_IsUpToDate()
    {
        var m = Manifest("2.0.0");
        using var svc = Service(Settings(), Serve(m, Sign(m)));
        Assert.Equal(UpdateCheckOutcome.UpToDate, (await svc.CheckAsync()).Outcome);
    }

    [Fact]
    public async Task TamperedManifest_IsRejected()
    {
        var m = Manifest();
        var sig = Sign(m);
        var tampered = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(m).Replace("ab12cd34ef56", "deadbeef0000"));
        using var svc = Service(Settings(), Serve(tampered, sig));
        var result = await svc.CheckAsync();
        Assert.Equal(UpdateCheckOutcome.Failed, result.Outcome);
        Assert.Contains("signature is not valid", result.Message);
    }

    [Fact]
    public async Task SignatureFromAnotherKey_OrGarbage_IsRejected()
    {
        var m = Manifest();
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var foreign = Encoding.ASCII.GetBytes(Convert.ToBase64String(other.SignData(m, HashAlgorithmName.SHA256)));
        using (var svc = Service(Settings(), Serve(m, foreign)))
            Assert.Equal(UpdateCheckOutcome.Failed, (await svc.CheckAsync()).Outcome);
        Assert.False(UpdateCheckService.VerifySignature(m, Encoding.ASCII.GetBytes("not base64!"), PublicKey));
        Assert.False(UpdateCheckService.VerifySignature(m, Encoding.ASCII.GetBytes(Convert.ToBase64String(new byte[64])), PublicKey));
    }

    [Fact]
    public void DerEncodedSignature_IsAccepted()
    {
        var m = Manifest();
        var der = Key.SignData(m, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        Assert.True(UpdateCheckService.VerifySignature(m, Encoding.ASCII.GetBytes(Convert.ToBase64String(der) + "\n"), PublicKey));
    }

    [Fact]
    public async Task NoEmbeddedKey_NeverTrustsAManifest()
    {
        var m = Manifest();
        var handler = Serve(m, Sign(m));
        using var svc = Service(Settings(), handler, key: "");
        var result = await svc.CheckAsync();
        Assert.Equal(UpdateCheckOutcome.NotConfigured, result.Outcome);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Offline_FailsQuietly()
    {
        var handler = new FakeHandler(_ => throw new HttpRequestException("No such host is known."));
        using var svc = Service(Settings(), handler);
        var result = await svc.CheckAtStartupAsync();
        Assert.Equal(UpdateCheckOutcome.Failed, result.Outcome);
        Assert.Contains("No such host", result.Message);

        using var notFound = Service(Settings(), new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        Assert.Contains("HTTP 404", (await notFound.CheckAsync()).Message);

        using var timeout = Service(Settings(), new FakeHandler(_ => throw new TaskCanceledException()));
        Assert.Contains("did not answer in time", (await timeout.CheckAsync()).Message);
    }

    [Fact]
    public async Task OversizedOrInvalidManifest_IsRejected()
    {
        var big = new byte[UpdateCheckService.MaxManifestBytes + 10];
        using (var svc = Service(Settings(), Serve(big, Sign(big))))
            Assert.Contains("larger than expected", (await svc.CheckAsync()).Message);

        var notManifest = Encoding.UTF8.GetBytes("{\"schema\":\"something-else\"}");
        using (var svc = Service(Settings(), Serve(notManifest, Sign(notManifest))))
            Assert.Contains("not a HemoIQ release manifest", (await svc.CheckAsync()).Message);

        var notJson = Encoding.UTF8.GetBytes("<html>");
        using (var svc = Service(Settings(), Serve(notJson, Sign(notJson))))
            Assert.Contains("not valid JSON", (await svc.CheckAsync()).Message);

        var wrongProduct = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Manifest()).Replace("\"HemoIQ\"", "\"Other\""));
        using (var svc = Service(Settings(), Serve(wrongProduct, Sign(wrongProduct))))
            Assert.Contains("not HemoIQ", (await svc.CheckAsync()).Message);

        var badVersion = Manifest("banana");
        using (var svc = Service(Settings(), Serve(badVersion, Sign(badVersion))))
            Assert.Contains("not a version number", (await svc.CheckAsync()).Message);
    }

    [Fact]
    public async Task Disabled_OrAlreadyCheckedToday_DoesNothing()
    {
        var m = Manifest();
        var handler = Serve(m, Sign(m));
        using (var off = Service(Settings(atStartup: false), handler))
            Assert.Equal(UpdateCheckOutcome.Disabled, (await off.CheckAtStartupAsync()).Outcome);

        var recent = Settings(lastCheck: "2026-12-24T01:00:00.0000000Z");
        using (var today = Service(recent, handler))
            Assert.Equal(UpdateCheckOutcome.NotDue, (await today.CheckAtStartupAsync()).Outcome);
        Assert.Empty(handler.Requests);

        var due = Settings(lastCheck: "2026-12-22T01:00:00Z");
        using (var svc = Service(due, handler))
            Assert.Equal(UpdateCheckOutcome.UpdateAvailable, (await svc.CheckAtStartupAsync()).Outcome);
        Assert.StartsWith("2026-12-24T09:00:00", due.Current.LastUpdateCheckUtc);
    }

    [Fact]
    public async Task NonHttpsAddress_IsRefused()
    {
        var s = Settings();
        s.Current.UpdateManifestUrl = "http://example.test/release-manifest.json";
        using var svc = Service(s, Serve(Manifest(), Sign(Manifest())));
        Assert.Contains("not an https address", (await svc.CheckAsync()).Message);
        Assert.False(UpdateCheckService.IsAcceptableManifestUrl("https://x.test/m.json?id=1"));
        Assert.False(UpdateCheckService.IsAcceptableManifestUrl("https://user:pw@x.test/m.json"));
        Assert.True(UpdateCheckService.IsAcceptableManifestUrl(UpdateCheckService.DefaultManifestUrl));
    }

    /// <summary>
    /// A manifest written by build/Write-ReleaseManifest.ps1 and signed in PowerShell (the release
    /// workflow's tools) verifies and parses here. Only the throwaway test public key is kept.
    /// </summary>
    [Fact]
    public void ManifestFromTheReleaseScripts_VerifiesAndParses()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "TestData", "SignedManifest");
        var manifest = File.ReadAllBytes(Path.Combine(dir, "release-manifest.json"));
        var signature = File.ReadAllBytes(Path.Combine(dir, "release-manifest.json.sig"));
        var key = File.ReadAllText(Path.Combine(dir, "test-public-key.txt"));
        Assert.True(UpdateCheckService.VerifySignature(manifest, signature, key));
        var m = ReleaseManifest.Parse(manifest);
        Assert.Equal("9.9.9", m.Version);
        Assert.Equal("39a9971a976312384611cd72148998f216266bcedac9805a53622171799ac06c", m.InstallerFile!.Sha256);
        Assert.Equal(17, m.InstallerFile.Size);
        Assert.Equal(2, m.Files.Count);
        manifest[^3] ^= 1;
        Assert.False(UpdateCheckService.VerifySignature(manifest, signature, key));
    }

    [Fact]
    public void ShippedBuild_EmbedsNoPrivateKeyMaterial()
    {
        var root = Path.GetDirectoryName(HemoIQ.Tests.Infrastructure.DatabaseServiceSource.DataDirectory())!;
        root = Path.GetDirectoryName(root)!;
        var offenders = Directory.EnumerateFiles(Path.Combine(root, "HemoIQ"), "*.*", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "build")))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") &&
                        !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => f.EndsWith(".pem", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".pfx", StringComparison.OrdinalIgnoreCase) ||
                        (f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && File.ReadAllText(f).Contains("BEGIN " + "PRIVATE KEY")))
            .ToList();
        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData("2.1.0", "2.0.0", true)]
    [InlineData("2.0.1", "2.0.0", true)]
    [InlineData("2.0.0", "2.0.0", false)]
    [InlineData("2.0", "2.0.0", false)]
    [InlineData("v2.10.0", "2.9.9", true)]
    [InlineData("2.1.0-rc1", "2.0.0", true)]
    [InlineData("2.1.0-rc1", "2.1.0", false)]
    [InlineData("2.1.0", "2.1.0-rc1", true)]
    [InlineData("2.1.0-rc2", "2.1.0-rc1", true)]
    [InlineData("1.9.0", "2.0.0", false)]
    [InlineData("2.0.0+build.5", "2.0.0", false)]
    [InlineData("garbage", "2.0.0", false)]
    [InlineData("3", "2.0.0", false)]
    public void VersionComparison(string candidate, string current, bool newer) =>
        Assert.Equal(newer, ReleaseVersion.IsNewer(candidate, current));

    [Fact]
    public void Interval_IsOncePerDay()
    {
        var now = new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);
        Assert.True(UpdateCheckService.IsDue(null, now));
        Assert.True(UpdateCheckService.IsDue("not a date", now));
        Assert.False(UpdateCheckService.IsDue("2026-12-24T08:00:00Z", now));
        Assert.True(UpdateCheckService.IsDue("2026-12-23T08:59:00Z", now));
        Assert.True(UpdateCheckService.IsDue("2027-01-01T00:00:00Z", now)); // a clock set back
        Assert.Null(ReleaseVersion.TryParse("2.0.0")!.Prerelease);
        Assert.Equal(1, ReleaseVersion.TryParse("2.0.0")!.CompareTo(null));
    }
}
