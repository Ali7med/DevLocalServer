using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Results;
using DevServer.Infrastructure.Repository;
using DevServer.Infrastructure.Paths;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Updates;

/// <summary>Updates this application from its published GitHub releases (CR-52).</summary>
/// <remarks>
/// <para>
/// <b>GitHub is where an update comes from and never why it is trusted.</b> An installer runs
/// only when it carries a signature made with the publisher's private key, checked against the
/// public key this copy shipped with. The digest GitHub reports is not used: it has the same
/// origin as the file, so whoever could replace one could replace both (`14` §12.6, C45).
/// </para>
/// <para>
/// The signed text names the version as well as the file, so an old and genuine installer cannot
/// be offered again under a newer number.
/// </para>
/// </remarks>
public sealed class GitHubApplicationUpdater : IApplicationUpdater
{
    private const string LatestRelease = "https://api.github.com/repos/Ali7med/DevLocalServer/releases/latest";

    private static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(60);

    private readonly HttpClient _http;
    private readonly IDownloads _downloads;
    private readonly ILogger<GitHubApplicationUpdater> _log;
    private readonly string _directory;
    private readonly ApplicationUpdateSource _source;

    public GitHubApplicationUpdater(
        HttpClient http,
        IAppPaths paths,
        ILogger<GitHubApplicationUpdater> log,
        ApplicationUpdateSource? source = null,
        IDownloads? downloads = null)
    {
        ArgumentNullException.ThrowIfNull(paths);

        _http = http;
        _downloads = downloads ?? new Downloads();
        _log = log;
        _directory = Path.Combine(paths.DataDirectory, "updates");
        _source = source ?? ApplicationUpdateSource.ForThisCopy(LatestRelease, paths.InstallationContentDirectory);
    }

    /// <inheritdoc />
    public async Task<OperationResult<ApplicationUpdate?>> CheckAsync(CancellationToken cancellationToken = default)
    {
        DiscardFinishedUpdate();

        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(StallLimit);

            using var request = Request(_source.LatestRelease);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            using var response = await _http.SendAsync(request, limit.Token).ConfigureAwait(false);

            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                // Nothing has been published yet.
                return OperationResult<ApplicationUpdate?>.Success(null);
            }

            response.EnsureSuccessStatusCode();

            await using var body = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            using var release = await JsonDocument.ParseAsync(body, cancellationToken: limit.Token).ConfigureAwait(false);

            return OperationResult<ApplicationUpdate?>.Success(Read(release.RootElement));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return OperationResult<ApplicationUpdate?>.Cancelled();
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            // Being offline is ordinary. The next check asks again.
            _log.LogInformation("Newer releases could not be looked up: {Reason}", ex.Message);

            return OperationResult<ApplicationUpdate?>.Failure(
                Problem.Warning(ProblemCodes.ApplicationUpdateCheckFailed, detail: ex.Message));
        }
    }

    /// <inheritdoc />
    public async Task<OperationResult> InstallAsync(
        ApplicationUpdate update,
        IProgress<double>? progress = null,
        CancellationToken caller = default)
    {
        ArgumentNullException.ThrowIfNull(update);

        if (_source.PublicKey is null || update.Installer is not { } installer || update.Signature is not { } signatureAddress)
        {
            return OperationResult.Failure(Problem.Error(ProblemCodes.ApplicationUpdateNotInstallable));
        }

        await using var download = _downloads.Begin(new DownloadSubject("DevServer", update.Version.ToString(3)), caller);
        var cancellationToken = download.Token;

        try
        {
            Directory.CreateDirectory(_directory);

            var file = Path.Combine(_directory, $"DevServer-{update.Version}-setup-{Guid.NewGuid():N}.exe");
            var signature = await ReadSignatureAsync(signatureAddress, cancellationToken).ConfigureAwait(false);

            await DownloadAsync(installer, file, update.Size, download, progress, cancellationToken).ConfigureAwait(false);

            download.Checking();

            // Held open from the check until the installer has started, without sharing writes,
            // so the file that runs is the file that was checked.
            await using var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);

            if (!await IsSignedAsync(held, update.Version, signature, cancellationToken).ConfigureAwait(false))
            {
                _log.LogError("The installer for {Version} is not signed by this application's publisher", update.Version);
                await held.DisposeAsync().ConfigureAwait(false);
                File.Delete(file);

                await download.EndAsync(DownloadOutcome.Failed, ProblemCodes.ApplicationUpdateNotTrusted).ConfigureAwait(false);
                return OperationResult.Failure(Problem.Error(ProblemCodes.ApplicationUpdateNotTrusted));
            }

            // Before the installer, which closes this application.
            await download.EndAsync(DownloadOutcome.Completed).ConfigureAwait(false);

            _log.LogInformation("Starting the installer for {Version}", update.Version);
            _source.Start(file);

            return OperationResult.Success();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return OperationResult.Cancelled();
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            _log.LogError(ex, "The update to {Version} did not complete", update.Version);
            await download.EndAsync(DownloadOutcome.Failed, ProblemCodes.ApplicationUpdateFailed).ConfigureAwait(false);

            return OperationResult.Failure(Problem.Error(ProblemCodes.ApplicationUpdateFailed, detail: ex.Message));
        }
    }

    /// <summary>Removes the installer an earlier update ran, once Windows lets go of it.</summary>
    private void DiscardFinishedUpdate()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Still running, because it has only just opened this version. The next check retries.
            _log.LogDebug(ex, "The last installer could not be removed yet");
        }
    }

    /// <summary>The text a publisher signs: the version, then the installer's SHA-256.</summary>
    internal static byte[] SignedText(Version version, byte[] digest) =>
        Encoding.ASCII.GetBytes($"DevServer {version.ToString(3)}\n{Convert.ToHexStringLower(digest)}\n");

    private ApplicationUpdate? Read(JsonElement release)
    {
        if (!Version.TryParse(release.GetProperty("tag_name").GetString()?.TrimStart('v', 'V'), out var parsed))
        {
            return null;
        }

        var version = new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0));

        if (version <= _source.CurrentVersion)
        {
            return null;
        }

        var assets = release.GetProperty("assets").EnumerateArray()
            .ToDictionary(asset => asset.GetProperty("name").GetString() ?? string.Empty, StringComparer.OrdinalIgnoreCase);

        var name = $"DevServer-{version}-win-x64-setup.exe";
        var usable = _source.PublicKey is not null && _source.IsInstalled;

        return new ApplicationUpdate
        {
            Version = version,
            Page = new Uri(release.GetProperty("html_url").GetString()!),
            Installer = usable && assets.TryGetValue(name, out var installer) ? AddressOf(installer) : null,
            Signature = usable && assets.TryGetValue(name + ".sig", out var signature) ? AddressOf(signature) : null,
            Size = assets.TryGetValue(name, out var sized) ? sized.GetProperty("size").GetInt64() : 0,
        };
    }

    private static Uri? AddressOf(JsonElement asset) =>
        Uri.TryCreate(asset.GetProperty("browser_download_url").GetString(), UriKind.Absolute, out var address) &&
        address.Scheme == Uri.UriSchemeHttps
            ? address
            : null;

    private async Task<byte[]> ReadSignatureAsync(Uri address, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(StallLimit);

        using var request = Request(address);
        using var response = await _http.SendAsync(request, limit.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        return Convert.FromBase64String(
            (await response.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false)).Trim());
    }

    private async Task DownloadAsync(
        Uri address,
        string file,
        long size,
        IDownload download,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        // Bounds the wait for an answer, never the whole download.
        using var stalled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stalled.CancelAfter(StallLimit);

        using var request = Request(address);
        using var response = await _http
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stalled.Token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        download.From(address, size > 0 ? size : response.Content.Headers.ContentLength);

        await using var source = await PausableContent
            .OpenAsync(_http, () => Request(address), response, download, StallLimit, stalled.Token)
            .ConfigureAwait(false);
        await using var target = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);

        var buffer = new byte[81920];
        long received = 0;
        int read;

        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            received += read;

            if (size > 0)
            {
                progress?.Report(Math.Min(1d, (double)received / size));
            }
        }
    }

    private async Task<bool> IsSignedAsync(
        Stream installer,
        Version version,
        byte[] signature,
        CancellationToken cancellationToken)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(_source.PublicKey);

        var digest = await SHA256.HashDataAsync(installer, cancellationToken).ConfigureAwait(false);

        return key.VerifyData(SignedText(version, digest), signature, HashAlgorithmName.SHA256);
    }

    private static HttpRequestMessage Request(Uri address)
    {
        // GitHub refuses a request that names no client.
        var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("DevServer", null));
        return request;
    }

    private static bool IsExpected(Exception ex) =>
        ex is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException
            or JsonException or KeyNotFoundException or InvalidOperationException or FormatException
            or CryptographicException or ArgumentException or Win32Exception;
}

/// <summary>Where updates are looked for, and what the running copy is.</summary>
public sealed record ApplicationUpdateSource
{
    public required Uri LatestRelease { get; init; }

    public required Version CurrentVersion { get; init; }

    /// <summary>The publisher's public key, or null when this build ships none.</summary>
    public string? PublicKey { get; init; }

    /// <summary>Whether an installer put this copy here, and so could replace it.</summary>
    public required bool IsInstalled { get; init; }

    /// <summary>Starts a verified installer.</summary>
    public Action<string> Start { get; init; } = StartInstaller;

    internal static ApplicationUpdateSource ForThisCopy(string latestRelease, string contentDirectory)
    {
        var version = Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0);
        var key = Path.Combine(contentDirectory, "Update", "publisher.pem");

        return new ApplicationUpdateSource
        {
            LatestRelease = new Uri(latestRelease),
            CurrentVersion = new Version(version.Major, version.Minor, Math.Max(version.Build, 0)),
            PublicKey = File.Exists(key) ? File.ReadAllText(key) : null,
            IsInstalled = File.Exists(Path.Combine(InstallationFolder.Path, "unins000.exe")),
        };
    }

    private static void StartInstaller(string file)
    {
        // Shows its own progress, asks nothing, and opens the new version when it is done.
        var start = new ProcessStartInfo(file) { UseShellExecute = false };
        start.ArgumentList.Add("/SILENT");
        start.ArgumentList.Add("/SUPPRESSMSGBOXES");
        start.ArgumentList.Add("/NORESTART");
        start.ArgumentList.Add("/RELAUNCH=1");

        Process.Start(start)?.Dispose();
    }
}
