using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>Runs the programs a database came with (CR-65).</summary>
public interface IDatabaseCommands
{
    /// <summary>Runs one and returns what it wrote.</summary>
    Task<OperationResult<string>> RunAsync(DatabaseCommandRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes what the program wrote to a file, compressed when its name ends with <c>.gz</c>. The file
    /// appears under its name only once it is complete.
    /// </summary>
    /// <param name="note">One line kept at the top of the file, which <see cref="LoadAsync"/> leaves out again.</param>
    Task<OperationResult> SaveAsync(
        DatabaseCommandRequest request, string file, string? note = null, CancellationToken cancellationToken = default);

    /// <summary>The note a file was saved with, or null: files made before there were notes have none.</summary>
    Task<string?> NoteAsync(string file, CancellationToken cancellationToken = default);

    /// <summary>Gives the program a file to read, compressed or not.</summary>
    Task<OperationResult> LoadAsync(DatabaseCommandRequest request, string file, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads a file that was made elsewhere to its end and says what is in it. It may be plain text, compressed, or the
    /// one <c>.sql</c> in a zip. Refused when it is damaged, is no text, or holds commands for the program that reads it.
    /// </summary>
    Task<OperationResult<DatabaseFileContent>> InspectAsync(
        DeclaredDatabaseImport import,
        string file,
        IProgress<DatabaseFileProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>Whether a file from elsewhere is of the server's own kind. Nothing is changed.</summary>
    Task<OperationResult<DatabaseFileContent>> InspectAsync(
        DatabaseFormat format,
        string file,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult<DatabaseFileContent>.Success(new DatabaseFileContent([], [])));

    /// <summary>Gives the program such a file to read, without the statements that are not for one database.</summary>
    Task<OperationResult> ImportAsync(
        DatabaseCommandRequest request,
        DeclaredDatabaseImport import,
        string file,
        IProgress<DatabaseFileProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

/// <summary>What a file from elsewhere says about where it wants to go.</summary>
/// <param name="Databases">The databases it makes or goes to. Those statements are left out.</param>
/// <param name="Tied">The databases it writes into by their own names, which nothing here can change.</param>
/// <param name="HasAccounts">Whether it holds accounts, their rights or settings of the whole server. Those are left out too.</param>
public sealed record DatabaseFileContent(IReadOnlyList<string> Databases, IReadOnlyList<string> Tied, bool HasAccounts = false);

/// <summary>How far a file has been read, in bytes of the file itself.</summary>
public readonly record struct DatabaseFileProgress(long Read, long Total);

/// <param name="Command">With the database's name already in it.</param>
/// <param name="Environment">Added to this application's own.</param>
public sealed record DatabaseCommandRequest(DatabaseCommand Command, IReadOnlyDictionary<string, string> Environment)
{
    /// <summary>The account of Windows that has to reach the file of a command that names one, or null when it is the user's.</summary>
    public string? Account { get; init; }

    /// <summary>The folder such a file goes through, or null for one of this application's own.</summary>
    public string? Exchange { get; init; }
}
