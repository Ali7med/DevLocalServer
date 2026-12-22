using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>Finds and installs a newer release of this application itself (CR-52).</summary>
public interface IApplicationUpdater
{
    /// <summary>The newest published release, or a null value when this one is current.</summary>
    Task<OperationResult<ApplicationUpdate?>> CheckAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Downloads a release, verifies that its publisher signed it, and starts its installer. The
    /// installer closes this application, replaces it and opens it again.
    /// </summary>
    /// <param name="update">What <see cref="CheckAsync"/> answered.</param>
    /// <param name="progress">Receives the downloaded share, from 0 to 1.</param>
    /// <param name="cancellationToken">Abandons the download. Nothing has changed by then.</param>
    Task<OperationResult> InstallAsync(
        ApplicationUpdate update,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);
}

/// <summary>A release newer than the running application.</summary>
public sealed record ApplicationUpdate
{
    public required Version Version { get; init; }

    /// <summary>The release's own page, for reading about it or installing it by hand.</summary>
    public required Uri Page { get; init; }

    /// <summary>The installer, or null when the release carries none this copy could use.</summary>
    public Uri? Installer { get; init; }

    /// <summary>The publisher's signature over <see cref="Installer"/>.</summary>
    public Uri? Signature { get; init; }

    public long Size { get; init; }

    /// <summary>
    /// Whether <see cref="IApplicationUpdater.InstallAsync"/> can do it. False for a release
    /// without a signed installer, and for a copy that was not installed by one.
    /// </summary>
    public bool CanInstall => Installer is not null && Signature is not null;
}
