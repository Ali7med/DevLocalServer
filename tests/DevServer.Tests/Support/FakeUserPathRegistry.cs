using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>
/// The user's search path, held in memory so a test can assert what was put on it.
/// </summary>
/// <remarks>
/// <para>
/// CR-30. The real one writes the user environment block, which is machine state that
/// outlives the test process — a suite that registered real entries would leave the
/// developer's own <c>PATH</c> carrying directories from every run.
/// </para>
/// <para>
/// Records rather than merely accepting: whether a shared installation registered its
/// directory, and whether it did so exactly once across repeated operations, is the
/// behaviour worth asserting.
/// </para>
/// </remarks>
internal sealed class FakeUserPathRegistry : IUserPathRegistry
{
    private readonly List<string> _entries = [];

    /// <summary>Every directory currently on the path, in resolution order.</summary>
    public IReadOnlyList<string> Entries => _entries;

    /// <summary>Every Register call, including ones that changed nothing.</summary>
    /// <remarks>
    /// Kept apart from <see cref="Entries"/> so a test can tell "registered twice, one
    /// entry" from "registered once" — idempotence is a property of the result, and the
    /// call count is what shows the workflow attempted it.
    /// </remarks>
    public List<string> Registrations { get; } = [];

    /// <summary>When set, every write fails with it — the unwritable-path case.</summary>
    public Problem? WriteFailure { get; init; }

    public bool Contains(string directory) =>
        _entries.Contains(directory, StringComparer.OrdinalIgnoreCase);

    public OperationResult Register(string directory)
    {
        Registrations.Add(directory);

        if (WriteFailure is { } failure)
        {
            return OperationResult.Failure(failure);
        }

        _entries.RemoveAll(entry => string.Equals(entry, directory, StringComparison.OrdinalIgnoreCase));
        _entries.Insert(0, directory);

        return OperationResult.Success();
    }

    /// <summary>What the double reports as shadowing a directory. Null shadows nothing.</summary>
    public ShadowedCommand? Shadow { get; init; }

    /// <summary>
    /// Every directory the shadowing question was asked of, in order.
    /// </summary>
    /// <remarks>
    /// Recorded because <em>which</em> directory is asked about is the behaviour, not the
    /// answer. CR-32 is about the installation the shell actually resolves, so a screen
    /// asking about the newest installed version instead would report precedence for a
    /// copy nobody runs — and the reported sentence would look identical either way.
    /// </remarks>
    public List<string> ShadowQueries { get; } = [];

    public ShadowedCommand? Shadowing(string directory)
    {
        ShadowQueries.Add(directory);

        return Shadow;
    }

    public OperationResult Remove(string directory)
    {
        if (WriteFailure is { } failure)
        {
            return OperationResult.Failure(failure);
        }

        _entries.RemoveAll(entry => string.Equals(entry, directory, StringComparison.OrdinalIgnoreCase));

        return OperationResult.Success();
    }
}
