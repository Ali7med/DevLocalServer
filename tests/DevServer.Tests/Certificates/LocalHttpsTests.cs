using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DevServer.Core.Abstractions;
using DevServer.Infrastructure.Certificates;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Certificates;

/// <summary>What the local authority may vouch for, and that it leaves nothing behind (CR-55).</summary>
/// <remarks>The key is a real one in Windows' key store. The trust is a stand-in: nothing here is ever trusted.</remarks>
public sealed class LocalHttpsTests : IAsyncLifetime
{
    private readonly TemporaryDirectory _directory = new();
    private readonly Trust _trust = new();
    private readonly TestClock _clock = new();
    private readonly LocalHttps _https;

    public LocalHttpsTests() => _https = new LocalHttps(new TestAppPaths(_directory), _trust, _clock, NullLogger<LocalHttps>.Instance);

    private string Certificate => _directory.File("site.crt");

    private string Key => _directory.File("site.key");

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _trust.Accepts = true;
        await _https.TurnOffAsync();
        _directory.Dispose();
    }

    [Fact]
    public async Task A_site_certificate_is_accepted_for_its_names_and_no_other()
    {
        await _https.TurnOnAsync();
        Assert.True((await _https.CertifyAsync(Certificate, Key, ["shop.localhost", "blog.localhost"])).Value);

        using var site = X509Certificate2.CreateFromPemFile(Certificate, Key);

        Assert.True(IsAccepted(site));
        Assert.True(site.MatchesHostname("shop.localhost"));
        Assert.True(site.MatchesHostname("blog.localhost"));
        Assert.False(site.MatchesHostname("other.localhost"));
    }

    [Theory]
    [InlineData("example.com")]
    [InlineData("localhost.example.com")]
    [InlineData("notlocalhost")]
    public async Task Windows_refuses_anything_the_authority_signs_for_a_real_site(string host)
    {
        // The whole protection: even this application's own code cannot make a certificate for a
        // bank that this computer would accept.
        await _https.TurnOnAsync();
        await _https.CertifyAsync(Certificate, Key, ["shop.localhost", host]);

        using var site = X509Certificate2.CreateFromPemFile(Certificate, Key);

        Assert.False(IsAccepted(site));
    }

    [Fact]
    public async Task The_key_cannot_be_copied_out_of_windows()
    {
        await _https.TurnOnAsync();

        using var key = CngKey.Open(_trust.KeyName(_directory));

        Assert.Equal(CngExportPolicies.None, key.ExportPolicy);
        Assert.ThrowsAny<CryptographicException>(() => key.Export(CngKeyBlobFormat.Pkcs8PrivateBlob));
    }

    [Fact]
    public async Task A_refusal_leaves_nothing_behind()
    {
        _trust.Accepts = false;

        var result = await _https.TurnOnAsync();

        Assert.True(result.IsCancelled);
        Assert.False(_https.IsOn);
        Assert.False(CngKey.Exists(_trust.KeyName(_directory)));
        Assert.Empty(Directory.GetFiles(_directory.Path, "authority.cer", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Turning_it_off_removes_the_trust_and_the_key_unless_the_user_refuses()
    {
        await _https.TurnOnAsync();

        _trust.Accepts = false;
        Assert.True((await _https.TurnOffAsync()).IsCancelled);
        Assert.True(_https.IsOn);

        _trust.Accepts = true;
        Assert.True((await _https.TurnOffAsync()).IsSuccess);
        Assert.False(_https.IsOn);
        Assert.Empty(_trust.Trusted);
        Assert.False(CngKey.Exists(_trust.KeyName(_directory)));
    }

    [Fact]
    public async Task An_unattended_removal_never_asks_and_still_destroys_the_key()
    {
        await _https.TurnOnAsync();
        var asked = _trust.Questions;

        Assert.True((await _https.TurnOffAsync(mayAsk: false)).IsSuccess);

        Assert.Equal(asked, _trust.Questions);
        Assert.False(CngKey.Exists(_trust.KeyName(_directory)));
    }

    [Fact]
    public async Task A_certificate_is_replaced_when_its_names_its_age_or_its_authority_change()
    {
        await _https.TurnOnAsync();
        await _https.CertifyAsync(Certificate, Key, ["a.localhost", "b.localhost"]);

        Assert.False((await _https.CertifyAsync(Certificate, Key, ["b.localhost", "a.localhost"])).Value);
        Assert.True((await _https.CertifyAsync(Certificate, Key, ["a.localhost"])).Value);

        _clock.UtcNow += TimeSpan.FromDays(310);
        Assert.True((await _https.CertifyAsync(Certificate, Key, ["a.localhost"])).Value);

        await _https.TurnOffAsync();
        await _https.TurnOnAsync();
        Assert.True((await _https.CertifyAsync(Certificate, Key, ["a.localhost"])).Value);
    }

    private bool IsAccepted(X509Certificate2 site)
    {
        using var authority = X509CertificateLoader.LoadCertificate(Assert.Single(_trust.Trusted));
        using var chain = new X509Chain
        {
            ChainPolicy =
            {
                TrustMode = X509ChainTrustMode.CustomRootTrust,
                RevocationMode = X509RevocationMode.NoCheck,
                VerificationTime = _clock.UtcNow.LocalDateTime,
            },
        };

        chain.ChainPolicy.CustomTrustStore.Add(authority);

        return chain.Build(site);
    }

    private sealed class Trust : ICertificateTrust
    {
        public bool Accepts { get; set; } = true;

        public int Questions { get; private set; }

        public List<byte[]> Trusted { get; } = [];

        public string KeyName(TemporaryDirectory directory) => LocalHttps.KeyNameFor(new TestAppPaths(directory));

        public bool IsTrusted(byte[] certificate) => Trusted.Any(known => known.SequenceEqual(certificate));

        bool ICertificateTrust.Trust(byte[] certificate)
        {
            Questions++;

            if (Accepts)
            {
                Trusted.Add(certificate);
            }

            return Accepts;
        }

        public bool Distrust(byte[] certificate)
        {
            Questions++;

            if (Accepts)
            {
                Trusted.RemoveAll(known => known.SequenceEqual(certificate));
            }

            return Accepts;
        }
    }
}
