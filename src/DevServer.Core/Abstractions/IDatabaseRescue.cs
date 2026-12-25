using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Brings the databases of a server back that does not start because its files are damaged, as after a power cut (CR-108).
/// </summary>
/// <remarks>
/// Copying the files of a new installation over the damaged ones, which is what people do, loses the accounts on one kind
/// of server and every table on another. So nothing is copied over anything: the damaged files stay as they are, a copy of
/// them is opened in the server's own careful ways, and what can be read there goes into a new set of files.
/// </remarks>
public interface IDatabaseRescue
{
    /// <summary>Whether what the server said when it did not start is about damaged files.</summary>
    Task<bool> IsDamagedAsync(ServiceSubject service, CancellationToken cancellationToken = default);

    /// <summary>Does it, and starts the server. When nothing can be read, or it does not end well, everything is as before.</summary>
    Task<OperationResult<DatabasesRescued>> RescueAsync(
        ServiceSubject service, IProgress<DatabaseRescueStage>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>Puts the files back that were moved by one that was cut off, because the computer or this application ended.</summary>
    Task UndoUnfinishedAsync(CancellationToken cancellationToken = default);
}

public enum DatabaseRescueStage
{
    Copying,
    Reading,
    Filling,
}

/// <summary>What came of it.</summary>
/// <param name="Whole">Databases that are back.</param>
/// <param name="Parts">Databases that are back without some tables.</param>
/// <param name="Lost">Databases nothing could be read of.</param>
/// <param name="Folder">Where the damaged files are. Nothing here ever deletes them.</param>
public sealed record DatabasesRescued(
    IReadOnlyList<string> Whole, IReadOnlyList<RescuedPart> Parts, IReadOnlyList<string> Lost, string Folder)
{
    /// <summary>Whether procedures and accounts could not be read, because the server's own tables were damaged.</summary>
    public bool WithoutExtras { get; init; }
}

public sealed record RescuedPart(string Database, IReadOnlyList<string> LostTables);
