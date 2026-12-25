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

    /// <summary>The files whose character set and sort order a database was made with.</summary>
    public List<string> MadeLike { get; } = [];

    /// <summary>Whether the server knows them.</summary>
    public bool KeepsOptions { get; set; } = true;

    public Action<string>? Saving { get; set; }

    /// <summary>Called at the moment something is done, for a test that looks at what is so then.</summary>
    public Action<string>? Doing { get; set; }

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

    /// <summary>Those the user added (CR-109).</summary>
    public List<DatabaseServer> Added { get; } = [];

    public List<DatabaseKind> Kinds { get; } = [];

    /// <summary>What was tried before it was saved.</summary>
    public List<DatabaseConnection> Tried { get; } = [];

    public DatabaseServer Add(DatabaseConnection connection, bool answers, params string[] databases)
    {
        var server = Server(connection.PackageId, connection.Id, answers);
        server = server with { Connection = connection, Declared = server.Declared with { User = connection.User, Host = connection.Host, Port = connection.Port } };
        Added.Add(server);
        Content[Key(server)] = [.. databases];

        return server;
    }

    public Task<IReadOnlyList<DatabaseServer>> AddedAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DatabaseServer>>([.. Added]);

    public Task<IReadOnlyList<DatabaseKind>> KindsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DatabaseKind>>([.. Kinds]);

    public Task<OperationResult<IReadOnlyList<string>>> TryAsync(
        DatabaseConnection connection, DatabaseServer? server, CancellationToken cancellationToken = default)
    {
        Tried.Add(connection);

        return Task.FromResult(Failing.Contains("try")
            ? OperationResult<IReadOnlyList<string>>.Failure(Problem.Error(ProblemCodes.DatabaseCommandFailed, "client", "Access denied for this user"))
            : OperationResult<IReadOnlyList<string>>.Success(["shop"]));
    }

    public Task<DatabaseServer?> ServerAsync(PackageId package, string version, CancellationToken cancellationToken = default) =>
        Task.FromResult(Servers.Concat(Added).FirstOrDefault(server => server.PackageId == package && server.Version == version));

    /// <summary>How often a server was asked, for which a program is started each time.</summary>
    public int Listed { get; private set; }

    public Task<OperationResult<IReadOnlyList<string>>> ListAsync(DatabaseServer server, CancellationToken cancellationToken = default)
    {
        Listed++;

        return Task.FromResult(Failing.Contains("list")
            ? OperationResult<IReadOnlyList<string>>.Failure(Refusal)
            : OperationResult<IReadOnlyList<string>>.Success([.. Content[Key(server)]]));
    }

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

    public async Task<OperationResult> MayMakeAsync(DatabaseServer server)
    {
        var name = $"devserver_check_{Operations.Count}";
        var made = await MakeAsync(server, name);
        return made.IsSuccess ? await RemoveAsync(server, name) : made;
    }

    public async Task<OperationResult<string>> CreateLikeAsync(
        DatabaseServer server, string wanted, string file, CancellationToken cancellationToken = default)
    {
        MadeLike.Add(Path.GetFileName(file));
        var created = await CreateAsync(server, wanted, cancellationToken);

        return created.Value is { } name && !KeepsOptions ? OperationResult<string>.SuccessWithProblems(name, NotKept) : created;
    }

    public async Task<OperationResult> MakeLikeAsync(
        DatabaseServer server, string database, string file, CancellationToken cancellationToken = default)
    {
        MadeLike.Add(Path.GetFileName(file));
        var made = await MakeAsync(server, database, cancellationToken);

        return made.IsSuccess && !KeepsOptions ? OperationResult.SuccessWithProblems(NotKept) : made;
    }

    private static Problem NotKept => Problem.Warning(ProblemCodes.DatabaseOptionsNotKept);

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

    /// <summary>What a file from elsewhere says about where it goes.</summary>
    public DatabaseFileContent FileContent { get; set; } = new([], []);

    /// <summary>Why a file from elsewhere is refused, or null.</summary>
    public Problem? FileRefusal { get; set; }

    /// <summary>The databases with nothing in them.</summary>
    public HashSet<string> Empty { get; } = new(StringComparer.Ordinal);

    public Task<OperationResult<bool>> IsEmptyAsync(DatabaseServer server, string database, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult<bool>.Success(Empty.Contains(database)));

    public Task<OperationResult<DatabaseFileContent>> InspectAsync(
        DatabaseServer server, string file, IProgress<DatabaseFileProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        progress?.Report(new DatabaseFileProgress(1, 2));
        return Task.FromResult(FileRefusal is { } refusal
            ? OperationResult<DatabaseFileContent>.Failure(refusal)
            : OperationResult<DatabaseFileContent>.Success(FileContent));
    }

    public Task<OperationResult> ImportAsync(
        DatabaseServer server, string database, string file, IProgress<DatabaseFileProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        progress?.Report(new DatabaseFileProgress(1, 2));
        var done = Done($"import {database} {Path.GetFileName(file)}");
        return Task.FromResult(cancellationToken.IsCancellationRequested ? OperationResult.Cancelled() : done);
    }

    private OperationResult Done(string operation)
    {
        Operations.Add(operation);
        Doing?.Invoke(operation);
        return Failing.Any(start => operation.StartsWith(start, StringComparison.Ordinal))
            ? OperationResult.Failure(Refusal)
            : OperationResult.Success();
    }

    private static Problem Refusal => Problem.Error(ProblemCodes.DatabaseCommandFailed);

    private static string Key(DatabaseServer server) => $"{server.PackageId.Value} {server.Version}";
}
