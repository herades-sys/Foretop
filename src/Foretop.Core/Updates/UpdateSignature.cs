using System.Security.Cryptography;
using System.Text;

namespace Foretop.Core.Updates;

/// <summary>An update is not from Foretop's publisher, or that cannot be shown. The message is a readable reason.</summary>
public sealed class UpdateSignatureException(string message) : Exception(message);

/// <summary>
/// Proof that an update installer was released by Foretop's publisher, not merely uploaded to the GitHub repository.
/// GitHub's checksum comes from the same place as the file, so someone who has taken over the GitHub account could
/// publish an installer that matches it. Every release therefore carries a signature of the installer, made with a
/// private key that is kept off GitHub (build\Signing.ps1, docs\ARCHITECTURE.md "Updates: what is trusted"); the
/// matching public key is part of every Foretop, and an installer without a valid signature is not run.
/// <para>
/// Signed is not the file itself but its name and SHA-256 (<see cref="Message"/>), so the check runs before the
/// download; the downloaded file must then match that SHA-256 (UpdateService). The name carries the version, and it
/// must be the offered version's name: an old, genuinely signed installer cannot be offered again as a new version.
/// ECDSA on the curve P-256 with SHA-256; the signature is the two numbers r and s, 32 bytes each, in base64.
/// </para>
/// </summary>
public static class UpdateSignature
{
    /// <summary>
    /// The publisher's public key: the point's X and Y, 32 bytes each, in base64. Empty in a source tree for which no
    /// key has been made yet: such a build installs no update (build\build.ps1 refuses to make a release from it).
    /// Changed only together with the private key (build\signing-key.ps1); installed copies trust the key they carry.
    /// </summary>
    public const string PublisherKey = "fDBlZYb4Dcthm45igdr01UoKzgvONiheIQ0zC2zyzIc0mrEzZrE+kzu/mvWhwDmbFyMY+FH90bx4BXPL0sq+qQ==";

    /// <summary>Added to the installer's file name: the release asset that holds its signature.</summary>
    public const string FileSuffix = ".sig";

    /// <summary>A signature file is under 100 bytes; anything much larger is not one and is not read.</summary>
    public const int MaxFileSize = 1024;

    /// <summary>The installer's file name for a version, as build\build.ps1 names it.</summary>
    public static string InstallerName(Version version) => $"Foretop-{version.ToString(3)}-x64.msi";

    /// <summary>The bytes that are signed for an installer: what it is for, its file name, its SHA-256 (lower-case hex).</summary>
    public static byte[] Message(string fileName, string sha256) =>
        Encoding.UTF8.GetBytes("Foretop update v1\n" + fileName + "\n" + sha256.ToLowerInvariant() + "\n");

    /// <summary>
    /// Throws <see cref="UpdateSignatureException"/> unless <paramref name="signature"/> (the text of the release's
    /// signature file; null when the release has none) is the publisher's signature of this installer for this version.
    /// </summary>
    /// <param name="publicKey">The publisher's key, as <see cref="PublisherKey"/>.</param>
    public static void Check(string publicKey, Version version, ReleaseAsset installer, string? signature)
    {
        if (string.IsNullOrWhiteSpace(publicKey))
            throw new UpdateSignatureException("this build of Foretop carries no publisher key, so it cannot check updates and installs none.");
        if (!string.Equals(installer.Name, InstallerName(version), StringComparison.Ordinal))
            throw new UpdateSignatureException($"the installer is named {installer.Name}, not {InstallerName(version)} as the version says.");
        if (string.IsNullOrEmpty(installer.Sha256))
            throw new UpdateSignatureException("GitHub gives no checksum for the installer, so its signature cannot be checked.");
        if (string.IsNullOrWhiteSpace(signature))
            throw new UpdateSignatureException("the release carries no signature of Foretop's publisher.");

        byte[] key, sig;
        try
        {
            key = Convert.FromBase64String(publicKey.Trim());
            sig = Convert.FromBase64String(signature.Trim());
        }
        catch (FormatException)
        {
            throw new UpdateSignatureException("the signature of the release cannot be read.");
        }
        if (key.Length != 64) throw new UpdateSignatureException("this build's publisher key cannot be read, so it installs no update.");

        bool valid;
        try
        {
            using var ecdsa = ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = key[..32], Y = key[32..] },
            });
            // A signature of another length (64 bytes are expected) is simply not valid.
            valid = sig.Length == 64 && ecdsa.VerifyData(Message(installer.Name, installer.Sha256), sig, HashAlgorithmName.SHA256);
        }
        catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException)
        {
            // 64 bytes that are no point on the curve: Windows refuses them with either of the two.
            throw new UpdateSignatureException("this build's publisher key cannot be used, so it installs no update.");
        }
        if (!valid) throw new UpdateSignatureException("the signature of the release is not that of Foretop's publisher.");
    }
}
