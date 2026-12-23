using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>Which Projects the user started and has not stopped since (CR-48).</summary>
/// <remarks>
/// What was asked for, and not a status: whether a Project runs is still read from the machine.
/// It is stored, because services go on running after this application is closed, and Projects that
/// share a web server cannot be told apart by looking at it.
/// </remarks>
public interface IStartedProjects
{
    /// <summary>Empty when it cannot be read: a Stop has to work even then.</summary>
    Task<IReadOnlySet<ProjectId>> StartedAsync(CancellationToken cancellationToken = default);

    /// <summary>A Project that is not registered is ignored.</summary>
    Task<OperationResult> SetStartedAsync(ProjectId projectId, bool started, CancellationToken cancellationToken = default);
}
