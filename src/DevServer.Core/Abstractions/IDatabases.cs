using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>The databases inside the installed database servers (CR-65).</summary>
public interface IDatabases
{
    /// <summary>Every installed version of every database Package.</summary>
    Task<IReadOnlyList<DatabaseServer>> ServersAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The servers the user added (CR-109). Apart from the others: nothing that is done by itself, such as making a project,
    /// may choose one of them.
    /// </summary>
    Task<IReadOnlyList<DatabaseServer>> AddedAsync(CancellationToken cancellationToken = default);

    /// <summary>The kinds of server one can be added for, also those whose programs are not installed yet.</summary>
    Task<IReadOnlyList<DatabaseKind>> KindsAsync(CancellationToken cancellationToken = default);

    /// <summary>Signs in as a connection says, before it is saved, and lists the databases.</summary>
    /// <param name="server">The installed server it is for, or null for an added one.</param>
    Task<OperationResult<IReadOnlyList<string>>> TryAsync(
        DatabaseConnection connection, DatabaseServer? server, CancellationToken cancellationToken = default);

    /// <summary>One of them, installed or added, or null when it is not there or holds no databases.</summary>
    Task<DatabaseServer?> ServerAsync(PackageId package, string version, CancellationToken cancellationToken = default);

    /// <summary>The databases the user made, in the server's own order. The server has to run.</summary>
    Task<OperationResult<IReadOnlyList<string>>> ListAsync(DatabaseServer server, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes an empty database and returns its name: <paramref name="wanted"/> in the characters
    /// every server accepts, with a number after it when the name is taken.
    /// </summary>
    Task<OperationResult<string>> CreateAsync(DatabaseServer server, string wanted, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether this account may make a database: one with a name nobody has is made and removed again. The reason when it
    /// may not.
    /// </summary>
    Task<OperationResult> MayMakeAsync(DatabaseServer server);

    /// <summary>Makes an empty database of exactly this name. Nothing is done where one is there once it is written into.</summary>
    Task<OperationResult> MakeAsync(DatabaseServer server, string database, CancellationToken cancellationToken = default);

    /// <summary>
    /// <see cref="CreateAsync"/> with the character set and sort order <paramref name="file"/> was
    /// saved with. A server that does not know them makes one with its own, and that is reported.
    /// </summary>
    Task<OperationResult<string>> CreateLikeAsync(DatabaseServer server, string wanted, string file, CancellationToken cancellationToken = default);

    /// <summary><see cref="MakeAsync"/>, in the way of <see cref="CreateLikeAsync"/>.</summary>
    Task<OperationResult> MakeLikeAsync(DatabaseServer server, string database, string file, CancellationToken cancellationToken = default);

    /// <summary>Removes one. For what this application made itself, or has saved first.</summary>
    Task<OperationResult> RemoveAsync(DatabaseServer server, string database, CancellationToken cancellationToken = default);

    /// <summary>Writes one database to a file, compressed when its name ends with <c>.gz</c>, with what the database itself was made with.</summary>
    Task<OperationResult> SaveAsync(DatabaseServer server, string database, string file, CancellationToken cancellationToken = default);

    /// <summary>Reads a file into an existing database.</summary>
    Task<OperationResult> LoadAsync(DatabaseServer server, string database, string file, CancellationToken cancellationToken = default);

    /// <summary>Whether there is nothing in it. One whose server cannot say so is not called empty.</summary>
    Task<OperationResult<bool>> IsEmptyAsync(DatabaseServer server, string database, CancellationToken cancellationToken = default);

    /// <summary>What a file from elsewhere holds. Nothing is changed.</summary>
    Task<OperationResult<DatabaseFileContent>> InspectAsync(
        DatabaseServer server,
        string file,
        IProgress<DatabaseFileProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>Reads a file from elsewhere into an existing database. <see cref="InspectAsync"/> comes first.</summary>
    Task<OperationResult> ImportAsync(
        DatabaseServer server,
        string database,
        string file,
        IProgress<DatabaseFileProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

/// <summary>One installed database server.</summary>
public sealed record DatabaseServer
{
    public required PackageId PackageId { get; init; }

    public required string Version { get; init; }

    /// <summary>The product's name.</summary>
    public required string Name { get; init; }

    public required bool IsRunning { get; init; }

    public required DeclaredDatabaseServer Declared { get; init; }

    /// <summary>What the user saved about it, or null (CR-109).</summary>
    public DatabaseConnection? Connection { get; init; }

    /// <summary>Whether the user added it. Then <see cref="IsRunning"/> says whether it answers, and it is not started from here.</summary>
    public bool IsAdded => Connection is { IsAdded: true };

    /// <summary>
    /// Whether the programs that work with it are installed. Without them there is only what was saved about an added one,
    /// and an installed one can be looked at and not be backed up.
    /// </summary>
    public bool HasPrograms { get; init; } = true;

    /// <summary>
    /// Whether the automatic backups are made of it. One that somebody else installed holds what has nothing to do with
    /// this application, of any size: it is saved when the user asks for it, unless the user said more.
    /// </summary>
    public bool BacksUp => Connection?.BacksUp ?? Declared.Address is null;

    /// <summary>Why nothing can be done with an added one now, which is not started from here.</summary>
    public Problem Absence => !HasPrograms ? Problem.Error(ProblemCodes.DatabaseProgramsNotInstalled, Name)
        : Refusal ?? Problem.Error(ProblemCodes.DatabaseServerUnreachable, Declared.Port == 0
            ? Declared.Host
            : $"{Declared.Host}:{Declared.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)}");

    /// <summary>What came of signing in to an added one that is found by its name, where only that tells whether it is there.</summary>
    public Problem? Refusal { get; init; }

    /// <summary>What a saved connection to it is found by.</summary>
    public string ConnectionId => Connection?.Id ?? Declared.Folder ?? Version;
}
