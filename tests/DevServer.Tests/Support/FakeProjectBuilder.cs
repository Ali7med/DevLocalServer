using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

internal sealed class FakeProjectBuilder : IProjectBuilder
{
    public List<string> Operations { get; } = [];

    public string? FailingAt { get; init; }

    public Action<string>? During { get; init; }

    public IReadOnlyDictionary<string, string> Written { get; private set; } = new Dictionary<string, string>();

    public Task<OperationResult<string>> ClaimFolderAsync(string parent, string name, CancellationToken cancellationToken = default) =>
        Task.FromResult(Done("claim").IsSuccess
            ? OperationResult<string>.Success($@"{parent}\{name}")
            : OperationResult<string>.Failure(Problem.Error(ProblemCodes.ProjectFolderTaken)));

    public Task<OperationResult> EnsureFolderAsync(string folder, CancellationToken cancellationToken = default) =>
        Task.FromResult(Done($"ensure {folder}"));

    public Task DiscardAsync(string folder)
    {
        Operations.Add($"discard {folder}");
        return Task.CompletedTask;
    }

    public Task<OperationResult> WorkAsync(
        ProjectToolset tools, ProjectWork work, IProgress<string>? activity = null, CancellationToken cancellationToken = default)
    {
        var name = work.Run ?? work.Download!.Host;
        activity?.Report($"{name} is working");
        During?.Invoke(name);

        return Task.FromResult(cancellationToken.IsCancellationRequested ? OperationResult.Cancelled() : Done(name));
    }

    public Task<OperationResult> CopyAsync(
        string source, string folder, IProgress<string>? activity = null, CancellationToken cancellationToken = default) => Task.FromResult(Done("copy"));

    public Task<IReadOnlyDictionary<string, string>> ReadSettingsAsync(
        string folder, ProjectSettingsFile file, IReadOnlyList<string> names, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyDictionary<string, string>>(
            names.Where(Settings.ContainsKey).ToDictionary(name => name, name => Settings[name]));

    /// <summary>What every Project's settings file says.</summary>
    public Dictionary<string, string> Settings { get; } = [];

    public Task<OperationResult> WriteSettingsAsync(
        string folder, ProjectSettingsFile file, IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken = default)
    {
        Written = values;
        return Task.FromResult(Done("settings"));
    }

    private OperationResult Done(string operation)
    {
        Operations.Add(operation);
        return operation == FailingAt
            ? OperationResult.Failure(Problem.Error(ProblemCodes.ProjectWorkFailed, operation))
            : OperationResult.Success();
    }
}
