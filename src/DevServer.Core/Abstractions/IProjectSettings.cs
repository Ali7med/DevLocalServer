using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>Tells a Project, in its own settings file, where its database and its mail are (CR-65).</summary>
public interface IProjectSettings
{
    /// <summary>
    /// Writes the address, the database and what its Environment supplies. A kind without such a
    /// file is left alone and succeeds.
    /// </summary>
    /// <param name="database">
    /// The Project's own database and the server that holds it, which need not be the one its
    /// Environment would give it. Null leaves the database settings as they are.
    /// </param>
    /// <param name="use">What of the file is this application's to decide.</param>
    Task<OperationResult> WriteAsync(
        ProjectId projectId,
        ProjectDatabase? database,
        ProjectSettingsUse use,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Tells every Project whose settings name this Package at its old port the new one. Settings that
    /// name another computer or another port are left as they are.
    /// </summary>
    Task<OperationResult> MovePortAsync(PackageId package, int from, int to, CancellationToken cancellationToken = default);
}

/// <summary>A database, and the installed server it is on.</summary>
public sealed record ProjectDatabase(PackageId Package, string Version, string Name);

public enum ProjectSettingsUse
{
    /// <summary>A new Project: everything, with random keys of its own.</summary>
    New = 0,

    /// <summary>
    /// One that was used elsewhere: its address and its database. Its name, its mail and its keys are
    /// the user's, and new keys would sign everyone out.
    /// </summary>
    Moved = 1,
}
