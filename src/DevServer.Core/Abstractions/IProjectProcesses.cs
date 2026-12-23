using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// The commands that run with a Project: what works through its queue, its schedule, what builds its
/// pages (CR-78), and the program that answers at its address where that is not a web server (CR-79).
/// </summary>
/// <remarks>
/// They start after what the Project runs on and stop before it, each as if typed in the Project's own
/// terminal. Like the servers they go on when this application is closed.
/// </remarks>
public interface IProjectProcesses
{
    /// <summary>Every command the Project has or could have, whether on or not.</summary>
    Task<IReadOnlyList<ProjectProcess>> ListAsync(ProjectId projectId, CancellationToken cancellationToken = default);

    /// <summary>Turns one on or off. In a Project that runs it is started or stopped at once.</summary>
    Task<OperationResult> SwitchAsync(ProjectId projectId, string id, bool on, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds a command, or changes the one with this <paramref name="id"/>. One that runs is started again.
    /// </summary>
    Task<OperationResult> SaveAsync(
        ProjectId projectId,
        string? id,
        string name,
        string command,
        CancellationToken cancellationToken = default);

    /// <summary>Stops a command the user added and takes it away.</summary>
    Task<OperationResult> RemoveAsync(ProjectId projectId, string id, CancellationToken cancellationToken = default);

    /// <summary>The port of the Project's own program, or null for a Project that a web server answers for.</summary>
    Task<int?> PortAsync(ProjectId projectId, CancellationToken cancellationToken = default);

    /// <summary>Gives the Project's own program another port.</summary>
    Task<OperationResult> UsePortAsync(ProjectId projectId, int port, CancellationToken cancellationToken = default);

    /// <summary>What has to be known before the web server is told about the Project: its port.</summary>
    Task<OperationResult> PrepareAsync(ProjectId projectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Looks where the Project's own program answers now, and remembers it. True when that is somewhere
    /// else than the web server was told.
    /// </summary>
    Task<bool> HasMovedAsync(ProjectId projectId, CancellationToken cancellationToken = default);

    /// <summary>Starts every command that is on. One that fails does not stop the others.</summary>
    Task<OperationResult> StartAsync(ProjectId projectId, CancellationToken cancellationToken = default);

    Task<OperationResult> StopAsync(ProjectId projectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether the Project's own program runs, or null for a Project that has none, or whose program
    /// somebody else starts.
    /// </summary>
    Task<bool?> AnswersAsync(ProjectId projectId, CancellationToken cancellationToken = default);

    /// <summary>Stops them and forgets that they were ever there. For a Project that is removed.</summary>
    Task ForgetAsync(ProjectId projectId, CancellationToken cancellationToken = default);
}

/// <summary>One command that runs with a Project.</summary>
public sealed record ProjectProcess
{
    /// <summary>The one that answers at the Project's address.</summary>
    public const string App = "app";

    public required string Id { get; init; }

    /// <summary>What the user called it, or null for one that comes with the kind of Project.</summary>
    public string? Name { get; init; }

    /// <summary>As typed in a terminal. Empty for a program that somebody else starts.</summary>
    public required string Command { get; init; }

    public required bool IsOn { get; init; }

    public bool IsRunning { get; init; }

    /// <summary>What it said last, when it is on in a Project that runs and does not run itself.</summary>
    public string? Reason { get; init; }

    /// <summary>Whether the user added it.</summary>
    public bool IsOwn => Name is not null;

    public bool IsApp => Id == App;
}

/// <summary>A command that a kind of Project can have, as declared.</summary>
/// <param name="IsOn">Whether it runs unless the user turns it off.</param>
/// <param name="When">What the Project has to have for it, or null when it always fits.</param>
public sealed record ProjectProcessMark(string Id, string Command, bool IsOn, ProjectProcessCondition? When);

/// <param name="File">A file in the Project. With one of the others, a list of packages and scripts such as <c>package.json</c>.</param>
/// <param name="Script">A script that is in it, or null.</param>
/// <param name="Package">A package that it names, or null.</param>
public sealed record ProjectProcessCondition(string File, string? Script, string? Package);

/// <summary>What the user decided about one command.</summary>
public sealed record ConfiguredProcess
{
    public required string Id { get; init; }

    /// <summary>Null for one that comes with the kind of Project.</summary>
    public string? Name { get; init; }

    /// <summary>Null where the suggested command is used.</summary>
    public string? Command { get; init; }

    public bool IsOn { get; init; }
}
