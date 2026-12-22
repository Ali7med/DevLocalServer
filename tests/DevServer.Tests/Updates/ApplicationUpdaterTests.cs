using System.Net;
using System.Security.Cryptography;
using System.Text;
using DevServer.Core.Results;
using DevServer.Infrastructure.Updates;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Updates;

/// <summary>Which releases are offered, and which installers are allowed to run (CR-52).</summary>
public sealed class ApplicationUpdaterTests : IDisposable
{
    private static readonly byte[] Installer = Encoding.ASCII.GetBytes("the new version's installer");

    private readonly TemporaryDirectory _directory = new();
    private readonly ECDsa _publisher = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly List<string> _started = [];

    public void Dispose()
    {
        _publisher.Dispose();
        _directory.Dispose();
    }

    [Theory]
    [InlineData("v0.2.0", true)]
    [InlineData("0.1.1", true)]
    [InlineData("v0.1.0", false)]
    [InlineData("v0.0.9", false)]
    [InlineData("nightly", false)]
    public async Task Only_a_newer_numbered_release_is_offered(string tag, bool offered)
    {
        var found = await Updater(tag, Sign(_publisher, "0.2.0", Installer)).CheckAsync();

        Assert.True(found.IsSuccess);
        Assert.Equal(offered, found.Value is not null);
    }

    [Fact]
    public async Task An_installer_its_publisher_signed_is_started()
    {
        var updater = Updater("v0.2.0", Sign(_publisher, "0.2.0", Installer));
        var update = (await updater.CheckAsync()).Value!;

        Assert.True(update.CanInstall);
        Assert.True((await updater.InstallAsync(update)).IsSuccess);
        Assert.Equal(Installer, await File.ReadAllBytesAsync(Assert.Single(_started)));
    }

    [Fact]
    public async Task An_installer_signed_by_anyone_else_never_runs_and_is_deleted()
    {
        // What someone who got into the release page, and not the publisher's key, could do.
        using var intruder = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        await AssertRefused(Updater("v0.2.0", Sign(intruder, "0.2.0", Installer)));
    }

    [Fact]
    public async Task An_installer_changed_after_it_was_signed_never_runs()
    {
        await AssertRefused(Updater("v0.2.0", Sign(_publisher, "0.2.0", Encoding.ASCII.GetBytes("the original"))));
    }

    [Fact]
    public async Task An_old_genuine_installer_cannot_be_offered_under_a_newer_number()
    {
        await AssertRefused(Updater("v0.2.0", Sign(_publisher, "0.1.0", Installer)));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task A_copy_that_could_not_be_replaced_is_only_told_about_the_release(bool installed, bool hasKey)
    {
        var updater = Updater("v0.2.0", Sign(_publisher, "0.2.0", Installer), installed, hasKey);
        var update = (await updater.CheckAsync()).Value!;

        Assert.False(update.CanInstall);
        Assert.False((await updater.InstallAsync(update)).IsSuccess);
        Assert.Empty(_started);
    }

    [Fact]
    public async Task The_installer_is_removed_once_the_new_version_looks_again()
    {
        var updater = Updater("v0.2.0", Sign(_publisher, "0.2.0", Installer));
        await updater.InstallAsync((await updater.CheckAsync()).Value!);
        Assert.True(File.Exists(Assert.Single(_started)));

        await updater.CheckAsync();

        Assert.False(File.Exists(Assert.Single(_started)));
    }

    [Fact]
    public async Task Having_published_nothing_yet_is_not_a_failure()
    {
        var found = await Updater(tag: null, signature: "").CheckAsync();

        Assert.True(found.IsSuccess);
        Assert.Null(found.Value);
    }

    private async Task AssertRefused(GitHubApplicationUpdater updater)
    {
        var result = await updater.InstallAsync((await updater.CheckAsync()).Value!);

        Assert.Equal(ProblemCodes.ApplicationUpdateNotTrusted, Assert.Single(result.Problems).Code);
        Assert.Empty(_started);
        Assert.Empty(Directory.GetFiles(_directory.Path, "*.exe", SearchOption.AllDirectories));
    }

    private static string Sign(ECDsa key, string version, byte[] installer) => Convert.ToBase64String(key.SignData(
        GitHubApplicationUpdater.SignedText(Version.Parse(version), SHA256.HashData(installer)), HashAlgorithmName.SHA256));

    private GitHubApplicationUpdater Updater(string? tag, string signature, bool installed = true, bool hasKey = true)
    {
        var version = tag?.TrimStart('v');
        var name = $"DevServer-{version}-win-x64-setup.exe";
        var release = $$"""
            { "tag_name": "{{tag}}", "html_url": "https://example.test/release", "assets": [
              { "name": "{{name}}", "size": {{Installer.Length}}, "browser_download_url": "https://example.test/setup" },
              { "name": "{{name}}.sig", "size": 1, "browser_download_url": "https://example.test/signature" } ] }
            """;

        var http = new HttpClient(new Answers(address => address switch
        {
            "/latest" => tag is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage { Content = new StringContent(release) },
            "/setup" => new HttpResponseMessage { Content = new ByteArrayContent(Installer) },
            "/signature" => new HttpResponseMessage { Content = new StringContent(signature + "\n") },
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        }));

        return new GitHubApplicationUpdater(
            http,
            new TestAppPaths(_directory),
            NullLogger<GitHubApplicationUpdater>.Instance,
            new ApplicationUpdateSource
            {
                LatestRelease = new Uri("https://example.test/latest"),
                CurrentVersion = new Version(0, 1, 0),
                PublicKey = hasKey ? _publisher.ExportSubjectPublicKeyInfoPem() : null,
                IsInstalled = installed,
                Start = _started.Add,
            });
    }

    private sealed class Answers(Func<string, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer(request.RequestUri!.AbsolutePath));
    }
}
