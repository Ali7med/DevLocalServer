using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>
/// The machine search path, without a consent prompt or a second process.
/// </summary>
/// <remarks>
/// <para>
/// The real one launches an elevated helper, so a test that used it would raise a UAC
/// prompt per run and edit the developer's own machine. Neither is something a suite may
/// do.
/// </para>
/// <para>
/// <see cref="Declined"/> exists because refusing elevation is an ordinary outcome that
/// CR-13 revision 2 requires to be handled — the package stays installed and the shadowing
/// stays reported — and a double that could only succeed would leave that path untested.
/// </para>
/// </remarks>
internal sealed class FakeMachinePathRegistry : IMachinePathRegistry
{
    private readonly List<string> _entries = [];

    /// <summary>Every directory the double believes is on the machine path.</summary>
    public IReadOnlyList<string> Entries => _entries;

    /// <summary>Every directory a registration was attempted for, in order.</summary>
    public List<string> Registrations { get; } = [];

    /// <summary>When true, every write answers as though the prompt was dismissed.</summary>
    public bool Declined { get; init; }

    public bool Contains(string directory) =>
        _entries.Contains(directory, StringComparer.OrdinalIgnoreCase);

    public Task<OperationResult> RegisterAsync(string directory, CancellationToken cancellationToken = default)
    {
        Registrations.Add(directory);

        if (Declined)
        {
            return Task.FromResult(OperationResult.Failure(
                Problem.Warning(ProblemCodes.ElevationDeclined, directory)));
        }

        _entries.Insert(0, directory);

        return Task.FromResult(OperationResult.Success());
    }

    public Task<OperationResult> RemoveAsync(string directory, CancellationToken cancellationToken = default)
    {
        if (Declined)
        {
            return Task.FromResult(OperationResult.Failure(
                Problem.Warning(ProblemCodes.ElevationDeclined, directory)));
        }

        _entries.RemoveAll(entry => string.Equals(entry, directory, StringComparison.OrdinalIgnoreCase));

        return Task.FromResult(OperationResult.Success());
    }
}
