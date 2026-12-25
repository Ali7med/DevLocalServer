using System.Security.Cryptography;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <summary>Writes a Project's own settings file from what its Environment supplies.</summary>
public sealed class ProjectSettings : IProjectSettings
{
    private const string Component = "ProjectSettings";

    private const int SecretLength = 64;

    /// <summary>No quote, backslash, dollar sign or hash, which one of the formats could misread.</summary>
    private const string SecretLetters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789!@%^&*()-_[]{}<>~+=,.;:/?|";

    private static readonly IReadOnlyDictionary<string, string> NoValues = new Dictionary<string, string>(StringComparer.Ordinal);

    private readonly IProjectOperations _projects;
    private readonly IEnvironmentOperations _environments;
    private readonly IProjectTypeSource _types;
    private readonly IProjectSites _sites;
    private readonly IVersionManager _versions;
    private readonly IPackageConfigurationStore _configuration;
    private readonly IDatabases _databases;
    private readonly IProjectBuilder _builder;

    public ProjectSettings(
        IProjectOperations projects,
        IEnvironmentOperations environments,
        IProjectTypeSource types,
        IProjectSites sites,
        IVersionManager versions,
        IPackageConfigurationStore configuration,
        IDatabases databases,
        IProjectBuilder builder)
    {
        _projects = projects;
        _environments = environments;
        _types = types;
        _sites = sites;
        _versions = versions;
        _configuration = configuration;
        _databases = databases;
        _builder = builder;
    }

    /// <inheritdoc />
    public async Task<OperationResult> WriteAsync(
        ProjectId projectId,
        ProjectDatabase? database,
        ProjectSettingsUse use,
        CancellationToken cancellationToken = default)
    {
        var project = await _projects.GetAsync(projectId, cancellationToken).ConfigureAwait(false);
        var types = await _types.ReadAsync(cancellationToken).ConfigureAwait(false);

        if (project.Value is not { } known)
        {
            return OperationResult.Failure([.. project.Problems]);
        }

        if (types.Value?.FirstOrDefault(type => type.Type == known.Type)?.Settings is not { } file)
        {
            return OperationResult.Success();
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal) { ["name"] = known.Name };
        var packages = new List<(PackageId, IReadOnlyDictionary<string, string>)>();
        var addresses = await _sites.AddressesAsync(cancellationToken).ConfigureAwait(false);

        if (addresses.TryGetValue(projectId, out var address))
        {
            values["address"] = address.AbsoluteUri.TrimEnd('/');
        }

        var assigned = await _projects.AssignedEnvironmentAsync(projectId, cancellationToken).ConfigureAwait(false);
        var environment = assigned.Value is { } id
            ? (await _environments.GetAsync(id, cancellationToken).ConfigureAwait(false)).Value
            : null;

        // Of a Project that was used elsewhere only the database is set: its mail is the user's.
        foreach (var supplied in use == ProjectSettingsUse.New ? environment?.Supplies ?? [] : [])
        {
            if (await _databases.ServerAsync(supplied.PackageId, supplied.Version, cancellationToken).ConfigureAwait(false) is null)
            {
                await AddAsync(supplied.PackageId, supplied.Version).ConfigureAwait(false);
            }
        }

        if (database is not null &&
            await _databases.ServerAsync(database.Package, database.Version, cancellationToken).ConfigureAwait(false) is { } server)
        {
            values["database"] = database.Name;
            values["user"] = server.Declared.User;

            // The one the user gave for this server, or none (CR-109). The project signs in as this application does.
            values["password"] = server.Connection?.Password ?? string.Empty;
            values["login"] = values["password"].Length == 0
                ? Uri.EscapeDataString(server.Declared.User)
                : $"{Uri.EscapeDataString(server.Declared.User)}:{Uri.EscapeDataString(values["password"])}";
            await AddAsync(database.Package, database.Version).ConfigureAwait(false);
        }

        var written = new Dictionary<string, string>(ProjectSettingsValues.Of(file, use == ProjectSettingsUse.Moved ? file.Moved : file.Values, values, packages), StringComparer.Ordinal);

        foreach (var (name, value) in use == ProjectSettingsUse.New && !values.ContainsKey("database") ? file.Without : NoValues)
        {
            written[name] = value;
        }

        foreach (var secret in use == ProjectSettingsUse.New ? file.Secrets : [])
        {
            written[secret] = RandomNumberGenerator.GetString(SecretLetters, SecretLength);
        }

        return await _builder.WriteSettingsAsync(known.Location, file, written, cancellationToken).ConfigureAwait(false);

        async Task AddAsync(PackageId package, string version)
        {
            var subject = await ServiceSubjectFactory
                .ResolveAsync(package, version, _versions, _configuration, Component, cancellationToken)
                .ConfigureAwait(false);

            if (subject.Value is { } resolved)
            {
                packages.Add((package, resolved.ConfigurationValues));
            }
        }
    }

    /// <inheritdoc />
    public async Task<OperationResult> MovePortAsync(
        PackageId package,
        int from,
        int to,
        CancellationToken cancellationToken = default)
    {
        var types = (await _types.ReadAsync(cancellationToken).ConfigureAwait(false)).Value ?? [];
        var problems = new List<Problem>();

        foreach (var project in await _projects.ListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (types.FirstOrDefault(type => type.Type == project.Type)?.Settings is not { } file)
            {
                continue;
            }

            foreach (var part in file.With.Where(part => part.Packages.Contains(package)))
            {
                var said = await _builder.ReadSettingsAsync(project.Location, file, [.. part.Values.Keys], cancellationToken).ConfigureAwait(false);

                // The host is written in some kinds as a value of its own. It has to be this computer.
                var isHere = part.Values
                    .Where(value => !value.Value.Contains('{', StringComparison.Ordinal) && value.Value.StartsWith("127.", StringComparison.Ordinal))
                    .All(value => said.GetValueOrDefault(value.Key) is { } host && (host == value.Value || host == "localhost"));

                var moved = new Dictionary<string, string>(StringComparer.Ordinal);

                foreach (var (name, template) in isHere ? part.Values : NoValues)
                {
                    if (said.GetValueOrDefault(name) is { } value && SettingsTemplate.WithPort(template, value, from, to) is { } other)
                    {
                        moved[name] = other;
                    }
                }

                if (moved.Count > 0)
                {
                    var written = await _builder.WriteSettingsAsync(project.Location, file, moved, cancellationToken).ConfigureAwait(false);
                    problems.AddRange(written.Problems);
                }
            }
        }

        return problems.Count == 0 ? OperationResult.Success() : OperationResult.SuccessWithProblems([.. problems]);
    }
}
