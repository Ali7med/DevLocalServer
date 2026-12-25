using System.Text.RegularExpressions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>What is known of the reasons why the first page of a Project fails, as shipped data.</summary>
/// <remarks>What a program writes when something is missing is knowledge about that program, so none of it is in the Core (Rule 3).</remarks>
public interface IPageProblemSource
{
    Task<OperationResult<PageProblems>> ReadAsync(CancellationToken cancellationToken = default);
}

public sealed record PageProblems
{
    /// <summary>In the order they are tried. The first that fits is said.</summary>
    public required IReadOnlyList<PageCause> Causes { get; init; }

    /// <summary>What a page holds that failed and says that it did not. Some programs print the error into it.</summary>
    public IReadOnlyList<Regex> Failures { get; init; } = [];

    /// <summary>What went wrong, in a line of a log: the group <c>message</c>. The best that fits any line is used.</summary>
    public IReadOnlyList<Regex> Messages { get; init; } = [];

    /// <summary>Where in the code, in a line of a log: the groups <c>file</c> and <c>line</c>.</summary>
    public IReadOnlyList<Regex> Places { get; init; } = [];

    /// <summary>Files every page goes through. That an error passed one of them says nothing about it.</summary>
    public IReadOnlyList<string> Entrances { get; init; } = [];

    /// <summary>Folders with other people's code, in which an error of the Project's own only comes to light.</summary>
    public IReadOnlyList<string> Libraries { get; init; } = [];
}

/// <summary>One known reason. Every condition that is given has to hold.</summary>
public sealed record PageCause
{
    /// <summary>Which text says it.</summary>
    public required string Id { get; init; }

    /// <summary>
    /// The answers it can be behind, or empty for every one that is certainly a failure. 0 is no answer at all. A 404
    /// and its like can be right, so whatever is behind one of them has to name it.
    /// </summary>
    public IReadOnlyList<int> Status { get; init; } = [];

    /// <summary>What the logs or the page say, one of them. The group <c>name</c> is what the reason is about.</summary>
    public IReadOnlyList<PageMark> Says { get; init; } = [];

    /// <summary>Where the page leads to instead of answering.</summary>
    public Regex? LeadsTo { get; init; }

    /// <summary>What the page itself holds.</summary>
    public Regex? Page { get; init; }

    /// <summary>Whether it is only where the page ended itself to show a value.</summary>
    public bool Ends { get; init; }

    /// <summary>First pages of which none is in the folder that is served. Never of a Project whose own program answers.</summary>
    public IReadOnlyList<string> Without { get; init; } = [];

    /// <summary>What does not run.</summary>
    public PageState State { get; init; }

    public PageRemedy Remedy { get; init; }

    /// <summary>The Package it is about, for the remedies that change one.</summary>
    public PackageId? Package { get; init; }
}

/// <param name="Text">What a line looks like.</param>
/// <param name="Name">What the reason is about, where the line itself does not say it.</param>
public sealed record PageMark(Regex Text, string? Name = null);

public enum PageState
{
    Any = 0,

    /// <summary>The database server its settings name, or that it was given.</summary>
    DatabaseStopped,

    /// <summary>The web server, or what runs its code.</summary>
    ServerStopped,

    /// <summary>The Project's own program (CR-79).</summary>
    ProgramStopped,

    /// <summary>It has such a program, whoever starts it.</summary>
    HasProgram,
}

/// <summary>What helps. The set is closed: each has its own button.</summary>
public enum PageRemedy
{
    /// <summary>Only the log says more.</summary>
    ShowLog = 0,

    /// <summary>The log of the Project's own program.</summary>
    ShowProgramLog,

    Prepare,
    MakeTables,
    StartServer,

    /// <summary>Switches a module of the Package on.</summary>
    TurnOnModule,

    /// <summary>Another version of the Package.</summary>
    UseVersion,

    /// <summary>The settings hold a wrong user or password.</summary>
    CheckLogin,

    /// <summary>The settings lead to the wrong place.</summary>
    CheckPlace,

    OpenFolder,
}
