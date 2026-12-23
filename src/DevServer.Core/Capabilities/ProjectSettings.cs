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
        string? database,
        bool withSecrets,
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

        foreach (var supplied in environment?.Supplies ?? [])
        {
            if (await _databases.ServerAsync(supplied.PackageId, supplied.Version, cancellationToken).ConfigureAwait(false) is { } server)
            {
                // Without a database of its own the Project keeps the one its file already names.
                if (database is null)
                {
                    continue;
                }

                values["database"] = database;
                values["user"] = server.Declared.User;
            }

            var subject = await ServiceSubjectFactory
                .ResolveAsync(supplied.PackageId, supplied.Version, _versions, _configuration, Component, cancellationToken)
                .ConfigureAwait(false);

            if (subject.Value is { } resolved)
            {
                packages.Add((supplied.PackageId, resolved.ConfigurationValues));
            }
        }

        var written = new Dictionary<string, string>(ProjectSettingsValues.Of(file, values, packages), StringComparer.Ordinal);

        foreach (var secret in withSecrets ? file.Secrets : [])
        {
            written[secret] = RandomNumberGenerator.GetString(SecretLetters, SecretLength);
        }

        return await _builder.WriteSettingsAsync(known.Location, file, written, cancellationToken).ConfigureAwait(false);
    }
}
