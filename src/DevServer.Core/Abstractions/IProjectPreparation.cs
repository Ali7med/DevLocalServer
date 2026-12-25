using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Finds out what a Project that came from elsewhere still lacks on this computer, and brings it: the libraries a
/// repository leaves out, the settings file, its key, its database and the Packages it runs on.
/// </summary>
/// <remarks>What each kind needs is data, and the work is the same <see cref="ProjectRestore"/> its own file runs (CR-69).</remarks>
public interface IProjectPreparation
{
    /// <summary>What it lacks now. Only looks: nothing is started, and a server that is off is not asked.</summary>
    /// <remarks>
    /// Which databases a server has is asked once, because a program is started for it, and again after
    /// <see cref="Forget"/>, after work that ended, and after the server was seen stopped.
    /// </remarks>
    Task<ProjectReadiness> LookAsync(ProjectId projectId, CancellationToken cancellationToken = default);

    /// <summary>The Packages <see cref="PrepareAsync"/> would install, for the question that is asked before it.</summary>
    Task<IReadOnlyList<WantedPackage>> PackagesAsync(ProjectId projectId, CancellationToken cancellationToken = default);

    /// <summary>Lets the next look ask the servers again. For a page that is opened.</summary>
    void Forget();

    /// <summary>
    /// Brings what is missing and can be brought. A settings file, a key and a database that are there are left as
    /// they are. Doing it again goes on from what is there.
    /// </summary>
    Task<OperationResult<BlueprintOutcome>> PrepareAsync(
        ProjectId projectId,
        IProgress<BlueprintProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs only the step of its kind that makes the tables, in a database that is there. What it does to tables that
    /// are there is up to the Project, so the user is asked before.
    /// </summary>
    Task<OperationResult> MakeTablesAsync(
        ProjectId projectId,
        IProgress<BlueprintProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

public sealed record ProjectReadiness
{
    /// <summary>Whether it can be told for this kind. Without it an empty list means nothing.</summary>
    public required bool IsKnown { get; init; }

    /// <summary>What is missing, in the order it is brought.</summary>
    public IReadOnlyList<ProjectNeed> Needs { get; init; } = [];

    /// <summary>What could not be looked at. It may be there or not.</summary>
    public IReadOnlyList<ProjectNeed> Unseen { get; init; } = [];

    /// <summary>Whether everything it needs is certainly here.</summary>
    public bool IsReady => IsKnown && Needs.Count == 0 && Unseen.Count == 0;

    /// <summary>Whether DevServer can bring any of it.</summary>
    public bool CanPrepare => Needs.Any(need => need.CanBeBrought);
}

/// <param name="Name">What it is called: a Package, a folder, a file, a key or a database.</param>
/// <param name="CanBeBrought">Whether DevServer can bring it.</param>
/// <param name="Detail">The file a key is in or a settings file is made from, or the command that brings a program.</param>
public sealed record ProjectNeed(ProjectNeedKind Kind, string Name, bool CanBeBrought = true, string? Detail = null);

public enum ProjectNeedKind
{
    /// <summary>Preparing it was cut short, so what is there may not be whole.</summary>
    Interrupted,

    Package,

    /// <summary>A program that is in no Package.</summary>
    Program,

    /// <summary>A folder with libraries, or with what is built from its own files.</summary>
    Folder,

    /// <summary>A folder that is built from its own files, and is not needed while a command of the Project stands in for it.</summary>
    Unbuilt,

    Settings,

    Key,

    /// <summary>Its database. The name is empty while it has none.</summary>
    Database,

    /// <summary>A database whose server is off.</summary>
    DatabaseUnseen,

    /// <summary>Its settings lead to another server or another user than DevServer's.</summary>
    DatabaseElsewhere,
}

/// <summary>Looks what of its kind's work was done in a Project's folder, and changes nothing there.</summary>
public interface IProjectFolder
{
    /// <summary>The pieces that are for this folder, each with whether what it gives is there.</summary>
    Task<IReadOnlyList<ProjectWorkState>> LookAsync(
        string folder,
        IReadOnlyList<ProjectWork> pieces,
        CancellationToken cancellationToken = default);

    Task<bool> HasFileAsync(string folder, string file, CancellationToken cancellationToken = default);

    /// <summary>Whether the file is there and has something in it.</summary>
    Task<bool> HasContentAsync(string folder, string file, CancellationToken cancellationToken = default);

    /// <summary>Whether a program is among these tools or, where the work allows that, anywhere on this computer.</summary>
    Task<bool> HasProgramAsync(ProjectToolset tools, ProjectWork work, CancellationToken cancellationToken = default);
}

public sealed record ProjectWorkState(ProjectWork Work, bool IsDone);
