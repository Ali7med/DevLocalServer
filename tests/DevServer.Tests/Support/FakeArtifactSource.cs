using System.Security.Cryptography;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using DevServer.Infrastructure.Repository;

namespace DevServer.Tests.Support;

/// <summary>
/// An in-memory artifact source that records what it was asked for and can be told to
/// fail or to answer from the cache.
/// </summary>
/// <remarks>
/// <para>
/// Exists so that a workflow test can assert <em>which</em> artifact was requested without
/// a socket, a certificate or a temporary web server. The behaviour under test at that
/// level is the order of the steps around retrieval, not how bytes reach a disk.
/// </para>
/// <para>
/// It promises no more than the realization does: every artifact it hands back has a hash,
/// and that hash is the real digest of the bytes it wrote. A double that returned a
/// made-up hash would let a workflow that re-checks the artifact pass here and fail on a
/// real machine — which is the one failure a double must never hide (C45).
/// </para>
/// <para>
/// Nothing here is static. Static state would let one test's requests appear in the next
/// test's <see cref="Requests"/>, and that leak looks exactly like the caching behaviour a
/// reader would then conclude the source has.
/// </para>
/// </remarks>
internal sealed class FakeArtifactSource : IArtifactSource
{
    private readonly List<ArtifactRequest> _requests = [];

    /// <summary>When true, every retrieval is reported as failed and nothing is produced.</summary>
    /// <remarks>
    /// Reported with the code the realization reports, so a caller that branches on the
    /// code is exercised here rather than only on a machine with no network.
    /// </remarks>
    public bool Fails { get; init; }

    /// <summary>When true, retrievals are reported as answered from the local cache.</summary>
    /// <remarks>
    /// A switch rather than a second class, because the guarantee is identical on both
    /// paths: §12.6 verifies a cache hit against the same index as a download. Only the
    /// reported origin differs.
    /// </remarks>
    public bool ServesFromCache { get; init; }

    /// <summary>Whether the user stops every retrieval, without the caller's token.</summary>
    public bool IsStopped { get; init; }

    /// <summary>Where the artifacts this source reports are said to live.</summary>
    /// <remarks>
    /// Defaults under the system temporary directory. No machine-specific path is written
    /// down anywhere: a test that hard-codes one passes on the machine it was written on
    /// and nowhere else.
    /// </remarks>
    public string ArtifactDirectory { get; init; } =
        Path.Combine(Path.GetTempPath(), "DevServer.Tests", "artifacts");

    /// <summary>When true, the reported file is actually written to disk.</summary>
    /// <remarks>
    /// Off by default so most tests need no file system at all. Switched on for a caller
    /// that opens what it was handed — a caller given a path to a file that does not exist
    /// fails for a reason that has nothing to do with what is being tested.
    /// </remarks>
    public bool CreateArtifactFile { get; init; }

    /// <summary>Every request, in the order it was made.</summary>
    public IReadOnlyList<ArtifactRequest> Requests => _requests;

    /// <summary>The most recent request, or null when none was made.</summary>
    public ArtifactRequest? LastRequest => _requests.Count > 0 ? _requests[^1] : null;

    /// <summary>Records the request and answers as configured.</summary>
    public Task<OperationResult<RetrievedArtifact>> RetrieveAsync(
        ArtifactRequest request,
        IProgress<RetrievalProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        _requests.Add(request);

        if (IsStopped || cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(OperationResult<RetrievedArtifact>.Cancelled());
        }

        if (Fails)
        {
            return Task.FromResult(OperationResult<RetrievedArtifact>.Failure(Problem.Error(
                ProblemCodes.RepositoryRetrievalFailed,
                component: request.PackageId.Value,
                detail: $"The fake was configured to fail for '{request.IntegrityReference}'.")));
        }

        // The content is derived from the reference, so two artifacts never share a hash
        // and the hash always describes what was actually written.
        var content = Encoding.UTF8.GetBytes(request.IntegrityReference);
        var path = Path.Combine(ArtifactDirectory, FileNameFor(request));

        if (CreateArtifactFile)
        {
            Directory.CreateDirectory(ArtifactDirectory);
            File.WriteAllBytes(path, content);
        }

        progress?.Report(new RetrievalProgress
        {
            BytesReceived = content.Length,
            TotalBytes = content.Length,
        });

        // The verifying phase is reported here too. A caller that shows a progress bar
        // has to survive a report arriving after the transfer looks complete, and a double
        // that never sends one lets that defect through.
        progress?.Report(new RetrievalProgress
        {
            BytesReceived = content.Length,
            TotalBytes = content.Length,
            Verifying = true,
        });

        return Task.FromResult(OperationResult<RetrievedArtifact>.Success(new RetrievedArtifact
        {
            LocalPath = path,
            Hash = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant(),
            FromCache = ServesFromCache,
        }));
    }

    /// <summary>The file name this request would land under.</summary>
    private static string FileNameFor(ArtifactRequest request)
    {
        var name = Uri.TryCreate(request.Location, UriKind.Absolute, out var uri)
            ? Path.GetFileName(uri.LocalPath)
            : Path.GetFileName(request.Location);

        return string.IsNullOrWhiteSpace(name)
            ? $"{request.PackageId.Value}-{request.Version}"
            : name;
    }
}
