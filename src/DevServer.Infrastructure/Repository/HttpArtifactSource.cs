using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Repository;

/// <summary>
/// Retrieves artifacts over HTTPS, verifies them against the shipped index, and hands back
/// only what verified.
/// </summary>
/// <remarks>
/// <para>
/// The two origins of §12.6 meet in this one class: the bytes come from the vendor's
/// distribution point named by the request, the expected hash comes from
/// <see cref="IIntegrityIndex"/>. Nothing here reads a hash out of a request, and there is
/// no path out of <see cref="RetrieveAsync"/> that produces a
/// <see cref="RetrievedArtifact"/> without a successful comparison — a "download now,
/// verify later" pair would be one refactor away from losing the second half (C45, C38).
/// </para>
/// <para>
/// Transport is whatever the injected <see cref="HttpClient"/> was built with, and this
/// class never weakens it: no certificate callback, no scheme rewriting, no retry with
/// validation off. Because the application may run with elevation (CR-13), a bypass here
/// would turn a package manager into a remote-code-execution path installed by design
/// (§12.5).
/// </para>
/// <para>
/// The cache is a location, not a second trust root. A cache hit runs the same size and
/// hash comparison as a fresh download; a file that fails is removed rather than left
/// behind, because a rejected file kept under the cache root is a poisoned cache that
/// fails every subsequent run for a reason nobody can see.
/// </para>
/// </remarks>
internal sealed class HttpArtifactSource : IArtifactSource
{
    /// <summary>
    /// The suffix given to a transfer still in progress.
    /// </summary>
    /// <remarks>
    /// A partial transfer never carries the name a cache hit is looked up by. Writing
    /// straight to the cache path would make an interrupted download indistinguishable
    /// from a complete one on the next run — and the next run would then hash a truncated
    /// file and report a mismatch against a vendor whose file was never wrong.
    /// </remarks>
    private const string PartialSuffix = ".partial";

    /// <summary>Copy buffer size, matching the framework's own stream-copy default.</summary>
    private const int TransferBufferSize = 81920;

    private readonly HttpClient _http;
    private readonly IIntegrityIndex _index;

    /// <summary>The one type that decides where a retrieved artifact lives.</summary>
    /// <remarks>
    /// This class used to compose the cache path itself. It no longer does, and that is
    /// the point: availability reporting has to ask "is this version already here" without
    /// downloading anything, so a second piece of code would otherwise have composed the
    /// same path. Two layouts agree in testing and disagree on the machine of whoever
    /// changed their download directory — one of them then writes where the other never
    /// looks, and every artifact is fetched again forever.
    /// </remarks>
    private readonly FileArtifactCache _cache;

    private readonly ILogger<HttpArtifactSource> _log;

    /// <summary>How long a server may send nothing before its address is given up.</summary>
    private readonly TimeSpan _stallLimit;
    private readonly IDownloads _downloads;

    /// <summary>Creates the source over an already-configured transport.</summary>
    /// <remarks>
    /// The client is injected rather than constructed here so that the composition root
    /// owns its lifetime and its timeout. A client created per retrieval exhausts sockets;
    /// a timeout chosen here would apply to every download regardless of size.
    /// <paramref name="stallLimit"/> is not such a timeout: it bounds the silence between two
    /// pieces of data, so a slow download of any length continues and a dead one ends.
    /// </remarks>
    public HttpArtifactSource(
        HttpClient http,
        IIntegrityIndex index,
        IAppPaths paths,
        ILogger<HttpArtifactSource> log,
        TimeSpan? stallLimit = null,
        IDownloads? downloads = null)
    {
        _downloads = downloads ?? new Downloads();
        _stallLimit = stallLimit ?? TimeSpan.FromSeconds(60);
        _http = http;
        _index = index;

        // Constructed here rather than injected so that the composition root keeps the one
        // registration it already has. The layout is still decided in exactly one place;
        // what this class holds is that place, not a copy of its rules.
        _cache = new FileArtifactCache(paths);

        _log = log;
    }

    /// <summary>Retrieves one artifact, verifies it, and reports where it landed.</summary>
    /// <remarks>
    /// The order is deliberate: the location is checked before anything is fetched, the
    /// expected hash is obtained before anything is written, and the cache is consulted
    /// before the network. Fetching first and validating afterwards would mean a request
    /// naming a plain-HTTP location had already been sent by the time it was refused.
    /// </remarks>
    public async Task<OperationResult<RetrievedArtifact>> RetrieveAsync(
        ArtifactRequest request,
        IProgress<RetrievalProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var component = $"{request.PackageId.Value} {request.Version}";

        // Every address is checked before any is used, so one that breaks the HTTPS rule is
        // reported even on a run that would never have reached it.
        var locations = new List<Uri>();

        foreach (var declared in request.AlternativeLocations.Prepend(request.Location))
        {
            if (!TryResolveLocation(declared, component, out var location, out var locationProblem))
            {
                return OperationResult<RetrievedArtifact>.Failure(locationProblem);
            }

            locations.Add(location);
        }

        var lookup = await _index.LookupAsync(request.IntegrityReference, cancellationToken)
            .ConfigureAwait(false);

        if (!lookup.IsSuccess || lookup.Value is null)
        {
            if (lookup.IsCancelled)
            {
                return OperationResult<RetrievedArtifact>.Cancelled();
            }

            // Nothing has been fetched at this point, and nothing will be. An artifact
            // whose expected hash is unavailable cannot become verified later.
            Problem[] problems = lookup.Problems.Count > 0
                ? [.. lookup.Problems]
                : [Problem.Error(ProblemCodes.RepositoryIntegrityEntryMissing, component)];

            return OperationResult<RetrievedArtifact>.Failure(problems);
        }

        var integrity = lookup.Value;

        // Checked before a byte is transferred: an entry naming an algorithm this build
        // does not implement is refused, never compared with the algorithm this build
        // happens to have.
        if (!IsSupportedAlgorithm(integrity.Algorithm))
        {
            _log.LogError(
                "Integrity entry {Reference} names algorithm {Algorithm}, which this build does not implement",
                integrity.Reference, integrity.Algorithm);

            return OperationResult<RetrievedArtifact>.Failure(Problem.Error(
                ProblemCodes.RepositoryUnsupportedAlgorithm,
                component: component,
                detail: $"Entry '{integrity.Reference}' names algorithm '{integrity.Algorithm}'."));
        }

        if (!TryResolveCachePath(request, component, out var cachePath, out var pathProblem))
        {
            return OperationResult<RetrievedArtifact>.Failure(pathProblem);
        }

        // Asked of the cache rather than tested here. The same type that said where the
        // artifact belongs is the one that says whether it is there, so the two answers
        // cannot drift apart into "reported as available" and "downloaded anyway".
        if (await _cache.ContainsAsync(request.PackageId, request.Version, request.Location, cancellationToken)
            .ConfigureAwait(false))
        {
            return await ServeFromCacheAsync(
                cachePath, integrity, component, progress, cancellationToken).ConfigureAwait(false);
        }

        // Its own token from here on: it can also be stopped on the Downloads page (CR-85).
        await using var download = _downloads.Begin(
            new DownloadSubject(request.PackageId.Value, request.Version, request.PackageId), cancellationToken);
        var result = await DownloadFromFirstUsableAsync(
            locations, cachePath, integrity, component, download, progress, download.Token).ConfigureAwait(false);

        await download.EndAsync(
            result.IsSuccess ? DownloadOutcome.Completed : result.IsCancelled ? DownloadOutcome.Stopped : DownloadOutcome.Failed,
            result.IsSuccess ? null : result.Problems.FirstOrDefault()?.Code).ConfigureAwait(false);

        return result;
    }

    /// <summary>Tries each address in order until one gives the file the index describes.</summary>
    /// <remarks>
    /// Every attempt is verified against the same entry. Two outcomes end the sequence early:
    /// cancellation, and a failure of this machine that no other address would change.
    /// </remarks>
    private async Task<OperationResult<RetrievedArtifact>> DownloadFromFirstUsableAsync(
        IReadOnlyList<Uri> locations,
        string cachePath,
        ArtifactIntegrity integrity,
        string component,
        IDownload download,
        IProgress<RetrievalProgress>? progress,
        CancellationToken cancellationToken)
    {
        DiscardAbandonedTransfers(cachePath);

        var failures = new List<Problem>();
        var tried = new List<string>();

        foreach (var location in locations)
        {
            var attempt = await DownloadAndVerifyAsync(
                location, cachePath, integrity, component, download, progress, cancellationToken).ConfigureAwait(false);

            if (attempt.IsSuccess || attempt.IsCancelled)
            {
                return attempt;
            }

            // The user may have cancelled while the attempt was failing for its own reason.
            if (cancellationToken.IsCancellationRequested)
            {
                return OperationResult<RetrievedArtifact>.Cancelled();
            }

            if (locations.Count == 1 || attempt.Problems.Any(IsLocalFailure))
            {
                return attempt;
            }

            var codes = string.Join(", ", attempt.Problems.Select(problem => problem.Code));

            _log.LogWarning(
                "Artifact {Reference} could not be obtained from {Location}: {Codes}",
                integrity.Reference, location, codes);

            failures.AddRange(attempt.Problems);
            tried.Add($"{location} ({codes})");
        }

        var summary = Problem.Error(
            ProblemCodes.RepositoryAllLocationsFailed,
            component: component,
            detail: $"Tried {tried.Count} addresses: {string.Join("; ", tried)}.");

        // The first problem is the one the user reads. A file that is not the vendor's
        // carries a warning the summary would hide, so it stays in front.
        return OperationResult<RetrievedArtifact>.Failure(
        [
            .. failures.Where(IsNotTheVendorsFile),
            summary,
            .. failures.Where(problem => !IsNotTheVendorsFile(problem)),
        ]);
    }

    /// <summary>Removes what earlier transfers of this file left when the application was killed.</summary>
    /// <remarks>
    /// Only files untouched for an hour, so a transfer running at this moment is never one of
    /// them. Nothing depends on this succeeding.
    /// </remarks>
    private void DiscardAbandonedTransfers(string cachePath)
    {
        try
        {
            var directory = new DirectoryInfo(Path.GetDirectoryName(cachePath)!);

            if (!directory.Exists)
            {
                return;
            }

            foreach (var file in directory.EnumerateFiles($"{Path.GetFileName(cachePath)}{PartialSuffix}-*"))
            {
                if (DateTime.UtcNow - file.LastWriteTimeUtc > TimeSpan.FromHours(1))
                {
                    TryDelete(file.FullName);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogDebug(ex, "Abandoned transfers beside {Path} could not be listed", cachePath);
        }
    }

    /// <summary>Whether an address served something other than what the vendor released.</summary>
    private static bool IsNotTheVendorsFile(Problem problem) =>
        problem.Code is ProblemCodes.RepositoryHashMismatch or ProblemCodes.RepositorySignatureInvalid;

    /// <summary>Whether a failure belongs to this machine rather than to the address.</summary>
    private static bool IsLocalFailure(Problem problem) =>
        problem.Code is ProblemCodes.RepositoryCacheWriteFailed or ProblemCodes.RepositoryUnsupportedAlgorithm;

    /// <summary>
    /// Verifies an already-cached file, or reports why it will not be served.
    /// </summary>
    /// <remarks>
    /// A cached file that fails verification ends the retrieval; it never falls through to
    /// the network. Downloading over it would turn a planted or corrupt file into a silent
    /// cache miss, and nobody would ever learn that something under the cache root did not
    /// match what the shipped index says it must be (§12.6).
    /// </remarks>
    private async Task<OperationResult<RetrievedArtifact>> ServeFromCacheAsync(
        string cachePath,
        ArtifactIntegrity integrity,
        string component,
        IProgress<RetrievalProgress>? progress,
        CancellationToken cancellationToken)
    {
        var verification = await VerifyAsync(cachePath, integrity, component, progress, cancellationToken)
            .ConfigureAwait(false);

        if (verification.IsSuccess && verification.Value is not null)
        {
            _log.LogInformation("Artifact {Reference} served from the local cache", integrity.Reference);

            return OperationResult<RetrievedArtifact>.Success(new RetrievedArtifact
            {
                LocalPath = cachePath,
                Hash = verification.Value,

                // True only here. The distinction explains an installation that finished
                // suspiciously fast, and a cache that is never reported as hit is a cache
                // that is not working.
                FromCache = true,
            });
        }

        if (verification.IsCancelled)
        {
            return OperationResult<RetrievedArtifact>.Cancelled();
        }

        _log.LogError("Cached artifact {Path} failed verification and is being discarded", cachePath);

        // Removed rather than kept. Kept, it would fail identically on every future run
        // while looking like a valid download to anyone inspecting the directory.
        TryDelete(cachePath);

        return OperationResult<RetrievedArtifact>.Failure([.. verification.Problems]);
    }

    /// <summary>Fetches the artifact into a partial file, verifies it, then publishes it to the cache.</summary>
    /// <remarks>
    /// The move into place is the last step, so the cache only ever contains files that
    /// have already matched the index. Verifying in place, after the file was written
    /// under its final name, would leave a window in which a rejected artifact is exactly
    /// what the next run treats as a cache hit.
    /// </remarks>
    private async Task<OperationResult<RetrievedArtifact>> DownloadAndVerifyAsync(
        Uri location,
        string cachePath,
        ArtifactIntegrity integrity,
        string component,
        IDownload tracked,
        IProgress<RetrievalProgress>? progress,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(cachePath);

        try
        {
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogError(ex, "The cache directory {Directory} could not be created", directory);

            return OperationResult<RetrievedArtifact>.Failure(Problem.Error(
                ProblemCodes.RepositoryCacheWriteFailed,
                component: component,
                detail: ex.Message));
        }

        // Unique per attempt, so two retrievals of the same artifact cannot write into one
        // another's file and produce a hash mismatch neither download deserved.
        var partialPath = $"{cachePath}{PartialSuffix}-{Guid.NewGuid():N}";

        var download = await DownloadAsync(
            location, partialPath, integrity, component, tracked, progress, cancellationToken).ConfigureAwait(false);

        if (!download.IsSuccess)
        {
            TryDelete(partialPath);

            return download.IsCancelled
                ? OperationResult<RetrievedArtifact>.Cancelled()
                : OperationResult<RetrievedArtifact>.Failure([.. download.Problems]);
        }

        tracked.Checking();

        var verification = await VerifyAsync(partialPath, integrity, component, progress, cancellationToken)
            .ConfigureAwait(false);

        if (!verification.IsSuccess || verification.Value is null)
        {
            // The bytes are discarded, not quarantined under the cache root. §12.5 rule 3
            // forbids using an unverified artifact, and the cheapest way to be sure it is
            // never used is for it not to exist.
            TryDelete(partialPath);

            return verification.IsCancelled
                ? OperationResult<RetrievedArtifact>.Cancelled()
                : OperationResult<RetrievedArtifact>.Failure([.. verification.Problems]);
        }

        try
        {
            File.Move(partialPath, cachePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(partialPath);
            _log.LogError(ex, "The verified artifact could not be published to {Path}", cachePath);

            return OperationResult<RetrievedArtifact>.Failure(Problem.Error(
                ProblemCodes.RepositoryCacheWriteFailed,
                component: component,
                detail: ex.Message));
        }

        _log.LogInformation(
            "Artifact {Reference} retrieved from {Location} and verified", integrity.Reference, location);

        return OperationResult<RetrievedArtifact>.Success(new RetrievedArtifact
        {
            LocalPath = cachePath,
            Hash = verification.Value,
            FromCache = false,
        });
    }

    /// <summary>Streams the response body into <paramref name="partialPath"/>, reporting progress.</summary>
    /// <remarks>
    /// Streamed rather than buffered in memory: an artifact is hundreds of megabytes, and
    /// a response read into a byte array is a failure mode that only appears on the
    /// largest, least frequently tested Package.
    /// </remarks>
    private async Task<OperationResult> DownloadAsync(
        Uri location,
        string partialPath,
        ArtifactIntegrity integrity,
        string component,
        IDownload tracked,
        IProgress<RetrievalProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var stalled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stalled.CancelAfter(_stallLimit);

        try
        {
            // A connection for each file. One provider's server answers the first request on a
            // connection and garbles the next (xdebug.org, 2026-12-23), so the second download
            // failed, or whatever else was read from it.
            HttpRequestMessage Ask()
            {
                var message = new HttpRequestMessage(HttpMethod.Get, location);
                message.Headers.ConnectionClose = true;

                return message;
            }

            using var request = Ask();

            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stalled.Token)
                .ConfigureAwait(false);

            // The transport is re-checked on the response, not only on the request. The
            // framework refuses to follow an HTTPS-to-HTTP redirect, and this makes that
            // guarantee something this class states rather than something it inherits: a
            // handler configured elsewhere cannot quietly reintroduce the downgrade.
            var served = response.RequestMessage?.RequestUri;

            if (served is not null && !served.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                _log.LogError("The distribution point redirected to a non-HTTPS location");

                return OperationResult.Failure(Problem.Error(
                    ProblemCodes.RepositoryTransportInsecure,
                    component: component,
                    detail: $"The response was served over '{served.Scheme}'."));
            }

            if (!response.IsSuccessStatusCode)
            {
                _log.LogError(
                    "The distribution point answered {Status} for {Location}",
                    (int)response.StatusCode, location);

                return OperationResult.Failure(Problem.Error(
                    ProblemCodes.RepositoryRetrievalFailed,
                    component: component,
                    detail: $"HTTP {(int)response.StatusCode} for {location}."));
            }

            // A withdrawn file is sometimes answered with 200 and a web page.
            if (response.Content.Headers.ContentType?.MediaType is "text/html")
            {
                _log.LogError("The distribution point answered with a web page for {Location}", location);

                return OperationResult.Failure(Problem.Error(
                    ProblemCodes.RepositoryRetrievalFailed,
                    component: component,
                    detail: $"A web page was served instead of the file for {location}."));
            }

            var total = response.Content.Headers.ContentLength;

            // The address asked and not the one it led to, which is long and can carry a signature.
            tracked.From(location, total ?? integrity.SizeInBytes);

            // Refused before the transfer: the bytes could not verify, and downloading them
            // first would delay the next address by the length of a whole archive.
            if (integrity.SizeInBytes is { } expected && total is { } announced && announced != expected)
            {
                _log.LogError(
                    "{Location} announces {Actual} bytes; the index records {Expected}",
                    location, announced, expected);

                return OperationResult.Failure(Problem.Error(
                    ProblemCodes.RepositorySizeMismatch,
                    component: component,
                    detail: $"Expected {expected} bytes, {location} announces {announced}."));
            }

            await using var source = await PausableContent
                .OpenAsync(_http, Ask, response, tracked, _stallLimit, stalled.Token)
                .ConfigureAwait(false);

            await using var target = new FileStream(
                partialPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                TransferBufferSize, useAsync: true);

            var buffer = new byte[TransferBufferSize];
            long received = 0;

            while (true)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    // Reported as cancellation before the file is completed, so the caller
                    // never sees a half-written artifact described as a failed download.
                    return OperationResult.Cancelled();
                }

                int read;

                try
                {
                    read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                }
                catch (IOException ex)
                {
                    // Caught here so that a dropped connection is not reported below as a
                    // file this machine could not write.
                    _log.LogError(ex, "The transfer from {Location} was interrupted", location);

                    return OperationResult.Failure(Problem.Error(
                        ProblemCodes.RepositoryRetrievalFailed,
                        component: component,
                        detail: ex.Message));
                }

                if (read == 0)
                {
                    break;
                }

                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                received += read;

                // TotalBytes stays null when the server did not say. Reported as null
                // rather than guessed, so the user is not shown a progress bar that is
                // lying about how nearly it is done.
                progress?.Report(new RetrievalProgress { BytesReceived = received, TotalBytes = total });
            }

            // To the disk, not only to Windows: it is checked and given its lasting name next.
            target.Flush(flushToDisk: true);

            return OperationResult.Success();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return OperationResult.Cancelled();
        }
        catch (OperationCanceledException ex)
        {
            // Not the caller's cancellation: the client's own timeout surfaces the same
            // exception type, and reporting it as "the user cancelled" would hide a
            // distribution point that is simply too slow to finish.
            _log.LogError(ex, "The transfer from {Location} timed out", location);

            return OperationResult.Failure(Problem.Error(
                ProblemCodes.RepositoryRetrievalFailed,
                component: component,
                detail: $"{location} sent nothing for {_stallLimit.TotalSeconds:F0} seconds."));
        }
        catch (HttpRequestException ex)
        {
            // A certificate that does not validate lands here. It is reported, and that is
            // the end of it — §12.5 rule 1 has no retry-with-validation-off branch.
            _log.LogError(ex, "The artifact could not be retrieved from {Location}", location);

            return OperationResult.Failure(Problem.Error(
                ProblemCodes.RepositoryRetrievalFailed,
                component: component,
                detail: ex.Message));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogError(ex, "The transfer could not be written to {Path}", partialPath);

            return OperationResult.Failure(Problem.Error(
                ProblemCodes.RepositoryCacheWriteFailed,
                component: component,
                detail: ex.Message));
        }
    }

    /// <summary>Compares a local file with the index entry and answers with the hash it computed.</summary>
    /// <remarks>
    /// The same method serves the cache path and the network path. Two verification
    /// routines would be two chances for one of them to drift into being weaker, and the
    /// weaker one would be the one an attacker only has to reach.
    /// </remarks>
    private async Task<OperationResult<string>> VerifyAsync(
        string path,
        ArtifactIntegrity integrity,
        string component,
        IProgress<RetrievalProgress>? progress,
        CancellationToken cancellationToken)
    {
        long length;

        try
        {
            length = new FileInfo(path).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult<string>.Failure(Problem.Error(
                ProblemCodes.RepositoryRetrievalFailed,
                component: component,
                detail: ex.Message));
        }

        // Before hashing, because it is the cheap check and because it names the actual
        // accident. A truncated transfer or an error page saved under an archive's name
        // is reported as a size mismatch instead of as a digest that says nothing about
        // why it differs.
        if (integrity.SizeInBytes is { } expectedSize && length != expectedSize)
        {
            _log.LogError(
                "Artifact {Reference} is {Actual} bytes; the index records {Expected}",
                integrity.Reference, length, expectedSize);

            return OperationResult<string>.Failure(Problem.Error(
                ProblemCodes.RepositorySizeMismatch,
                component: component,
                detail: $"Expected {expectedSize} bytes, found {length}."));
        }

        // A separate reported phase because hashing a large archive is separately slow,
        // and a transfer that appears finished while the application is still working
        // looks like a hang.
        progress?.Report(new RetrievalProgress
        {
            BytesReceived = length,
            TotalBytes = length,
            Verifying = true,
        });

        string actual;

        try
        {
            await using var stream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.Read,
                TransferBufferSize, useAsync: true);

            var digest = await ComputeAsync(integrity.Algorithm, stream, cancellationToken)
                .ConfigureAwait(false);

            if (digest is null)
            {
                return OperationResult<string>.Failure(Problem.Error(
                    ProblemCodes.RepositoryUnsupportedAlgorithm,
                    component: component,
                    detail: $"Entry '{integrity.Reference}' names algorithm '{integrity.Algorithm}'."));
            }

            actual = Convert.ToHexString(digest).ToLowerInvariant();
        }
        catch (OperationCanceledException)
        {
            return OperationResult<string>.Cancelled();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult<string>.Failure(Problem.Error(
                ProblemCodes.RepositoryRetrievalFailed,
                component: component,
                detail: ex.Message));
        }

        if (integrity.Hash is null && integrity.Signature is null)
        {
            _log.LogError("Integrity entry {Reference} gives nothing to verify against", integrity.Reference);

            return OperationResult<string>.Failure(Problem.Error(
                ProblemCodes.RepositoryIntegrityEntryInvalid,
                component: component,
                detail: "The entry holds neither a digest nor a signature."));
        }

        if (integrity.Hash is not null &&
            !string.Equals(actual, integrity.Hash, StringComparison.OrdinalIgnoreCase))
        {
            _log.LogError(
                "Artifact {Reference} hashed to {Actual}; the index records {Expected}",
                integrity.Reference, actual, integrity.Hash);

            return OperationResult<string>.Failure(Problem.Error(
                ProblemCodes.RepositoryHashMismatch,
                component: component,
                detail: $"Expected {integrity.Hash}, computed {actual}."));
        }

        if (integrity.Signature is { } signature &&
            await RefuseUnsignedAsync(path, signature, integrity.Reference, component, cancellationToken)
                .ConfigureAwait(false) is { } refusal)
        {
            return refusal;
        }

        return OperationResult<string>.Success(actual);
    }

    /// <summary>Answers with the refusal when the vendor did not sign these bytes, or null when it did.</summary>
    private async Task<OperationResult<string>?> RefuseUnsignedAsync(
        string path,
        ArtifactSignature signature,
        string reference,
        string component,
        CancellationToken cancellationToken)
    {
        string detail;

        try
        {
            await using var stream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.Read,
                TransferBufferSize, useAsync: true);

            if (await OpenPgpSignature.VerifyAsync(stream, signature, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            detail = $"The signature does not verify against key {signature.Fingerprint}.";
        }
        catch (OperationCanceledException)
        {
            return OperationResult<string>.Cancelled();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                       or CryptographicException or OverflowException)
        {
            detail = ex.Message;
        }

        _log.LogError("Artifact {Reference} is not signed by its vendor: {Detail}", reference, detail);

        return OperationResult<string>.Failure(Problem.Error(
            ProblemCodes.RepositorySignatureInvalid,
            component: component,
            detail: detail));
    }

    /// <summary>Computes the digest named by the entry, or nothing when it is not implemented.</summary>
    private static async Task<byte[]?> ComputeAsync(
        string algorithm,
        Stream stream,
        CancellationToken cancellationToken)
    {
        var normalized = Normalize(algorithm);

        if (normalized == "sha256")
        {
            return await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        }

        if (normalized == "sha512")
        {
            return await SHA512.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        }

        // No default digest. An unrecognized name produces nothing to compare, which is
        // refused upstream — falling back to a fixed algorithm would compare a SHA-512
        // entry against a SHA-256 computation and call the vendor's file wrong.
        return null;
    }

    /// <summary>Whether this build can compute the named digest.</summary>
    private static bool IsSupportedAlgorithm(string algorithm) =>
        Normalize(algorithm) is "sha256" or "sha512";

    /// <summary>Reduces an algorithm name to the form this build matches on.</summary>
    /// <remarks>
    /// Case and hyphens only. "SHA-256" and "sha256" are the same algorithm written two
    /// ways, and refusing one of them would be a failure the operator cannot diagnose;
    /// anything beyond that is a different algorithm and is refused.
    /// </remarks>
    private static string Normalize(string algorithm) =>
        algorithm.Replace("-", string.Empty, StringComparison.Ordinal).Trim().ToLowerInvariant();

    /// <summary>Parses the declared location and refuses anything but absolute HTTPS.</summary>
    /// <remarks>
    /// A plain-HTTP location is refused and named, never upgraded (CR-6). Upgrading it
    /// would leave the declaration saying <c>http</c> forever, and the next artifact added
    /// under the same distribution point would inherit the mistake unnoticed.
    /// </remarks>
    private bool TryResolveLocation(
        string location,
        string component,
        out Uri resolved,
        out Problem problem)
    {
        if (!Uri.TryCreate(location, UriKind.Absolute, out var uri))
        {
            _log.LogError("The declared location is not an absolute URI");

            resolved = null!;
            problem = Problem.Error(
                ProblemCodes.RepositoryLocationInvalid,
                component: component,
                detail: $"'{location}' is not an absolute URI.");

            return false;
        }

        if (!uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            _log.LogError("The declared location uses {Scheme}, which is refused", uri.Scheme);

            resolved = null!;
            problem = Problem.Error(
                ProblemCodes.RepositoryLocationNotHttps,
                component: component,

                // The offending location is named, because the fix is an edit to a
                // declaration and a report that does not say which one is unactionable.
                detail: $"'{location}' names transport '{uri.Scheme}'; only HTTPS is accepted.");

            return false;
        }

        resolved = uri;
        problem = null!;

        return true;
    }

    /// <summary>Asks the cache where this artifact belongs, and reports a refusal.</summary>
    /// <remarks>
    /// <para>
    /// The layout is not composed here, and that is what this method is now for: turning
    /// the cache's refusal into the reported condition the caller expects. The Package
    /// identifier, the version and the file name all come from outside this process, and
    /// the check that they cannot leave the cache root lives with the code that decides
    /// what the root is — a copy of that check here would be the copy that stops matching.
    /// </para>
    /// <para>
    /// The refusal is reported and never worked around. A path that escapes the root is a
    /// condition to name, not one to sanitize into something that happens to fit.
    /// </para>
    /// </remarks>
    private bool TryResolveCachePath(
        ArtifactRequest request,
        string component,
        out string cachePath,
        out Problem problem)
    {
        if (_cache.TryResolvePath(
                request.PackageId, request.Version, request.Location,
                out var resolved, out var rejection) &&
            resolved is not null)
        {
            cachePath = resolved;
            problem = null!;

            return true;
        }

        _log.LogError("The cache path for {Component} was refused: {Reason}", component, rejection);

        cachePath = null!;

        // The reason travels as Detail, for the log. The code is what reaches the
        // presentation layer, because a translator cannot be handed a sentence about a
        // path (§17.3 rule 5).
        problem = Problem.Error(
            ProblemCodes.RepositoryCachePathRejected,
            component: component,
            detail: rejection);

        return false;
    }

    /// <summary>Removes a file that must not survive this call.</summary>
    /// <remarks>
    /// Best effort, and never escalated: the operation being reported already failed, and
    /// a second failure on top of it would replace a diagnosis the user can act on with
    /// one they cannot. The failed removal is still logged, because a partial file nobody
    /// knows about is the next run's unexplained mismatch.
    /// </remarks>
    private void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "The file {Path} could not be removed", path);
        }
    }
}
