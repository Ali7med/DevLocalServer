using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Everything this application downloads, while it does and afterwards (CR-85). Whoever downloads says so
/// here; whoever shows it looks here, whichever page began it.
/// </summary>
public interface IDownloads
{
    /// <summary>Raised when one begins or ends, on any thread. How far one is has to be asked.</summary>
    event EventHandler? Changed;

    /// <summary>What is being downloaded now, oldest first.</summary>
    IReadOnlyList<DownloadState> Current { get; }

    /// <summary>Says that a download begins. Its own token has to be used, so that it can be stopped from here.</summary>
    IDownload Begin(DownloadSubject subject, CancellationToken cancellationToken = default);

    /// <summary>Stops one. Nothing happens when it is over already.</summary>
    void Stop(Guid id);

    /// <summary>The earlier ones, newest first.</summary>
    Task<OperationResult<IReadOnlyList<DownloadRecord>>> EarlierAsync(CancellationToken cancellationToken = default);

    /// <summary>Empties the list of earlier ones. The files stay.</summary>
    Task<OperationResult> ForgetAsync(CancellationToken cancellationToken = default);
}

/// <summary>One download, held by whoever does it. Disposed without an end, it counts as failed.</summary>
public interface IDownload : IAsyncDisposable
{
    /// <summary>Cancelled by the caller's own token, or by <see cref="IDownloads.Stop"/>.</summary>
    CancellationToken Token { get; }

    /// <summary>It comes from here now, from its first byte. Said again when another address is tried.</summary>
    void From(Uri address, long? totalBytes);

    void Received(int bytes);

    /// <summary>Every byte is here, and is being compared with what the provider published.</summary>
    void Checking();

    Task EndAsync(DownloadOutcome outcome, string? problemCode = null);
}

/// <summary>What is downloaded.</summary>
/// <param name="Name">Its Package's identifier, or a name of its own.</param>
/// <param name="Version">Null when nobody knows it before it is here.</param>
/// <param name="Package">Null for what is not a Package.</param>
public sealed record DownloadSubject(string Name, string? Version = null, PackageId? Package = null);

/// <summary>How one download is getting on, at the moment it was asked.</summary>
public sealed record DownloadState
{
    public required Guid Id { get; init; }

    public required DownloadSubject Subject { get; init; }

    /// <summary>Null until an address is asked.</summary>
    public Uri? Address { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public long BytesReceived { get; init; }

    /// <summary>Null when the server did not say.</summary>
    public long? TotalBytes { get; init; }

    public bool IsChecking { get; init; }

    /// <summary>The bytes of each whole second, oldest first, of the last two minutes.</summary>
    public IReadOnlyList<long> Rates { get; init; } = [];

    /// <summary>Bytes a second now.</summary>
    public long Rate { get; init; }

    /// <summary>The best whole second, also of before the last two minutes.</summary>
    public long HighestRate { get; init; }

    /// <summary>Bytes a second since it began.</summary>
    public long AverageRate { get; init; }
}

public enum DownloadOutcome
{
    Completed,
    Stopped,
    Failed,
}

/// <summary>A download that is over.</summary>
public sealed record DownloadRecord
{
    public required Guid Id { get; init; }

    public required DownloadSubject Subject { get; init; }

    /// <summary>Null when no address was reached.</summary>
    public Uri? Address { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>How long the bytes took, without checking them.</summary>
    public required TimeSpan Took { get; init; }

    public required long BytesReceived { get; init; }

    public long? TotalBytes { get; init; }

    public required DownloadOutcome Outcome { get; init; }

    /// <summary>Why, when it failed.</summary>
    public string? ProblemCode { get; init; }
}

/// <summary>Keeps the downloads that are over.</summary>
public interface IDownloadHistory
{
    Task<OperationResult> AddAsync(DownloadRecord record, CancellationToken cancellationToken = default);

    Task<OperationResult<IReadOnlyList<DownloadRecord>>> ReadAsync(CancellationToken cancellationToken = default);

    Task<OperationResult> ClearAsync(CancellationToken cancellationToken = default);
}
