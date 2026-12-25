using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace HemoIQ.Services.Updates
{
    /// <summary>One file listed in release-manifest.json.</summary>
    public sealed class ReleaseFile
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("size")] public long Size { get; set; }
        [JsonPropertyName("sha256")] public string Sha256 { get; set; } = "";
    }

    /// <summary>release-manifest.json, written and signed by .github/workflows/release.yml.</summary>
    public sealed class ReleaseManifest
    {
        public const string SchemaName = "hemoiq-release-manifest";

        [JsonPropertyName("schema")] public string Schema { get; set; } = "";
        [JsonPropertyName("schemaVersion")] public int SchemaVersion { get; set; }
        [JsonPropertyName("product")] public string Product { get; set; } = "";
        [JsonPropertyName("version")] public string Version { get; set; } = "";
        [JsonPropertyName("tag")] public string? Tag { get; set; }
        [JsonPropertyName("date")] public string? Date { get; set; }
        [JsonPropertyName("commit")] public string? Commit { get; set; }
        [JsonPropertyName("releaseNotesUrl")] public string? ReleaseNotesUrl { get; set; }
        [JsonPropertyName("installer")] public string? Installer { get; set; }
        [JsonPropertyName("files")] public List<ReleaseFile> Files { get; set; } = new();

        public ReleaseFile? InstallerFile =>
            Files.FirstOrDefault(f => string.Equals(f.Name, Installer, StringComparison.OrdinalIgnoreCase));

        public static ReleaseManifest Parse(byte[] json)
        {
            ReleaseManifest? m;
            try { m = JsonSerializer.Deserialize<ReleaseManifest>(json); }
            catch (JsonException ex) { throw new InvalidDataException("The release manifest is not valid JSON: " + ex.Message, ex); }
            if (m == null || m.Schema != SchemaName)
                throw new InvalidDataException($"The file is not a HemoIQ release manifest (expected schema \"{SchemaName}\").");
            if (!string.Equals(m.Product, SoftwareIdentity.ProductName, StringComparison.Ordinal))
                throw new InvalidDataException($"The release manifest is for \"{m.Product}\", not HemoIQ.");
            if (ReleaseVersion.TryParse(m.Version) == null)
                throw new InvalidDataException($"The release manifest version \"{m.Version}\" is not a version number.");
            return m;
        }
    }

    /// <summary>A release version: major.minor.patch[.build] with an optional "-prerelease" suffix (lower than the release).</summary>
    public sealed record ReleaseVersion(Version Number, string? Prerelease) : IComparable<ReleaseVersion>
    {
        public static ReleaseVersion? TryParse(string? text)
        {
            var t = (text ?? "").Trim().TrimStart('v', 'V');
            var plus = t.IndexOf('+');
            if (plus >= 0) t = t[..plus];
            var dash = t.IndexOf('-');
            var core = dash >= 0 ? t[..dash] : t;
            var pre = dash >= 0 ? t[(dash + 1)..] : null;
            if (!core.Contains('.')) return null;
            if (!System.Version.TryParse(core, out var v)) return null;
            // 2.1 and 2.1.0 are the same release.
            v = new Version(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
            return new ReleaseVersion(v, string.IsNullOrWhiteSpace(pre) ? null : pre);
        }

        public int CompareTo(ReleaseVersion? other)
        {
            if (other is null) return 1;
            var c = Number.CompareTo(other.Number);
            if (c != 0) return c;
            if (Prerelease == null) return other.Prerelease == null ? 0 : 1;
            if (other.Prerelease == null) return -1;
            return string.CompareOrdinal(Prerelease, other.Prerelease);
        }

        public static bool IsNewer(string candidate, string current) =>
            TryParse(candidate) is { } a && TryParse(current) is { } b && a.CompareTo(b) > 0;
    }

    public enum UpdateCheckOutcome { Disabled, NotDue, NotConfigured, UpToDate, UpdateAvailable, Failed }

    public sealed record UpdateCheckResult(UpdateCheckOutcome Outcome, string Message, ReleaseManifest? Manifest = null)
    {
        public bool UpdateAvailable => Outcome == UpdateCheckOutcome.UpdateAvailable;
    }

    /// <summary>
    /// The opt-in update check. Fetches release-manifest.json and its detached signature
    /// (release-manifest.json.sig, base64 ECDSA P-256 over SHA-256) over HTTPS, verifies the signature
    /// with the public key built into HemoIQ (<see cref="ReleaseSigningKey"/>), and compares the version
    /// with the running one. It only tells the user: it never downloads or installs anything, sends no
    /// patient data or identifiers (a generic User-Agent, no cookies, no query string), and a failure is
    /// logged quietly and never blocks startup.
    /// </summary>
    public sealed class UpdateCheckService : IDisposable
    {
        public const string DefaultManifestUrl = "https://github.com/drpitts13/hemoiq/releases/latest/download/release-manifest.json";
        public const string SignatureSuffix = ".sig";
        public const string UserAgent = "HemoIQ-UpdateCheck";
        public const int MaxManifestBytes = 256 * 1024;
        public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);
        public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

        private readonly HttpClient _http;
        private readonly string? _publicKey;
        private readonly ISettingsProvider _settings;
        private readonly Func<DateTimeOffset> _clock;
        private readonly string _currentVersion;

        /// <param name="handler">The HTTP handler; tests pass a fake. A new SocketsHttpHandler when null.</param>
        /// <param name="publicKeySpkiBase64">The release-signing public key; <see cref="ReleaseSigningKey.PublicKeySpkiBase64"/> when null.</param>
        public UpdateCheckService(ISettingsProvider settings, HttpMessageHandler? handler = null, string? publicKeySpkiBase64 = null,
            Func<DateTimeOffset>? clock = null, string? currentVersion = null)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _http = new HttpClient(handler ?? new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = true, MaxAutomaticRedirections = 5 },
                disposeHandler: true) { Timeout = Timeout };
            _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(UserAgent, "1"));
            _publicKey = publicKeySpkiBase64 ?? ReleaseSigningKey.PublicKeySpkiBase64;
            _clock = clock ?? (() => DateTimeOffset.UtcNow);
            _currentVersion = currentVersion ?? SoftwareIdentity.Version;
        }

        public void Dispose() => _http.Dispose();

        public static bool IsAcceptableManifestUrl(string? url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps &&
            string.IsNullOrEmpty(u.Query) && string.IsNullOrEmpty(u.UserInfo);

        /// <summary>True when the last automatic check was more than a day ago (or never ran).</summary>
        public static bool IsDue(string? lastCheckUtc, DateTimeOffset now) =>
            !DateTimeOffset.TryParse(lastCheckUtc, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var last) ||
            now - last >= Interval || last > now;

        /// <summary>
        /// The startup check: does nothing unless "Check for updates at startup" is on and a day has passed
        /// since the last one. Records the time of the attempt (even a failed one) so a bad network is not
        /// retried on every start. Never throws.
        /// </summary>
        public async Task<UpdateCheckResult> CheckAtStartupAsync(CancellationToken cancel = default)
        {
            var s = _settings.Current;
            if (!s.CheckForUpdatesAtStartup)
                return new UpdateCheckResult(UpdateCheckOutcome.Disabled, "Automatic update checks are off.");
            var now = _clock();
            if (!IsDue(s.LastUpdateCheckUtc, now))
                return new UpdateCheckResult(UpdateCheckOutcome.NotDue, "Updates were already checked today.");
            s.LastUpdateCheckUtc = now.UtcDateTime.ToString("o", CultureInfo.InvariantCulture);
            return await CheckAsync(cancel).ConfigureAwait(false);
        }

        /// <summary>Checks now (Help > Check for Updates). Never throws; a failure comes back as <see cref="UpdateCheckOutcome.Failed"/>.</summary>
        public async Task<UpdateCheckResult> CheckAsync(CancellationToken cancel = default)
        {
            if (string.IsNullOrWhiteSpace(_publicKey))
                return new UpdateCheckResult(UpdateCheckOutcome.NotConfigured,
                    "This build of HemoIQ has no release-signing key, so it cannot verify a release manifest. " +
                    "Ask your HemoIQ administrator which version is current.");
            var url = _settings.Current.UpdateManifestUrl;
            if (!IsAcceptableManifestUrl(url))
                return Failed($"The update manifest address \"{url}\" is not an https address without a query string.");
            try
            {
                var manifestBytes = await GetAsync(url, cancel).ConfigureAwait(false);
                var signatureBytes = await GetAsync(url + SignatureSuffix, cancel).ConfigureAwait(false);
                if (!VerifySignature(manifestBytes, signatureBytes, _publicKey))
                    return Failed("The release manifest's signature is not valid. It was ignored.");
                var manifest = ReleaseManifest.Parse(manifestBytes);
                if (!ReleaseVersion.IsNewer(manifest.Version, _currentVersion))
                    return new UpdateCheckResult(UpdateCheckOutcome.UpToDate,
                        $"HemoIQ {_currentVersion} is up to date (latest release {manifest.Version}).", manifest);
                return new UpdateCheckResult(UpdateCheckOutcome.UpdateAvailable, Notice(manifest, _currentVersion), manifest);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException
                                           or IOException or FormatException or CryptographicException)
            {
                return Failed(ex is TaskCanceledException && !cancel.IsCancellationRequested
                    ? "The update server did not answer in time."
                    : ex.Message);
            }
        }

        private static UpdateCheckResult Failed(string message)
        {
            AppLog.Info("Update check failed: " + message);
            return new UpdateCheckResult(UpdateCheckOutcome.Failed, "The update check did not complete: " + message);
        }

        private async Task<byte[]> GetAsync(string url, CancellationToken cancel)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"{Path.GetFileName(new Uri(url).AbsolutePath)}: HTTP {(int)response.StatusCode}.");
            if (response.RequestMessage?.RequestUri is { } final && final.Scheme != Uri.UriSchemeHttps)
                throw new HttpRequestException("The update server redirected to a non-https address.");
            if (response.Content.Headers.ContentLength > MaxManifestBytes)
                throw new InvalidDataException("The release manifest is larger than expected.");
            await using var stream = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int read;
            while ((read = await stream.ReadAsync(chunk, cancel).ConfigureAwait(false)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > MaxManifestBytes) throw new InvalidDataException("The release manifest is larger than expected.");
            }
            return buffer.ToArray();
        }

        /// <summary>
        /// Verifies a detached ECDSA P-256 / SHA-256 signature. <paramref name="signatureFile"/> is base64
        /// text of the IEEE P1363 (r||s) or DER signature; <paramref name="publicKeySpkiBase64"/> is the
        /// base64 SubjectPublicKeyInfo (the body of a PUBLIC KEY PEM).
        /// </summary>
        public static bool VerifySignature(byte[] manifest, byte[] signatureFile, string publicKeySpkiBase64)
        {
            byte[] signature;
            try { signature = Convert.FromBase64String(System.Text.Encoding.ASCII.GetString(signatureFile).Trim()); }
            catch (FormatException) { return false; }
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeySpkiBase64.Trim()), out _);
            if (ecdsa.KeySize != 256) return false;
            return ecdsa.VerifyData(manifest, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation) ||
                   ecdsa.VerifyData(manifest, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        }

        public static string Notice(ReleaseManifest m, string currentVersion)
        {
            var lines = new List<string> { $"HemoIQ {m.Version} is available. This workstation runs {currentVersion}." };
            if (!string.IsNullOrWhiteSpace(m.ReleaseNotesUrl)) lines.Add("Release notes: " + m.ReleaseNotesUrl);
            if (m.InstallerFile is { } f)
                lines.Add($"Installer: {f.Name}, SHA-256 {f.Sha256}");
            lines.Add("HemoIQ does not download or install updates. Install a new version only after your laboratory has " +
                      "validated it, and check the installer's SHA-256 (build/Verify-Release.ps1) before running it.");
            return string.Join(Environment.NewLine, lines);
        }
    }
}
