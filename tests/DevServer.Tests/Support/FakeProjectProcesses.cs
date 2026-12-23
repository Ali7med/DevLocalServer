using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>The commands of a Project, as arranged, and what was asked of them.</summary>
internal sealed class FakeProjectProcesses : IProjectProcesses
{
    public List<ProjectProcess> Processes { get; init; } = [];

    public int? Port { get; set; }

    public bool? Answers { get; set; }

    public bool Moved { get; set; }

    public Problem? Refusal { get; set; }

    public List<string> Operations { get; } = [];

    /// <summary>Told of each operation when it is asked for.</summary>
    public Action<string>? Asked { get; set; }

    public Task<IReadOnlyList<ProjectProcess>> ListAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ProjectProcess>>([.. Processes]);

    public Task<OperationResult> SwitchAsync(ProjectId projectId, string id, bool on, CancellationToken cancellationToken = default)
    {
        if (Refusal is null)
        {
            var index = Processes.FindIndex(process => process.Id == id);
            Processes[index] = Processes[index] with { IsOn = on };
        }

        return Record($"{id} {(on ? "on" : "off")}");
    }

    public Task<OperationResult> SaveAsync(
        ProjectId projectId, string? id, string name, string command, CancellationToken cancellationToken = default)
    {
        if (Refusal is null && id is null)
        {
            Processes.Add(new ProjectProcess { Id = $"own-{Processes.Count}", Name = name, Command = command, IsOn = true });
        }

        return Record($"save {id ?? "new"} {name}: {command}");
    }

    public Task<OperationResult> RemoveAsync(ProjectId projectId, string id, CancellationToken cancellationToken = default)
    {
        Processes.RemoveAll(process => process.Id == id);
        return Record($"remove {id}");
    }

    public Task<int?> PortAsync(ProjectId projectId, CancellationToken cancellationToken = default) => Task.FromResult(Port);

    public Task<OperationResult> UsePortAsync(ProjectId projectId, int port, CancellationToken cancellationToken = default)
    {
        Port = Refusal is null ? port : Port;
        return Record($"port {port}");
    }

    public Task<OperationResult> PrepareAsync(ProjectId projectId, CancellationToken cancellationToken = default)
    {
        Operations.Add("prepare");
        Asked?.Invoke("prepare");
        return Task.FromResult(OperationResult.Success());
    }

    public Task<bool> HasMovedAsync(ProjectId projectId, CancellationToken cancellationToken = default) => Task.FromResult(Moved);

    public Task<OperationResult> StartAsync(ProjectId projectId, CancellationToken cancellationToken = default) => Record("start");

    public Task<OperationResult> StopAsync(ProjectId projectId, CancellationToken cancellationToken = default) => Record("stop");

    public Task<bool?> AnswersAsync(ProjectId projectId, CancellationToken cancellationToken = default) => Task.FromResult(Answers);

    public Task ForgetAsync(ProjectId projectId, CancellationToken cancellationToken = default)
    {
        Operations.Add("forget");
        return Task.CompletedTask;
    }

    private Task<OperationResult> Record(string operation)
    {
        Operations.Add(operation);
        Asked?.Invoke(operation);
        return Task.FromResult(Refusal is { } refusal ? OperationResult.Failure(refusal) : OperationResult.Success());
    }

    /// <summary>Logs that say one thing.</summary>
    internal sealed class Logs : ILogFiles
    {
        public IReadOnlyList<string> Lines { get; set; } = [];

        public LogFile OfService(ServiceName name) => new(LogKind.Service, $@"C:\logs\{name.Value}.log");

        public Task<LogTail?> ReadAsync(string path, long from = 0, CancellationToken cancellationToken = default) =>
            Task.FromResult<LogTail?>(new LogTail(Lines, false, default, 0, false, false));

        public Task<IReadOnlyList<LogFile>> OfAsync(InstallationRecord record, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<LogFile?> OwnAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public LogStamp? StampOf(string path) => throw new NotSupportedException();
    }
}
