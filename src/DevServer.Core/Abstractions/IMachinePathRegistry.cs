using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Puts a directory on the machine-wide search path, through an elevated helper.
/// </summary>
/// <remarks>
/// <para>
/// CR-13 revision 2 and CR-32. The user block cannot outrank the machine block — Windows
/// reads the machine one first — so this is the only contract that can make an installed
/// version the one a shell actually runs when a machine-wide copy of the same tool exists.
/// </para>
/// <para>
/// <b>Every call may raise a consent prompt and every call may be refused.</b> That is not
/// an error path bolted on: a user declining elevation is an ordinary outcome and is
/// reported as its own condition, so the caller can say "installed, and your shell will
/// still run the other one" rather than "failed".
/// </para>
/// <para>
/// Separate from <see cref="IUserPathRegistry"/> rather than a flag on it, because the two
/// differ in everything that matters — one is a silent write to the user's own hive, the
/// other is a second process, a prompt, and a privilege boundary. A caller has to choose
/// deliberately between them, and one contract with a boolean would let that choice be made
/// by accident.
/// </para>
/// </remarks>
public interface IMachinePathRegistry
{
    /// <summary>Whether the machine block already resolves this directory.</summary>
    /// <remarks>
    /// Reading needs no privilege, so this never prompts. Asked before offering the action,
    /// so a user is not shown an elevation prompt for a change that would do nothing.
    /// </remarks>
    bool Contains(string directory);

    /// <summary>
    /// Puts the directory at the front of the machine block, asking for elevation.
    /// </summary>
    /// <remarks>
    /// Front, and here front means first: nothing on a Windows search path precedes the
    /// machine block. This is the operation CR-32 says the user's own path could never
    /// perform.
    /// </remarks>
    Task<OperationResult> RegisterAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>Takes the directory off the machine block, asking for elevation.</summary>
    Task<OperationResult> RemoveAsync(string directory, CancellationToken cancellationToken = default);
}
