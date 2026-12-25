using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

internal sealed class FakeProjectCreator : IProjectCreator
{
    /// <summary>What a kind lacks, by its name. Nothing for one that is not here.</summary>
    public Dictionary<string, NewProjectNeeds> Needs { get; } = [];

    public Task<NewProjectNeeds> NeedsAsync(ProjectType type, CancellationToken cancellationToken = default) =>
        Task.FromResult(Needs.GetValueOrDefault(type.Value) ?? new NewProjectNeeds([]));

    public NewProjectRequest? Asked { get; private set; }

    /// <summary>What to answer instead of a Project that was made.</summary>
    public OperationResult<NewProject>? Result { get; set; }

    /// <summary>Does it in the test's own time, instead of answering at once.</summary>
    public Func<NewProjectRequest, IProgress<NewProjectProgress>?, CancellationToken, Task<OperationResult<NewProject>>>? Making { get; set; }

    public List<ProjectTypeMarks> Kinds { get; } = [Kind("acme", "Acme"), Kind("other", "Other")];

    public Task<IReadOnlyList<ProjectTypeMarks>> KindsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ProjectTypeMarks>>(Kinds);

    public Task<OperationResult<NewProject>> CreateAsync(
        NewProjectRequest request, IProgress<NewProjectProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        Asked = request;

        if (Making is { } making)
        {
            return making(request, progress, cancellationToken);
        }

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
