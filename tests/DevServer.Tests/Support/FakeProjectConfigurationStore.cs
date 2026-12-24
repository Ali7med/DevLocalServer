using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>What is written down about each Project, kept in memory.</summary>
internal sealed class FakeProjectConfigurationStore : IProjectConfigurationStore
{
    public Dictionary<ProjectId, ProjectConfiguration> Written { get; } = [];

    public Problem? WriteRefusal { get; set; }

    public Task<OperationResult<ProjectConfiguration>> ReadAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult<ProjectConfiguration>.Success(
            Written.GetValueOrDefault(projectId) ?? new ProjectConfiguration { ProjectId = projectId, Values = new Dictionary<string, string>() }));

    public Task<OperationResult> WriteAsync(ProjectConfiguration configuration, CancellationToken cancellationToken = default)
    {
        if (WriteRefusal is { } refusal)
        {
            return Task.FromResult(OperationResult.Failure(refusal));
        }

        Written[configuration.ProjectId] = configuration;
        return Task.FromResult(OperationResult.Success());
    }

    public Task<OperationResult> RemoveAsync(ProjectId projectId, CancellationToken cancellationToken = default)
    {
        Written.Remove(projectId);
        return Task.FromResult(OperationResult.Success());
    }
}
