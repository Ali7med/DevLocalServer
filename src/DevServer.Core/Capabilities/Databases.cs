using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <summary>Works with the databases inside the installed servers, through their own programs.</summary>
public sealed class Databases : IDatabases
{
    private const string Component = "Databases";

    private readonly IInstalledServices _installed;
    private readonly IServiceOperations _services;
    private readonly IDeclaredDatabaseSource _declared;
    private readonly IDatabaseCommands _commands;
    private readonly IDatabaseConnections? _connections;
    private readonly IAddressProbe? _probe;

    public Databases(
        IInstalledServices installed,
        IServiceOperations services,
        IDeclaredDatabaseSource declared,
        IDatabaseCommands commands,
        IDatabaseConnections? connections = null,
        IAddressProbe? probe = null)
    {
        _connections = connections;
        _probe = probe;
        _installed = installed;
        _services = services;
        _declared = declared;
        _commands = commands;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DatabaseServer>> ServersAsync(CancellationToken cancellationToken = default)
    {
        var servers = new List<DatabaseServer>();

        foreach (var entry in (await _installed.EverythingAsync(cancellationToken).ConfigureAwait(false))
            .Where(entry => entry.Package?.Type == PackageType.DatabaseServer))
        {
            if (await DescribeAsync(entry.Name, entry.Subject, cancellationToken).ConfigureAwait(false) is { } server)
            {
                servers.Add(server);
            }
        }

        return servers;
    }

    /// <inheritdoc />
    public async Task<DatabaseServer?> ServerAsync(
        PackageId package,
        string version,
        CancellationToken cancellationToken = default)
    {
        if (Added.FirstOrDefault(connection => connection.PackageId == package && connection.Id == version) is { } added)
        {
            return await DescribeAsync(added, await InstalledAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        }

        var installed = await _installed.OfAsync(package, cancellationToken).ConfigureAwait(false);

        return installed.FirstOrDefault(entry => entry.Package is not null && entry.Record.Version == version) is { } found
            ? await DescribeAsync(found.Name, found.Subject, cancellationToken).ConfigureAwait(false)
            : null;
    }

    private IEnumerable<DatabaseConnection> Added => _connections?.Current.Where(connection => connection.IsAdded) ?? [];

    /// <inheritdoc />
    public async Task<IReadOnlyList<DatabaseServer>> AddedAsync(CancellationToken cancellationToken = default)
    {
        var added = Added.ToList();

        if (added.Count == 0)
        {
            return [];
        }

        var installed = await InstalledAsync(cancellationToken).ConfigureAwait(false);

        // At the same time: one that does not answer is waited for, and the others are not to wait with it.
        return await Task.WhenAll(added.Select(connection => DescribeAsync(connection, installed, cancellationToken))).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DatabaseKind>> KindsAsync(CancellationToken cancellationToken = default)
    {
        // Everything is asked for, because that is when the kinds that somebody else installs are read.
        var installed = (await _installed.EverythingAsync(cancellationToken).ConfigureAwait(false)).Select(entry => entry.Record.PackageId).ToHashSet();

        return [.. _declared.Kinds().Select(kind => kind.IsOutside ? kind : kind with { IsInstalled = installed.Contains(kind.Needs ?? kind.PackageId) })];
    }

    /// <inheritdoc />
    public async Task<OperationResult<IReadOnlyList<string>>> TryAsync(
        DatabaseConnection connection,
        DatabaseServer? server,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (server is null)
        {
            var added = await DescribeAsync(connection, await InstalledAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);

            return added.IsRunning
                ? await ListAsync(added, cancellationToken).ConfigureAwait(false)
                : OperationResult<IReadOnlyList<string>>.Failure(added.Absence);
        }

        return (await _installed.OfAsync(server.PackageId, cancellationToken).ConfigureAwait(false)).FirstOrDefault(entry => entry.Record.Version == server.Version) is { } found &&
            _declared.Server(found.Subject.Installation, found.Subject.ConfigurationValues, connection) is { } declared
            ? await ListAsync(server with { Declared = declared }, cancellationToken).ConfigureAwait(false)
            : OperationResult<IReadOnlyList<string>>.Failure(Problem.Error(ProblemCodes.DatabaseProgramMissing, server.Name));
    }

    /// <summary>
    /// What is installed from here with databases in it, the newest of each kind first. Everything is asked for, because
    /// that is when the kinds that somebody else installs are read.
    /// </summary>
    private async Task<IReadOnlyList<InstalledService>> InstalledAsync(CancellationToken cancellationToken) =>
        [.. (await _installed.EverythingAsync(cancellationToken).ConfigureAwait(false))
            .Where(entry => entry.Package?.Type == PackageType.DatabaseServer && entry.Record.Outside is null)];

    private async Task<DatabaseServer> DescribeAsync(
        DatabaseConnection connection,
        IReadOnlyList<InstalledService> installed,
        CancellationToken cancellationToken)
    {
        // The newest programs read what every older server writes.
        var programs = installed.FirstOrDefault(entry => entry.Record.PackageId == connection.PackageId);
        var declared = _declared.Elsewhere(connection) ??
            (programs is null ? null : _declared.Server(programs.Subject.Installation, programs.Subject.ConfigurationValues, connection));

        if (declared is not null && await PlacedAsync(declared, cancellationToken).ConfigureAwait(false) is var (placed, isThere))
        {
            declared = isThere ? placed : null;
        }

        var nothing = new DatabaseCommand(string.Empty, []);

        var server = new DatabaseServer
        {
            PackageId = connection.PackageId,
            Version = connection.Id,
            Name = _declared.Kinds().FirstOrDefault(kind => kind.PackageId == connection.PackageId)?.Name ?? programs?.Name ?? connection.PackageId.Value,
            Connection = connection,
            HasPrograms = declared is not null,
            IsRunning = declared is not null && connection.Port > 0 &&
                (_probe is null || await _probe.AnswersAsync(connection.Host, connection.Port, cancellationToken).ConfigureAwait(false)),
            Declared = declared ?? new DeclaredDatabaseServer
            {
                User = connection.User, Host = connection.Host, Port = connection.Port, Own = [],
                List = nothing, Create = nothing, Remove = nothing, Save = nothing, Load = nothing,
            },
        };

        if (declared is null || connection.Port > 0)
        {
            return server;
        }

        // There is no port to knock at, so it is signed in to.
        var listed = await ListAsync(server, cancellationToken).ConfigureAwait(false);

        return server with { IsRunning = listed.IsSuccess, Refusal = listed.Problems.Count > 0 ? listed.Problems[0] : null };
    }

    /// <inheritdoc />
    public async Task<OperationResult<IReadOnlyList<string>>> ListAsync(
        DatabaseServer server,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);

        var written = await _commands
            .RunAsync(new DatabaseCommandRequest(server.Declared.List, server.Declared.Environment), cancellationToken)
            .ConfigureAwait(false);

        return written.IsCancelled ? OperationResult<IReadOnlyList<string>>.Cancelled()
            : written.Value is { } text
            ? OperationResult<IReadOnlyList<string>>.Success(
                [.. text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(name => !server.Declared.Own.Contains(name, StringComparer.OrdinalIgnoreCase))])
            : OperationResult<IReadOnlyList<string>>.Failure([.. written.Problems]);
    }

    /// <inheritdoc />
    public Task<OperationResult<string>> CreateAsync(
        DatabaseServer server,
        string wanted,
        CancellationToken cancellationToken = default) =>
        CreateAsync(server, wanted, name => MakeAsync(server, name, CancellationToken.None), cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult<string>> CreateLikeAsync(
        DatabaseServer server,
        string wanted,
        string file,
        CancellationToken cancellationToken = default) =>
        CreateAsync(server, wanted, name => MakeLikeAsync(server, name, file, CancellationToken.None), cancellationToken);

    private async Task<OperationResult<string>> CreateAsync(
        DatabaseServer server,
        string wanted,
        Func<string, Task<OperationResult>> make,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);

        var there = await ListAsync(server, cancellationToken).ConfigureAwait(false);

        if (there.IsCancelled || cancellationToken.IsCancellationRequested)
        {
            return OperationResult<string>.Cancelled();
        }

        if (there.Value is not { } taken)
        {
            return OperationResult<string>.Failure([.. there.Problems]);
        }

        var basis = DatabaseName.From(wanted);
        var name = basis;

        for (var number = 2;
            taken.Concat(server.Declared.Own).Contains(name, StringComparer.OrdinalIgnoreCase);
            number++)
        {
            name = string.Create(CultureInfo.InvariantCulture, $"{basis}_{number}");
        }

        // Not stopped from here on: it is a moment's work, and the server may have made it already when its program is
        // ended. Whoever asked could not know its name then, and it would stay.
        var created = await make(name).ConfigureAwait(false);

        return created.IsSuccess
            ? OperationResult<string>.SuccessWithProblems(name, [.. created.Problems])
            : OperationResult<string>.Failure([.. created.Problems]);
    }

    /// <inheritdoc />
    public async Task<OperationResult> MayMakeAsync(DatabaseServer server)
    {
        ArgumentNullException.ThrowIfNull(server);

        var name = $"devserver_check_{Guid.NewGuid():N}";
        var made = await RunAsync(server, server.Declared.Create, name, CancellationToken.None).ConfigureAwait(false);

        // One that may make it and not remove it could not replace anything either.
        return made.IsSuccess ? await RemoveAsync(server, name, CancellationToken.None).ConfigureAwait(false) : made;
    }

    /// <inheritdoc />
    public Task<OperationResult> MakeAsync(
        DatabaseServer server,
        string database,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);

        return server.Declared.MakesItself ? Task.FromResult(OperationResult.Success()) : RunAsync(server, server.Declared.Create, database, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<OperationResult> MakeLikeAsync(
        DatabaseServer server,
        string database,
        string file,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);

        var note = await _commands.NoteAsync(file, cancellationToken).ConfigureAwait(false);

        if (note is null)
        {
            // Saved before this was kept.
            return await MakeAsync(server, database, cancellationToken).ConfigureAwait(false);
        }

        var options = DatabaseOptions.Read(note);

        if (server.Declared.CreateAs.Select(command => Filled(command, options)).FirstOrDefault(command => command is not null) is { } suited)
        {
            var made = await RunAsync(server, suited, database, cancellationToken).ConfigureAwait(false);

            if (made.IsSuccess || made.IsCancelled)
            {
                return made;
            }
        }

        // Another version or another server may not know them. Its own are better than no database.
        var plain = await MakeAsync(server, database, cancellationToken).ConfigureAwait(false);

        return plain.IsSuccess
            ? OperationResult.SuccessWithProblems(Problem.Warning(ProblemCodes.DatabaseOptionsNotKept, database, DatabaseOptions.Write(options)))
            : plain;
    }

    private static DatabaseCommand? Filled(DatabaseCommand command, IReadOnlyDictionary<string, string> options)
    {
        var arguments = command.Arguments.Select(argument => DatabaseOptions.Fill(argument, options)).OfType<string>().ToList();

        return arguments.Count == command.Arguments.Count ? command with { Arguments = arguments } : null;
    }

    /// <inheritdoc />
    public Task<OperationResult> RemoveAsync(
        DatabaseServer server,
        string database,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);

        return RunAsync(server, server.Declared.Remove, database, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<OperationResult> SaveAsync(
        DatabaseServer server,
        string database,
        string file,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);

        if (Request(server, server.Declared.Save, database) is not { } request)
        {
            return Unusable(database);
        }

        // Without an answer the backup is made all the same: it holds the data, as it always did.
        var said = server.Declared.Describe is { } describe && Request(server, describe, database) is { } question
            ? (await _commands.RunAsync(question, cancellationToken).ConfigureAwait(false)).Value
            : null;

        return await _commands
            .SaveAsync(request, file, DatabaseOptions.Write(DatabaseOptions.Read(said)), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<OperationResult> LoadAsync(
        DatabaseServer server,
        string database,
        string file,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);

        if (Request(server, server.Declared.Load, database) is not { } request)
        {
            return Unusable(database);
        }

        await MakeReadyAsync(server, cancellationToken).ConfigureAwait(false);

        return await _commands.LoadAsync(request, file, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A server can give out more than it takes in: a large value is saved and then refused. Without an answer the file
    /// is read all the same, and the server says itself what it does not take.
    /// </summary>
    private async Task MakeReadyAsync(DatabaseServer server, CancellationToken cancellationToken)
    {
        if (server.Declared.Ready is { } ready)
        {
            await _commands.RunAsync(new DatabaseCommandRequest(ready, server.Declared.Environment), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<OperationResult<bool>> IsEmptyAsync(
        DatabaseServer server,
        string database,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);

        if (server.Declared.Content is not { } content)
        {
            return OperationResult<bool>.Success(false);
        }

        if (Request(server, content, database) is not { } request)
        {
            return OperationResult<bool>.Failure([.. Unusable(database).Problems]);
        }

        var said = await _commands.RunAsync(request, cancellationToken).ConfigureAwait(false);

        return said.IsCancelled ? OperationResult<bool>.Cancelled()
            : said.Value is { } names ? OperationResult<bool>.Success(string.IsNullOrWhiteSpace(names))
            : OperationResult<bool>.Failure([.. said.Problems]);
    }

    /// <inheritdoc />
    public Task<OperationResult<DatabaseFileContent>> InspectAsync(
        DatabaseServer server,
        string file,
        IProgress<DatabaseFileProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);

        return server.Declared.Import is { } import ? _commands.InspectAsync(import, file, progress, cancellationToken)
            : server.Declared.Format is { } format ? _commands.InspectAsync(format, file, cancellationToken)
            : Task.FromResult(OperationResult<DatabaseFileContent>.Failure(Problem.Error(ProblemCodes.DatabaseImportUnsupported, server.Name)));
    }

    /// <inheritdoc />
    public async Task<OperationResult> ImportAsync(
        DatabaseServer server,
        string database,
        string file,
        IProgress<DatabaseFileProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);

        if (server.Declared.Format is not null)
        {
            // It is the server's own kind of file, whoever made it. The server reads it whole.
            return await LoadAsync(server, database, file, cancellationToken).ConfigureAwait(false);
        }

        if (server.Declared.Import is not { } import)
        {
            return OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseImportUnsupported, server.Name));
        }

        if (Request(server, import.Program, database) is not { } request)
        {
            return Unusable(database);
        }

        await MakeReadyAsync(server, cancellationToken).ConfigureAwait(false);

        return await _commands.ImportAsync(request, import, file, progress, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OperationResult> RunAsync(
        DatabaseServer server,
        DatabaseCommand command,
        string database,
        CancellationToken cancellationToken)
    {
        if (Request(server, command, database) is not { } request)
        {
            return Unusable(database);
        }

        var result = await _commands.RunAsync(request, cancellationToken).ConfigureAwait(false);

        return result.IsSuccess ? OperationResult.Success()
            : result.IsCancelled ? OperationResult.Cancelled()
            : OperationResult.Failure([.. result.Problems]);
    }

    /// <summary>The command with the name in it, or null for a name it cannot carry.</summary>
    private static DatabaseCommandRequest? Request(DatabaseServer server, DatabaseCommand command, string database) =>
        DatabaseName.IsUsable(database) && !server.Declared.Own.Contains(database, StringComparer.OrdinalIgnoreCase)
            ? new DatabaseCommandRequest(
                command with
                {
                    Arguments = [.. command.Arguments.Select(argument => argument.Replace(
                        DeclaredDatabaseServer.DatabasePlaceholder, database, StringComparison.Ordinal))],
                },
                server.Declared.Environment)
            {
                Account = server.Declared.Account,
                Exchange = server.Declared.Exchange,
            }
            : null;

    private static OperationResult Unusable(string database) =>
        OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseNameUnusable, database));

    /// <summary>With the programs another Package brings, and whether they are there.</summary>
    private async Task<(DeclaredDatabaseServer Declared, bool HasPrograms)> PlacedAsync(DeclaredDatabaseServer declared, CancellationToken cancellationToken) =>
        declared.Programs is not { } package ? (declared, true)
        : (await _installed.OfAsync(package, cancellationToken).ConfigureAwait(false)) is [var found, ..] ? (declared.WithPrograms(found.Record.InstallRoot), true)
        : (declared, false);

    private async Task<DatabaseServer?> DescribeAsync(
        string name,
        ServiceSubject subject,
        CancellationToken cancellationToken)
    {
        if (_declared.Server(subject.Installation, subject.ConfigurationValues) is not { } declared)
        {
            return null;
        }

        (declared, var hasPrograms) = await PlacedAsync(declared, cancellationToken).ConfigureAwait(false);
        var status = await _services.StatusAsync(subject, cancellationToken).ConfigureAwait(false);

        return new DatabaseServer
        {
            PackageId = subject.Installation.PackageId,
            Version = subject.Installation.Version,
            Name = name,
            IsRunning = status.IsRunning,
            HasPrograms = hasPrograms,
            Declared = declared,
            Connection = _connections?.Current.FirstOrDefault(connection =>
                !connection.IsAdded && connection.PackageId == subject.Installation.PackageId &&
                string.Equals(connection.Id, declared.Folder ?? subject.Installation.Version, StringComparison.OrdinalIgnoreCase)),
        };
    }
}
