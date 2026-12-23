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

        return written.Value is { } text
            ? OperationResult<IReadOnlyList<string>>.Success(
                [.. text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(name => !server.Declared.Own.Contains(name, StringComparer.OrdinalIgnoreCase))])
            : OperationResult<IReadOnlyList<string>>.Failure([.. written.Problems]);
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> CreateAsync(
        DatabaseServer server,
        string wanted,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);

        var there = await ListAsync(server, cancellationToken).ConfigureAwait(false);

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

        var created = await RunAsync(server, server.Declared.Create, name, cancellationToken).ConfigureAwait(false);

        return created.IsSuccess
            ? OperationResult<string>.Success(name)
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
    public Task<OperationResult> RemoveAsync(
        DatabaseServer server,
        string database,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);

        return RunAsync(server, server.Declared.Remove, database, cancellationToken);
    }

    /// <inheritdoc />
    public Task<OperationResult> SaveAsync(
        DatabaseServer server,
        string database,
        string file,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);

        return Request(server, server.Declared.Save, database) is { } request
            ? _commands.SaveAsync(request, file, cancellationToken)
            : Task.FromResult(Unusable(database));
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
