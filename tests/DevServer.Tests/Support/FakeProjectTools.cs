using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

internal sealed class FakeProjectTools : IProjectTools
{
    public ProjectToolset Toolset { get; set; } = new() { Location = @"D:\work\shop", Tools = [] };

    public Task<OperationResult<ProjectToolset>> ForAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult<ProjectToolset>.Success(Toolset));
}

internal sealed class FakeTerminalService : ITerminalService
{
    public bool Opens { get; set; } = true;

    public List<ProjectToolset> Opened { get; } = [];

    public bool Open(ProjectToolset toolset)
    {
        Opened.Add(toolset);
        return Opens;
    }
}
