using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>
/// An <see cref="IInstallationRemover"/> that deletes nothing and reports whatever the
/// test asked it to.
/// </summary>
/// <remarks>
/// The real deletion is verified against a real file system in
/// <c>InstallationRemoverTests</c>. What the module tests need is the ability to make the
/// deletion fail or retain something on demand, which no real file system offers reliably.
/// </remarks>
internal sealed class FakeInstallationRemover : IInstallationRemover
{
    /// <summary>Records passed to <see cref="DeleteAsync"/>, in order.</summary>
    public List<InstallationRecord> Deleted { get; } = [];

    /// <summary>What to retain. Empty by default, so removal is total.</summary>
    public IReadOnlyList<RetainedPath> Retained { get; set; } = [];

    /// <summary>When set, the deletion reports this problem and deletes nothing.</summary>
    public Problem? Fails { get; set; }

    /// <summary>Runs once the files are gone, for arranging a Stop at that moment.</summary>
    public Action? OnDeleted { get; set; }

    /// <summary>Whether something was at the place before the installation.</summary>
    public bool IsThere { get; set; }

    public bool HasRoot(InstallationRecord record) => IsThere;

    public Task<RemovalOutcome> DeleteAsync(
        InstallationRecord record,
        CancellationToken cancellationToken = default)
    {
        // The real one looks at it before each path the record lists.
        if (record.CreatedPaths.Count > 0 && cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<RemovalOutcome>(cancellationToken);
        }

        Deleted.Add(record);
        OnDeleted?.Invoke();

        return Task.FromResult(new RemovalOutcome
        {
            Deleted = Fails is null ? [.. record.CreatedPaths] : [],
            Retained = Retained,
            Problems = Fails is null ? [] : [Fails],
        });
    }
}
