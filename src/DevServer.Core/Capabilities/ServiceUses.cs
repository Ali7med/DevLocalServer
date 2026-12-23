using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;

namespace DevServer.Core.Capabilities;

/// <inheritdoc cref="IServiceUses"/>
public sealed class ServiceUses : IServiceUses
{
    private readonly IProjectOperations _projects;
    private readonly IEnvironmentOperations _environments;
    private readonly IApplicationSettingsService _settings;

    public ServiceUses(IProjectOperations projects, IEnvironmentOperations environments, IApplicationSettingsService settings)
    {
        _projects = projects;
        _environments = environments;
        _settings = settings;
    }

    /// <inheritdoc />
    public async Task<ILookup<SuppliedPackage, string>> ProjectsAsync(CancellationToken cancellationToken = default)
    {
        var environments = (await _environments.ListAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(environment => environment.Id);
        var uses = new List<(SuppliedPackage Version, string Project)>();

        foreach (var project in await _projects.ListAsync(cancellationToken).ConfigureAwait(false))
        {
            var assigned = await _projects.AssignedEnvironmentAsync(project.Id, cancellationToken).ConfigureAwait(false);

            if (assigned.Value is { } id && environments.TryGetValue(id, out var environment))
            {
                uses.AddRange(environment.Supplies.Select(version => (version, project.Name)));
            }
        }

        return uses.OrderBy(use => use.Project, StringComparer.CurrentCultureIgnoreCase).ToLookup(use => use.Version, use => use.Project);
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Last => _settings.Current.LastServices;

    /// <inheritdoc />
    public async Task RememberAsync(IReadOnlyList<string> running, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(running);

        if (running.Count > 0 && !running.SequenceEqual(Last, StringComparer.Ordinal))
        {
            await _settings.UpdateAsync(current => current with { LastServices = [.. running] }, cancellationToken).ConfigureAwait(false);
        }
    }
}
