namespace HemoIQ.Services.Updates
{
    /// <summary>
    /// The public half of the release-manifest signing key (ECDSA P-256), as the base64 body of a
    /// "PUBLIC KEY" PEM (SubjectPublicKeyInfo). The private half is the GitHub Actions secret
    /// MANIFEST_SIGNING_KEY, used only by .github/workflows/release.yml. A public key is not a secret.
    /// <para>
    /// Empty until the owner creates the key pair (build/New-ManifestSigningKey.ps1, see
    /// docs/RELEASING.md) and pastes the public key here. While it is empty the update check reports
    /// that it cannot verify releases and never trusts a manifest. The release workflow refuses to
    /// sign a manifest with a key whose public half differs from this value.
    /// </para>
    /// </summary>
    public static class ReleaseSigningKey
    {
        public const string PublicKeySpkiBase64 = "";
    }
}
