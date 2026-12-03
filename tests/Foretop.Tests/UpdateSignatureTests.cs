using System.Net;
using System.Security.Cryptography;
using Foretop.Core.Updates;

namespace Foretop.Tests;

/// <summary>
/// An update is installed only when the release carries the publisher's signature of its installer: GitHub's checksum
/// alone comes from the same place as the file and proves nothing about who published it.
/// </summary>
public class UpdateSignatureTests
{
    private const string Sha = "0edbcdb3f33410dc5d589ad0ad6d8b18cb45e17bb6d96b30a1990fca265c022c";
    private static readonly Version V = new(9, 9, 9);

    private static string PublicKey(ECDsa key)
    {
        var q = key.ExportParameters(false).Q;
        return Convert.ToBase64String([.. q.X!, .. q.Y!]);
    }

    private static string Sign(ECDsa key, string fileName, string sha) =>
        Convert.ToBase64String(key.SignData(UpdateSignature.Message(fileName, sha), HashAlgorithmName.SHA256));

    private static ReleaseAsset Msi(string name = "Foretop-9.9.9-x64.msi", string? sha = Sha) =>
        new(name, "https://github.com/herades-sys/Foretop/releases/download/v9.9.9/" + name, 1, sha);

    private static string Refusal(string publicKey, ReleaseAsset msi, string? signature) =>
        Assert.Throws<UpdateSignatureException>(() => UpdateSignature.Check(publicKey, V, msi, signature)).Message;

    [Fact]
    public void The_publishers_signature_of_this_installer_is_accepted()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        UpdateSignature.Check(PublicKey(key), V, Msi(), Sign(key, "Foretop-9.9.9-x64.msi", Sha));
        UpdateSignature.Check(PublicKey(key), V, Msi(), "  " + Sign(key, "Foretop-9.9.9-x64.msi", Sha) + "\r\n"); // as read from a file
        UpdateSignature.Check(PublicKey(key), V, Msi(sha: Sha), Sign(key, "Foretop-9.9.9-x64.msi", Sha.ToUpperInvariant()));
    }

    [Fact]
    public void A_signature_made_by_the_build_script_is_accepted()
    {
        // Made with build\Signing.ps1 (Windows' own ECDSA) and a key that was thrown away: what the release build
        // signs, the app must accept. The file's content was "not an installer, only bytes to sign".
        const string publicKey = "U4M17V13jgIvGioYFF/o3PdVpbZYlLi7quCPXI7ZCRiv8ZyUVbWxVQGE+7zqRcc7UqEpjdTHMsvT1t07vAS3kw==";
        const string signature = "7dSvFhI+wQbb39D3sKKBbKLeuWvgb5f1ZnROvIP2XB0SzC65L9XhJC/3p1+KK4aO9SVnaGXPymuPZN7D/XmIhQ==";

        UpdateSignature.Check(publicKey, V, Msi(), signature);
        Assert.Contains("not that of Foretop's publisher", Refusal(publicKey, Msi(sha: Sha.Replace('0', '1')), signature));
    }

    [Fact]
    public void The_publisher_key_in_the_source_is_a_key_that_can_be_used()
    {
        // Every copy of Foretop checks updates against this constant. Were it empty or damaged, every copy built from
        // this source would refuse every update, and that would show only after the release.
        using var someoneElse = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var reason = Refusal(UpdateSignature.PublisherKey, Msi(), Sign(someoneElse, "Foretop-9.9.9-x64.msi", Sha));
        Assert.Contains("not that of Foretop's publisher", reason); // the key was used, and the signature is not its own
    }

    [Fact]
    public void A_release_without_a_signature_is_refused()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        foreach (var none in new[] { null, "", "  \n" })
            Assert.Contains("carries no signature", Refusal(PublicKey(key), Msi(), none));
    }

    [Fact]
    public void A_signature_of_someone_else_or_of_another_file_is_refused()
    {
        using var publisher = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var someoneElse = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var good = Sign(publisher, "Foretop-9.9.9-x64.msi", Sha);
        const string notPublisher = "not that of Foretop's publisher";

        // Whoever can upload to the release can sign too, but not with the publisher's key.
        Assert.Contains(notPublisher, Refusal(PublicKey(publisher), Msi(), Sign(someoneElse, "Foretop-9.9.9-x64.msi", Sha)));
        // The installer was exchanged: GitHub's checksum is that of the new file, the signature that of the old.
        Assert.Contains(notPublisher, Refusal(PublicKey(publisher), Msi(sha: new string('a', 64)), good));
        // The publisher's signature of another file of the release (the portable zip) does not count for the installer.
        Assert.Contains(notPublisher, Refusal(PublicKey(publisher), Msi(), Sign(publisher, "Foretop-9.9.9-portable-x64.zip", Sha)));
    }

    [Fact]
    public void An_old_installer_offered_as_a_new_version_is_refused()
    {
        // 1.0.0 was really signed by the publisher. Someone offers it again as 9.9.9 (to bring back an old fault).
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var old = Msi("Foretop-1.0.0-x64.msi");
        var itsSignature = Sign(key, "Foretop-1.0.0-x64.msi", Sha);

        UpdateSignature.Check(PublicKey(key), new Version(1, 0, 0), old, itsSignature); // genuine as 1.0.0
        Assert.Contains("not Foretop-9.9.9-x64.msi", Refusal(PublicKey(key), old, itsSignature));
        // Renamed to the new version's name: the name is part of what was signed.
        Assert.Contains("not that of Foretop's publisher", Refusal(PublicKey(key), Msi(), itsSignature));
    }

    [Theory]
    [InlineData("this is not base64 !!")]
    [InlineData("AAAA")] // too short for a signature
    [InlineData("MEUCIQDtVK8WEj7BBtvf0PewooFsot65a+Bvl/VmdE68g/ZcHQIgEswuuS/V4SQv96dfiiuGjvUlZ2hlz8prj2Tew/15iIU=")] // another encoding of a signature (DER)
    public void A_signature_file_that_holds_something_else_is_refused_not_an_error(string content)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var reason = Refusal(PublicKey(key), Msi(), content);
        Assert.True(reason.Contains("cannot be read") || reason.Contains("not that of Foretop's publisher"), reason);
    }

    [Fact]
    public void Without_a_checksum_or_without_a_publisher_key_nothing_is_accepted()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var good = Sign(key, "Foretop-9.9.9-x64.msi", Sha);

        Assert.Contains("no checksum", Refusal(PublicKey(key), Msi(sha: null), good));
        // A build without a key (a source tree for which none was made) installs no update at all.
        Assert.Contains("carries no publisher key", Refusal("", Msi(), good));
        Assert.Contains("publisher key cannot be read", Refusal("AAAA", Msi(), good));
        Assert.Contains("publisher key", Refusal(Convert.ToBase64String(new byte[64]), Msi(), good)); // 64 bytes that are no point on the curve
    }

    [Fact]
    public void The_signature_file_of_a_release_is_the_installers_name_with_sig()
    {
        var r = UpdateChecker.ParseRelease("""
            {"tag_name":"v9.9.9","assets":[
              {"name":"Foretop-9.9.9-portable-x64.zip","browser_download_url":"https://github.com/x/y.zip","digest":"sha256:aa"},
              {"name":"Foretop-9.9.9-portable-x64.zip.sig","browser_download_url":"https://github.com/x/zip.sig"},
              {"name":"Foretop-9.9.9-x64.msi.sig","browser_download_url":"https://github.com/x/msi.sig","size":89},
              {"name":"Foretop-9.9.9-x64.msi","browser_download_url":"https://github.com/x/y.msi","digest":"sha256:bb"}]}
            """)!;
        Assert.Equal("https://github.com/x/msi.sig", r.MsiSignature!.Url);

        var without = UpdateChecker.ParseRelease("""
            {"tag_name":"v9.9.9","assets":[{"name":"Foretop-9.9.9-x64.msi","browser_download_url":"https://github.com/x/y.msi","digest":"sha256:bb"}]}
            """)!;
        Assert.Null(without.MsiSignature);
    }

    private sealed class Stub(HttpStatusCode code, byte[] body) : HttpMessageHandler
    {
        public List<Uri> Asked { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(code) { Content = new ByteArrayContent(body) });
        }
    }

    private static ReleaseInfo Release(string? signatureUrl) =>
        new(V, "v9.9.9", "Foretop 9.9.9", "", "", null, Msi(), null,
            signatureUrl is null ? null : new ReleaseAsset("Foretop-9.9.9-x64.msi.sig", signatureUrl, 89, null));

    [Fact]
    public async Task The_signature_is_read_from_GitHub_only_and_only_when_it_is_small()
    {
        const string url = "https://github.com/herades-sys/Foretop/releases/download/v9.9.9/Foretop-9.9.9-x64.msi.sig";
        var stub = new Stub(HttpStatusCode.OK, "c2lnbmF0dXJl\n"u8.ToArray());
        var checker = new UpdateChecker(new HttpClient(stub));

        Assert.Equal("c2lnbmF0dXJl\n", await checker.ReadSignatureAsync(Release(url)));
        Assert.Equal(url, Assert.Single(stub.Asked).ToString());

        Assert.Null(await checker.ReadSignatureAsync(Release(null))); // the release has none: nothing is asked
        await Assert.ThrowsAsync<InvalidDataException>(() => checker.ReadSignatureAsync(Release("https://example.com/Foretop-9.9.9-x64.msi.sig")));
        await Assert.ThrowsAsync<InvalidDataException>(() => checker.ReadSignatureAsync(Release("http://github.com/x/Foretop-9.9.9-x64.msi.sig")));
        Assert.Single(stub.Asked); // and none of these was fetched

        var large = new UpdateChecker(new HttpClient(new Stub(HttpStatusCode.OK, new byte[UpdateSignature.MaxFileSize + 1])));
        Assert.Contains("too large", (await Assert.ThrowsAsync<InvalidDataException>(() => large.ReadSignatureAsync(Release(url)))).Message);

        var gone = new UpdateChecker(new HttpClient(new Stub(HttpStatusCode.NotFound, [])));
        await Assert.ThrowsAsync<HttpRequestException>(() => gone.ReadSignatureAsync(Release(url)));
    }

    [Fact]
    public async Task A_local_signature_file_is_read_only_with_a_development_feed()
    {
        var file = Path.Combine(Path.GetTempPath(), "foretop-tests", Guid.NewGuid().ToString("N") + ".sig");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, "c2ln\n");
        var release = Release(new Uri(file).AbsoluteUri);
        var checker = new UpdateChecker(new HttpClient(new Stub(HttpStatusCode.OK, [])));

        await Assert.ThrowsAsync<InvalidDataException>(() => checker.ReadSignatureAsync(release));
        checker.FeedFile = Path.Combine(Path.GetTempPath(), "feed.json");
        Assert.Equal("c2ln\n", await checker.ReadSignatureAsync(release));
    }
}
