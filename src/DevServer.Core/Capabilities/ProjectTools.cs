using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <summary>Finds the tools a Project's terminal should offer (CR-58).</summary>
public sealed class ProjectTools : IProjectTools
{
    private readonly IProjectStore _projects;
    private readonly IEnvironmentOperations _environments;
    private readonly IVersionManager _versions;
    private readonly IPackageIndexSource _packages;
    private readonly IDeclaredCommandSource _commands;

    public ProjectTools(
        IProjectStore projects,
        IEnvironmentOperations environments,
        IVersionManager versions,
        IPackageIndexSource packages,
        IDeclaredCommandSource commands)
    {
        _projects = projects;
        _environments = environments;
        _versions = versions;
        _packages = packages;
        _commands = commands;
    }

    /// <inheritdoc />
    public async Task<OperationResult<ProjectToolset>> ForAsync(ProjectId projectId, CancellationToken cancellationToken = default)
    {
        var project = await _projects.GetAsync(projectId, cancellationToken).ConfigureAwait(false);

        if (project.Value is not { } known)
        {
            return OperationResult<ProjectToolset>.Failure([.. project.Problems]);
        }

        var assigned = await _projects.GetAssignedEnvironmentAsync(projectId, cancellationToken).ConfigureAwait(false);
        var environment = assigned.Value is { } id
            ? (await _environments.GetAsync(id, cancellationToken).ConfigureAwait(false)).Value
            : null;

        var listed = await _packages.ReadAsync(cancellationToken).ConfigureAwait(false);
        var tools = new List<(int Order, ProjectTool Tool)>();
        var others = new List<string>();

        foreach (var package in listed.Value ?? [])
        {
            var supplied = environment?.Supplies.FirstOrDefault(candidate => candidate.PackageId == package.PackageId);

            // A web server is started, not typed, and its folder holds copies of common tools that
            // would hide the user's own. A database the Project does not use is somebody else's.
            if (package.Type == PackageType.WebServer ||
                (supplied is null && (package.Type == PackageType.DatabaseServer || package.OnlyWhereUsed)))
            {
                continue;
            }

            var installed = await _versions.InstalledAsync(package.PackageId, cancellationToken).ConfigureAwait(false);
            var record = await ChooseAsync(package.PackageId, installed, supplied?.Version, cancellationToken).ConfigureAwait(false);

            others.AddRange(installed.Where(other => other.Version != record?.Version).Select(other => other.InstallRoot));

            if (record is not null && _commands.DirectoryOf(record) is { } directory)
            {
                // The Environment first. What brings programs with everyday names comes last.
                var order = package.OnlyWhereUsed ? 3 : package.Type == PackageType.DatabaseServer ? 2 : supplied is null ? 1 : 0;
                tools.Add((order, new ProjectTool(package.Name, record.Version, directory)));
            }
        }

        return OperationResult<ProjectToolset>.Success(new ProjectToolset
        {
            Location = known.Location,
            Tools = [.. tools.OrderBy(entry => entry.Order).ThenBy(entry => entry.Tool.Name, StringComparer.Ordinal).Select(entry => entry.Tool)],
            OtherVersions = others,
        });
    }

    private async Task<InstallationRecord?> ChooseAsync(
        PackageId package, IReadOnlyList<InstallationRecord> installed, string? version, CancellationToken cancellationToken)
    {
        if (version is not null)
        {
            // Never another version: the terminal would then disagree with the site.
            return installed.FirstOrDefault(record => string.Equals(record.Version, version, StringComparison.Ordinal));
        }

        var preferred = await _versions.DefaultVersionAsync(package, cancellationToken).ConfigureAwait(false);

        return installed.FirstOrDefault(record => record.Version == preferred) ?? installed.FirstOrDefault();
    }
}
