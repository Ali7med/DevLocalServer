using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>The kinds of Project this application recognises, as shipped data (CR-26).</summary>
/// <remarks>
/// Which file proves which kind is knowledge about tools, so it is not in the Core (Rule 3) and
/// adding a kind changes no code.
/// </remarks>
public interface IProjectTypeSource
{
    /// <summary>In the order they are tried. The first that fits is the answer.</summary>
    Task<OperationResult<IReadOnlyList<ProjectTypeMarks>>> ReadAsync(CancellationToken cancellationToken = default);
}

/// <summary>What a Project's folder contains when it is of one kind. Every condition given has to hold.</summary>
public sealed record ProjectTypeMarks
{
    public required ProjectType Type { get; init; }

    /// <summary>What people call it.</summary>
    public required string Name { get; init; }

    /// <summary>Files that must all be there, relative to the Project.</summary>
    public IReadOnlyList<string> All { get; init; } = [];

    /// <summary>Files of which one must be there. Empty asks for none.</summary>
    public IReadOnlyList<string> Any { get; init; } = [];

    /// <summary>A manifest that must name a package among the ones it requires, or null.</summary>
    public RequiredPackage? Requires { get; init; }
}

/// <summary>A JSON manifest and a package its <c>require</c> section has to name.</summary>
public sealed record RequiredPackage(string File, string Package);
