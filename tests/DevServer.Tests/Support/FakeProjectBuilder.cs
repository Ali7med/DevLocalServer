using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

internal sealed class FakeProjectBuilder : IProjectBuilder
{
    public List<string> Operations { get; } = [];

    public string? FailingAt { get; init; }

    public Action<string>? During { get; init; }

    /// <summary>Told when a folder is taken away again.</summary>
    public Action? Discarding { get; init; }

    public IReadOnlyDictionary<string, string> Written { get; private set; } = new Dictionary<string, string>();

    public Task<OperationResult<string>> ClaimFolderAsync(string parent, string name, CancellationToken cancellationToken = default) =>
        Task.FromResult(Done("claim").IsSuccess
            ? OperationResult<string>.Success($@"{parent}\{name}")
            : OperationResult<string>.Failure(Problem.Error(ProblemCodes.ProjectFolderTaken)));

    public Task<OperationResult> EnsureFolderAsync(string folder, CancellationToken cancellationToken = default) =>
        Task.FromResult(Done($"ensure {folder}"));

    public Task DiscardAsync(string folder)
    {
        Discarding?.Invoke();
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

    /// <summary>What a copy turns out not to hold.</summary>
    public LeftOutOfCopy LeftOut { get; set; } = new([], []);

    public Task<OperationResult<LeftOutOfCopy>> CopyAsync(
        string source, string folder, IProgress<string>? activity = null, CancellationToken cancellationToken = default) => Task.FromResult(
        Done("copy") is { IsSuccess: false } failed
            ? OperationResult<LeftOutOfCopy>.Failure([.. failed.Problems])
            : OperationResult<LeftOutOfCopy>.Success(LeftOut));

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
