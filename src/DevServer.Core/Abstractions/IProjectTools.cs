using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>The command-line tools a Project works with (CR-58).</summary>
public interface IProjectTools
{
    /// <summary>
    /// The tools of the Project's Environment, in the versions it names, and every other
    /// installed tool in its default version. In the order a terminal should search them.
    /// </summary>
    Task<OperationResult<ProjectToolset>> ForAsync(ProjectId projectId, CancellationToken cancellationToken = default);
}

public sealed record ProjectToolset
{
    /// <summary>The Project's folder.</summary>
    public required string Location { get; init; }

    public required IReadOnlyList<ProjectTool> Tools { get; init; }
}

/// <summary>One installed tool and the folder its program is in.</summary>
public sealed record ProjectTool(string Name, string Version, string Directory);
