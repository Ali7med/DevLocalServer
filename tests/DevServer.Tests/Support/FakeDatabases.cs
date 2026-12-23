using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>Database servers held in memory.</summary>
internal sealed class FakeDatabases : IDatabases
{
    public List<DatabaseServer> Servers { get; } = [];

    public Dictionary<string, List<string>> Content { get; } = new(StringComparer.Ordinal);

    /// <summary>What was done, in order.</summary>
    public List<string> Operations { get; } = [];

    /// <summary>Operations that fail, by the start of their text.</summary>
    public HashSet<string> Failing { get; } = new(StringComparer.Ordinal);

    public Action<string>? Saving { get; set; }

    public DatabaseServer Add(PackageId package, string version, bool running, params string[] databases)
    {
        var server = Server(package, version, running);
        Servers.Add(server);
        Content[Key(server)] = [.. databases];

        return server;
    }

    public static DatabaseServer Server(PackageId package, string version, bool running = true) => new()
    {
        PackageId = package,
        Version = version,
        Name = package.Value,
        IsRunning = running,
        Declared = new DeclaredDatabaseServer
        {
            User = "admin",
            Port = 3000,
            Own = ["system"],
            List = new DatabaseCommand("client.exe", ["list"]),
            Create = new DatabaseCommand("client.exe", ["create {database}"]),
            Remove = new DatabaseCommand("client.exe", ["remove {database}"]),
            Save = new DatabaseCommand("save.exe", ["{database}"]),
            Load = new DatabaseCommand("client.exe", ["load", "{database}"]),
        },
    };

    public Task<IReadOnlyList<DatabaseServer>> ServersAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DatabaseServer>>([.. Servers]);

    public Task<DatabaseServer?> ServerAsync(PackageId package, string version, CancellationToken cancellationToken = default) =>
        Task.FromResult(Servers.FirstOrDefault(server => server.PackageId == package && server.Version == version));

    public Task<OperationResult<IReadOnlyList<string>>> ListAsync(DatabaseServer server, CancellationToken cancellationToken = default) =>
        Task.FromResult(Failing.Contains("list")
            ? OperationResult<IReadOnlyList<string>>.Failure(Refusal)
            : OperationResult<IReadOnlyList<string>>.Success([.. Content[Key(server)]]));

    public Task<OperationResult<string>> CreateAsync(DatabaseServer server, string wanted, CancellationToken cancellationToken = default)
    {
        if (!Done($"create {wanted}").IsSuccess)
        {
            return Task.FromResult(OperationResult<string>.Failure(Refusal));
        }

        var name = Core.Capabilities.DatabaseName.From(wanted);
        Content[Key(server)].Add(name);

        return Task.FromResult(OperationResult<string>.Success(name));
    }

    public Task<OperationResult> MakeAsync(DatabaseServer server, string database, CancellationToken cancellationToken = default)
    {
        Content[Key(server)].Add(database);
        return Task.FromResult(Done($"make {database}"));
    }

    public Task<OperationResult> RemoveAsync(DatabaseServer server, string database, CancellationToken cancellationToken = default)
    {
        Content[Key(server)].Remove(database);
        return Task.FromResult(Done($"remove {database}"));
    }

    public Task<OperationResult> SaveAsync(DatabaseServer server, string database, string file, CancellationToken cancellationToken = default)
    {
        var result = Done($"save {database}");

        if (result.IsSuccess)
        {
            Saving?.Invoke(file);
        }

        return Task.FromResult(result);
    }

    public Task<OperationResult> LoadAsync(DatabaseServer server, string database, string file, CancellationToken cancellationToken = default) =>
        Task.FromResult(Done($"load {database} {Path.GetFileName(file)}"));

    private OperationResult Done(string operation)
    {
        Operations.Add(operation);
        return Failing.Any(start => operation.StartsWith(start, StringComparison.Ordinal))
            ? OperationResult.Failure(Refusal)
            : OperationResult.Success();
    }

    private static Problem Refusal => Problem.Error(ProblemCodes.DatabaseCommandFailed);

    private static string Key(DatabaseServer server) => $"{server.PackageId.Value} {server.Version}";
}
