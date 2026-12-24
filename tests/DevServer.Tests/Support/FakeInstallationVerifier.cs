using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Tests.Support;

/// <summary>
/// An <see cref="IInstallationVerifier"/> that reports whatever the test declared missing.
/// </summary>
/// <remarks>
/// Defaults to reporting nothing missing, so a test that cares about the repair steps does
/// not have to describe a healthy installation in order to say so.
/// </remarks>
internal sealed class FakeInstallationVerifier : IInstallationVerifier
{
    /// <summary>Records passed to <see cref="MissingPathsAsync"/>, in order.</summary>
    public List<InstallationRecord> Verified { get; } = [];

    /// <summary>Paths to report as still missing, relative to the versioned root.</summary>
    public IReadOnlyList<string> Missing { get; set; } = [];

    public Task<IReadOnlyList<string>> MissingPathsAsync(
        InstallationRecord record,
        CancellationToken cancellationToken = default)
    {
        if (record.CreatedPaths.Count > 0 && cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<IReadOnlyList<string>>(cancellationToken);
        }

        Verified.Add(record);

        return Task.FromResult(Missing);
    }
}
