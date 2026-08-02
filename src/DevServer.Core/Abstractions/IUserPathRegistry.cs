using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Puts a directory on the user's own executable search path, and takes it off again.
/// </summary>
/// <remarks>
/// <para>
/// CR-30's second half. Installing a shared tool where the user can reach it is only half
/// the requirement — a developer types its name into a shell, and nothing resolves until
/// its directory is on the search path.
/// </para>
/// <para>
/// <b>The user's path, never the machine's.</b> CR-13 refused elevation and names
/// <c>HKEY_CURRENT_USER</c> as within the boundary; the machine-wide path is outside it.
/// This costs nothing in practice — a shell composes its search path from both, so the
/// user's own entries are read either way — and it means every change here is one the user
/// could undo themselves without an administrator.
/// </para>
/// <para>
/// An outward capability (`14` §6.13, Section 8.2 Category A): declared in L3 so a
/// workflow can require it, realized in L1 because the mechanism is the operating
/// system's.
/// </para>
/// </remarks>
public interface IUserPathRegistry
{
    /// <summary>Whether the directory is already on the user's search path.</summary>
    /// <remarks>
    /// Asked before registering rather than inferred from a previous call, because the user
    /// may have added or removed the entry by hand between operations. Compared as a path,
    /// not as text: a trailing separator and a differing case name the same directory, and
    /// treating them as different is how a path accumulates four copies of one entry.
    /// </remarks>
    bool Contains(string directory);

    /// <summary>Adds the directory, if it is not already there.</summary>
    /// <remarks>
    /// <para>
    /// <b>Prepended, not appended.</b> The point of registering it is that this version is
    /// the one that resolves; appending would leave an existing installation ahead of it and
    /// the user would run the old tool while this application reported a successful
    /// installation of the new one.
    /// </para>
    /// <para>
    /// Idempotent. Installing twice, or repairing, must not leave two entries — a search
    /// path that grows by one entry per operation eventually exceeds what the system will
    /// store, and the failure lands on whatever ran next rather than on this application.
    /// </para>
    /// </remarks>
    OperationResult Register(string directory);

    /// <summary>Removes the directory, if it is there.</summary>
    /// <remarks>
    /// Removing an entry that is absent is success, not a failure: the requested state is
    /// the state that holds. A removal that reported failure for an already-clean path
    /// would make a second removal attempt look like a defect.
    /// </remarks>
    OperationResult Remove(string directory);

    /// <summary>
    /// Whether some other directory on the search path answers the same command first.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CR-32. Registering a directory does not make its tools the ones that run: Windows
    /// composes the search path as the machine block and then the user block, so anything
    /// installed machine-wide resolves ahead of everything this application is able to
    /// write. The user's shell then keeps answering with the old version while this
    /// application reports a successful installation of the new one.
    /// </para>
    /// <para>
    /// Answered by comparing what is actually on disk rather than by knowing which tool this
    /// is. The directory's runnable files are matched against the earlier entries by name —
    /// so a Package that ships a command this application has never heard of is covered, and
    /// no per-tool knowledge enters any layer.
    /// </para>
    /// <para>
    /// Null when nothing shadows it, which is the ordinary case and is not an error.
    /// </para>
    /// </remarks>
    ShadowedCommand? Shadowing(string directory);
}

/// <summary>A command that resolves from somewhere else before it resolves from ours.</summary>
/// <param name="Command">The file name both directories carry, as the shell would type it.</param>
/// <param name="ResolvedFrom">The directory that answers first.</param>
/// <param name="IsMachineWide">
/// Whether the winning entry is in the machine block — the case this application cannot fix
/// by writing the user's own path, and the one CR-13 revision 2's helper exists for.
/// </param>
public sealed record ShadowedCommand(string Command, string ResolvedFrom, bool IsMachineWide);
