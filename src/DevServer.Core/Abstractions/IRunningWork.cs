using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Everything DevServer is doing now that must not be cut off in the middle, whoever asked for it
/// (14-SOLUTION_ARCHITECTURE.md section 15.2, stages 2 and 3).
/// </summary>
/// <remarks>
/// What is done with a Package is in it too, out of <see cref="IPackageActivity"/>, which goes on being where that is
/// recorded.
/// </remarks>
public interface IRunningWork
{
    /// <summary>Raised when something begins, ends, or can no longer be stopped. On any thread.</summary>
    event EventHandler? Changed;

    /// <summary>What is running now, oldest first, and what is done with Packages before the rest.</summary>
    IReadOnlyList<RunningWorkItem> Current { get; }

    /// <summary>
    /// Says that work begins. Its own token has to be used, so that it can be stopped from here, and it is held until
    /// everything is over, including what is put back after it was stopped.
    /// </summary>
    /// <param name="name">What the user knows it by: a database, a Project, another tool.</param>
    IRunningWorkHandle Begin(
        RunningWorkKind kind,
        string name,
        bool canStop = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Asks one to stop, and returns at once: it has ended when it is no longer in <see cref="Current"/>. Nothing
    /// happens to one that cannot be stopped any more, or that is over.
    /// </summary>
    void Stop(string id);
}

/// <summary>Held by whoever does the work, until it is over.</summary>
public interface IRunningWorkHandle : IDisposable
{
    CancellationToken Token { get; }

    /// <summary>
    /// Says that from here on it has to be finished, because half of it would be worse than none or all.
    /// </summary>
    /// <returns>False when it was asked to stop before this. Then it must not go on.</returns>
    bool Commit();
}

/// <param name="Id">Names this one for <see cref="IRunningWork.Stop"/>.</param>
/// <param name="CanStop">Whether it can be stopped so that everything is as it was before, or complete.</param>
/// <param name="Package">The Package it is done with, when it is one.</param>
public sealed record RunningWorkItem(string Id, RunningWorkKind Kind, string Name, bool CanStop, PackageId? Package = null);

public enum RunningWorkKind
{
    InstallPackage,
    UpdatePackage,
    RemovePackage,
    RepairPackage,
    BackUpDatabase,
    RestoreDatabase,

    /// <summary>Copying sites and databases out of another tool.</summary>
    Import,

    CreateProject,

    /// <summary>Bringing what a Project lacks on this computer, or what its own file describes.</summary>
    PrepareProject,

    /// <summary>Taking the Projects along to a new version of what they run on.</summary>
    MoveProjects,

    /// <summary>Reading a file into a database.</summary>
    ImportDatabase,

    ExportDatabase,

    /// <summary>Saving a database and then deleting it.</summary>
    DeleteDatabase,
}
