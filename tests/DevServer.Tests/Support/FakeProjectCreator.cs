using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

internal sealed class FakeProjectCreator : IProjectCreator
{
    public NewProjectRequest? Asked { get; private set; }

    /// <summary>What to answer instead of a Project that was made.</summary>
    public OperationResult<NewProject>? Result { get; set; }

    public List<ProjectTypeMarks> Kinds { get; } = [Kind("acme", "Acme"), Kind("other", "Other")];

    public Task<IReadOnlyList<ProjectTypeMarks>> KindsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ProjectTypeMarks>>(Kinds);

    public Task<OperationResult<NewProject>> CreateAsync(
        NewProjectRequest request, IProgress<NewProjectProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        Asked = request;

        return Task.FromResult(Result ?? OperationResult<NewProject>.Success(new NewProject
        {
            Project = new Project
            {
                Id = ProjectId.New(),
                Name = request.Name,
                Location = Path.Combine(request.Parent, request.Name),
                Type = request.Type,
                Origin = ProjectOrigin.Registered,
                RegisteredAt = DateTimeOffset.UnixEpoch,
            },
            Database = "shop",
        }));
    }

    private static ProjectTypeMarks Kind(string id, string name) => new()
    {
        Type = ProjectType.TryCreate(id, out var type) ? type.Value : default,
        Name = name,
    };
}
