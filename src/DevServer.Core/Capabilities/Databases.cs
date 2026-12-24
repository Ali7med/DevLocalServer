using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <summary>Works with the databases inside the installed servers, through their own programs.</summary>
public sealed class Databases : IDatabases
{
    private const string Component = "Databases";

    private readonly IPackageIndexSource _catalog;
    private readonly IVersionManager _versions;
    private readonly IPackageConfigurationStore _configuration;
    private readonly IServiceOperations _services;
    private readonly IDeclaredDatabaseSource _declared;
    private readonly IDatabaseCommands _commands;

    public Databases(
        IPackageIndexSource catalog,
        IVersionManager versions,
        IPackageConfigurationStore configuration,
        IServiceOperations services,
        IDeclaredDatabaseSource declared,
        IDatabaseCommands commands)
    {
        _catalog = catalog;
        _versions = versions;
        _configuration = configuration;
        _services = services;
        _declared = declared;
        _commands = commands;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DatabaseServer>> ServersAsync(CancellationToken cancellationToken = default)
    {
        var listed = await _catalog.ReadAsync(cancellationToken).ConfigureAwait(false);
        var servers = new List<DatabaseServer>();

        foreach (var package in (listed.Value ?? []).Where(package => package.Type == PackageType.DatabaseServer))
        {
            foreach (var record in await _versions.InstalledAsync(package.PackageId, cancellationToken).ConfigureAwait(false))
            {
                if (await DescribeAsync(package.Name, record.PackageId, record.Version, cancellationToken).ConfigureAwait(false) is { } server)
                {
                    servers.Add(server);
                }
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
        var listed = await _catalog.ReadAsync(cancellationToken).ConfigureAwait(false);

        return (listed.Value ?? []).FirstOrDefault(entry => entry.PackageId == package) is { } known
            ? await DescribeAsync(known.Name, package, version, cancellationToken).ConfigureAwait(false)
            : null;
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
    public Task<OperationResult> MakeAsync(
        DatabaseServer server,
        string database,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);

        return RunAsync(server, server.Declared.Create, database, cancellationToken);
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
    public Task<OperationResult> LoadAsync(
        DatabaseServer server,
        string database,
        string file,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);

        return Request(server, server.Declared.Load, database) is { } request
            ? _commands.LoadAsync(request, file, cancellationToken)
            : Task.FromResult(Unusable(database));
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
            : null;

    private static OperationResult Unusable(string database) =>
        OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseNameUnusable, database));

    private async Task<DatabaseServer?> DescribeAsync(
        string name,
        PackageId package,
        string version,
        CancellationToken cancellationToken)
    {
        var resolved = await ServiceSubjectFactory
            .ResolveAsync(package, version, _versions, _configuration, Component, cancellationToken)
            .ConfigureAwait(false);

        if (resolved.Value is not { } subject ||
            _declared.Server(subject.Installation, subject.ConfigurationValues) is not { } declared)
        {
            return null;
        }

        var status = await _services.StatusAsync(subject, cancellationToken).ConfigureAwait(false);

        return new DatabaseServer
        {
            PackageId = package,
            Version = version,
            Name = name,
            IsRunning = status.IsRunning,
            Declared = declared,
        };
    }
}
