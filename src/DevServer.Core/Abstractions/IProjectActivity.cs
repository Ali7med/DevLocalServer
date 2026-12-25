using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>
/// What is being done with Projects now, whoever asked for it (CR-88). Making one takes minutes, and it is on
/// the list from its first second, so everybody has to know that there is nothing to start yet.
/// </summary>
public interface IProjectActivity
{
    /// <summary>
    /// Raised when a job begins, goes on to its next step, finds its Project, or ends, on any thread. What the
    /// program at work says has to be asked for.
    /// </summary>
    event EventHandler? Changed;

    /// <summary>What is running now, oldest first.</summary>
    IReadOnlyList<ProjectJob> Current { get; }

    /// <summary>Says that a job begins. Its own token has to be used, so that it can be stopped from here.</summary>
    /// <param name="name">What the Project is called, or will be.</param>
    /// <param name="project">Null for one that is not on the list yet.</param>
    IProjectJobHandle Begin(ProjectJobKind kind, string name, ProjectId? project = null, CancellationToken cancellationToken = default);

    /// <summary>Stops one. What it made half is taken away before it ends.</summary>
    void Stop(Guid id);
}

/// <summary>Held by whoever does the job, until it is over.</summary>
public interface IProjectJobHandle : IDisposable
{
    /// <summary>Which of <see cref="IProjectActivity.Current"/> it is.</summary>
    Guid Id { get; }

    /// <summary>Cancelled by the caller's own token, or by <see cref="IProjectActivity.Stop"/>.</summary>
    CancellationToken Token { get; }

    /// <summary>The Project is on the list now.</summary>
    void Concerns(ProjectId project);

    /// <param name="detail">What the program at work last said, or null when nothing was said.</param>
    void Reaches(ProjectJobStep step, string? detail = null);

    /// <summary>It installs something first. How far that is belongs to it too.</summary>
    void Installs(InstallProgress progress);
}

/// <summary>How far one job is, at the moment it was asked.</summary>
public sealed record ProjectJob
{
    public required Guid Id { get; init; }

    public required ProjectJobKind Kind { get; init; }

    public required string Name { get; init; }

    /// <summary>Null until it is on the list.</summary>
    public ProjectId? Project { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>The steps begun so far, in order. The last one goes on.</summary>
    public IReadOnlyList<ProjectJobProgress> Steps { get; init; } = [];

    /// <summary>What the program at work last said, or null.</summary>
    public string? Detail { get; init; }

    /// <summary>What is being installed for it now, or null.</summary>
    public InstallProgress? Install { get; init; }

    /// <summary>Whether the Project cannot be used before this is over.</summary>
    public bool IsMaking => Kind is ProjectJobKind.Make or ProjectJobKind.SetUp;
}

public sealed record ProjectJobProgress(ProjectJobStep Step, DateTimeOffset StartedAt);

public enum ProjectJobKind
{
    /// <summary>A new one, from nothing (CR-65).</summary>
    Make,

    /// <summary>One that is there and lacks something on this computer, or is described by a file of its own (CR-69).</summary>
    SetUp,

    /// <summary>Several, out of another tool (CR-67).</summary>
    Import,

    Start,

    Stop,

    Restart,
}

public enum ProjectJobStep
{
    /// <summary>Its folder, and which versions it is made with.</summary>
    Preparing,

    /// <summary>The Packages it needs and that are not there.</summary>
    Installing,

    Files,

    Database,

    /// <summary>What it does once with its files and its database.</summary>
    Finishing,

    /// <summary>It was stopped or failed, and nothing half made stays.</summary>
    TakingAway,
}
