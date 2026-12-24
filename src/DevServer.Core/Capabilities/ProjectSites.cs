using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <summary>Turns Projects and their Environments into sites (CR-53).</summary>
/// <remarks>
/// It reads the stores and no module, because the Service Manager asks it and that module has
/// no edges (`14` §6.11).
/// </remarks>
public sealed class ProjectSites : IProjectSites
{
    /// <summary>The Project setting that names the folder to publish.</summary>
    public const string PublicFolderKey = "publicFolder";

    private readonly IProjectStore _projects;
    private readonly IProjectConfigurationStore _projectConfiguration;
    private readonly IEnvironmentStore _environments;
    private readonly IInstalledPackageStore _installed;
    private readonly IPackageConfigurationStore _configuration;
    private readonly IDeclaredSiteSource _declared;
    private readonly IServiceEndpointSource _endpoints;
    private readonly ISitePublisher _publisher;
    private readonly ISiteReader _reader;
    private readonly IDeclaredToolSource _tools;
    private readonly IWebToolSites _toolSites;
    private readonly IApplicationSettingsService _settings;
    private readonly IHostNames _names;
    private readonly IPublicNames _public;
    private readonly IStartedProjects _started;

    public ProjectSites(
        IProjectStore projects,
        IProjectConfigurationStore projectConfiguration,
        IEnvironmentStore environments,
        IInstalledPackageStore installed,
        IPackageConfigurationStore configuration,
        IDeclaredSiteSource declared,
        IServiceEndpointSource endpoints,
        ISitePublisher publisher,
        ISiteReader reader,
        IDeclaredToolSource tools,
        IWebToolSites toolSites,
        IApplicationSettingsService settings,
        IHostNames names,
        IPublicNames publicNames,
        IStartedProjects started)
    {
        _projects = projects;
        _projectConfiguration = projectConfiguration;
        _environments = environments;
        _installed = installed;
        _configuration = configuration;
        _declared = declared;
        _endpoints = endpoints;
        _publisher = publisher;
        _reader = reader;
        _tools = tools;
        _toolSites = toolSites;
        _settings = settings;
        _names = names;
        _public = publicNames;
        _started = started;
    }

    public async Task<OperationResult<bool>> PrepareAsync(
        ServiceSubject subject,
        bool running,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subject);

        // Before every service, and not only a web server: a database that starts now has to be in
        // the list its management page reads (CR-56).
        var pages = await _toolSites.PrepareAsync(cancellationToken).ConfigureAwait(false);

        if (_declared.Sites(subject.Installation, subject.ConfigurationValues) is not { } declared)
        {
            return OperationResult<bool>.Success(false);
        }

        var projects = await _projects.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var hosts = SiteHost.Assign(projects, _tools.Hosts());
        var environments = await EnvironmentsAsync(cancellationToken).ConfigureAwait(false);

        var sites = new List<ProjectSite>();
        var problems = new List<Problem>();

        foreach (var project in projects)
        {
            if (await EnvironmentOfAsync(project.Id, environments, cancellationToken).ConfigureAwait(false) is not { } environment ||
                !environment.Supplies.Any(supplied => Supplies(supplied, subject.Installation)))
            {
                continue;
            }

            if (await SiteOfAsync(project, environment, declared, hosts[project.Id], cancellationToken).ConfigureAwait(false) is { } site)
            {
                sites.Add(site);
            }
            else
            {
                problems.Add(Problem.Warning(ProblemCodes.SiteRuntimeUnknown, project.Name));
            }
        }

        sites.AddRange(pages.Select(page => page.Site));

        var published = await _publisher.PublishAsync(declared, sites, running, cancellationToken).ConfigureAwait(false);

        problems.AddRange(published.Problems);

        return !published.IsSuccess ? OperationResult<bool>.Failure([.. problems])
            : problems.Count > 0 ? OperationResult<bool>.SuccessWithProblems(published.Value, [.. problems])
            : OperationResult<bool>.Success(published.Value);
    }

    public async Task<IReadOnlyDictionary<ProjectId, Uri>> AddressesAsync(CancellationToken cancellationToken = default)
    {
        var projects = await _projects.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var hosts = SiteHost.Assign(projects, _tools.Hosts());
        var environments = await EnvironmentsAsync(cancellationToken).ConfigureAwait(false);
        var addresses = new Dictionary<ProjectId, Uri>();

        // Only what Windows can find. A name it was not told about leads nowhere.
        IReadOnlyList<string> unknown = _settings.Current.ShortSiteNames ? _names.Missing([.. hosts.Values.Select(SiteHost.Short)]) : [];

        string HostOf(ProjectId project) =>
            _settings.Current.ShortSiteNames && !unknown.Contains(SiteHost.Short(hosts[project])) ? SiteHost.Short(hosts[project]) : hosts[project];

        foreach (var project in projects)
        {
            if (await EnvironmentOfAsync(project.Id, environments, cancellationToken).ConfigureAwait(false) is not { } environment)
            {
                continue;
            }

            foreach (var supplied in environment.Supplies)
            {
                if (await InstalledAsync(supplied, cancellationToken).ConfigureAwait(false) is { } found &&
                    _declared.Sites(found.Record, found.Values) is { } declared)
                {
                    addresses[project.Id] = declared.SecurePort is { } secure && _publisher.ServesSecurely(declared)
                        ? new UriBuilder(Uri.UriSchemeHttps, HostOf(project.Id), secure).Uri
                        : new UriBuilder(Uri.UriSchemeHttp, HostOf(project.Id), declared.Port).Uri;
                    break;
                }
            }
        }

        return addresses;
    }

    /// <inheritdoc />
    public async Task<bool> IsServedAsync(ProjectId projectId, CancellationToken cancellationToken = default)
    {
        var projects = await _projects.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var environments = await EnvironmentsAsync(cancellationToken).ConfigureAwait(false);

        if (projects.FirstOrDefault(candidate => candidate.Id == projectId) is not { } project ||
            await EnvironmentOfAsync(projectId, environments, cancellationToken).ConfigureAwait(false) is not { } environment)
        {
            return true;
        }

        var host = SiteHost.Assign(projects, _tools.Hosts())[projectId];

        foreach (var supplied in environment.Supplies)
        {
            if (await InstalledAsync(supplied, cancellationToken).ConfigureAwait(false) is { } found &&
                _declared.Sites(found.Record, found.Values) is { } declared)
            {
                return await SiteOfAsync(project, environment, declared, host, cancellationToken).ConfigureAwait(false) is { } site &&
                    await _reader.ServesAsync(declared, site, cancellationToken).ConfigureAwait(false);
            }
        }

        return true;
    }

    /// <inheritdoc />
    public async Task<bool> RefusesUnknownNamesAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
        await WebServerAsync(projectId, cancellationToken).ConfigureAwait(false) is { } declared &&
        await _reader.RefusesUnknownNamesAsync(declared, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<Uri?> OriginAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
        await WebServerAsync(projectId, cancellationToken).ConfigureAwait(false) is { } declared
            ? new UriBuilder(Uri.UriSchemeHttp, "127.0.0.1", declared.Port).Uri
            : null;

    /// <summary>The web server of the Project's Environment, or null when it has none.</summary>
    private async Task<DeclaredSites?> WebServerAsync(ProjectId projectId, CancellationToken cancellationToken)
    {
        var environments = await EnvironmentsAsync(cancellationToken).ConfigureAwait(false);

        foreach (var supplied in (await EnvironmentOfAsync(projectId, environments, cancellationToken).ConfigureAwait(false))?.Supplies ?? [])
        {
            if (await InstalledAsync(supplied, cancellationToken).ConfigureAwait(false) is { } found &&
                _declared.Sites(found.Record, found.Values) is { } declared)
            {
                return declared;
            }
        }

        return null;
    }

    /// <inheritdoc />
    public async Task<bool> NeedsAsync(
        PackageId server, string version, IReadOnlyCollection<PackageId> packages, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(packages);

        var environments = await EnvironmentsAsync(cancellationToken).ConfigureAwait(false);
        var served = 0;

        foreach (var project in await _started.StartedAsync(cancellationToken).ConfigureAwait(false))
        {
            if (await EnvironmentOfAsync(project, environments, cancellationToken).ConfigureAwait(false) is not { } environment ||
                !environment.Supplies.Any(supplied => supplied.PackageId == server && supplied.Version == version))
            {
                continue;
            }

            served++;

            if (environment.Supplies.Any(supplied => packages.Contains(supplied.PackageId)))
            {
                return true;
            }
        }

        // Started for itself and for no Project: what it is declared to need is all there is to go by.
        return served == 0;
    }

    /// <summary>The Project as its web server should know it, or null when its runtime is not usable.</summary>
    private async Task<ProjectSite?> SiteOfAsync(
        Project project,
        DevelopmentEnvironment environment,
        DeclaredSites declared,
        string host,
        CancellationToken cancellationToken)
    {
        // Unreadable settings leave the folder to be recognised, rather than the Project unserved.
        var settings = await _projectConfiguration.ReadAsync(project.Id, cancellationToken).ConfigureAwait(false);
        var port = settings.Value?.AppPort;

        // A program of the Project's own answers for it, so whatever else runs its code is not asked (CR-79).
        if ((port is null ? await RuntimeAddressAsync(environment, declared, cancellationToken).ConfigureAwait(false) : string.Empty) is not { } address)
        {
            return null;
        }

        return new ProjectSite
        {
            ProjectName = project.Name,
            Host = host,

            // Beside the other and not in its place: that one works without Windows knowing it.
            Aliases =
            [
                .. _settings.Current.ShortSiteNames ? [SiteHost.Short(host)] : Array.Empty<string>(),
                .. _public.NameOf(project.Id) is { } shared ? [shared] : Array.Empty<string>(),
            ],
            Location = project.Location,
            PublicFolder = settings.Value?.Values.GetValueOrDefault(PublicFolderKey),
            RuntimeAddress = address,
            AppPort = port,
            AppIsOnIpv6 = settings.Value?.AppIsOnIpv6 ?? false,
        };
    }

    private async Task<Dictionary<EnvironmentId, DevelopmentEnvironment>> EnvironmentsAsync(CancellationToken cancellationToken) =>
        (await _environments.GetAllAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(environment => environment.Id);

    private async Task<DevelopmentEnvironment?> EnvironmentOfAsync(
        ProjectId projectId,
        Dictionary<EnvironmentId, DevelopmentEnvironment> environments,
        CancellationToken cancellationToken)
    {
        var assigned = await _projects.GetAssignedEnvironmentAsync(projectId, cancellationToken).ConfigureAwait(false);

        return assigned.Value is { } environmentId ? environments.GetValueOrDefault(environmentId) : null;
    }

    /// <summary>
    /// Where the runtime version of this Environment listens. Two Projects on one web server
    /// can so run on two versions.
    /// </summary>
    private async Task<string?> RuntimeAddressAsync(
        DevelopmentEnvironment environment,
        DeclaredSites declared,
        CancellationToken cancellationToken)
    {
        foreach (var runtime in declared.Runtimes)
        {
            if (environment.Supplies.FirstOrDefault(supplied => supplied.PackageId == runtime) is not { } supplied)
            {
                continue;
            }

            // Supplied and not usable: the installation's own setting would quietly serve the
            // Project with a version it did not ask for.
            return await InstalledAsync(supplied, cancellationToken).ConfigureAwait(false) is { } found &&
                _endpoints.Endpoints(runtime, found.Values) is [{ } endpoint, ..]
                    ? string.Create(CultureInfo.InvariantCulture, $"127.0.0.1:{endpoint.Port}")
                    : null;
        }

        return declared.RuntimeAddress;
    }

    private async Task<(InstallationRecord Record, IReadOnlyDictionary<string, string> Values)?> InstalledAsync(
        SuppliedPackage supplied,
        CancellationToken cancellationToken)
    {
        var installed = await _installed.GetAsync(supplied.PackageId, cancellationToken).ConfigureAwait(false);

        if (installed.FirstOrDefault(record => Supplies(supplied, record)) is not { } record)
        {
            return null;
        }

        var values = await _configuration
            .ReadAsync(record.PackageId, record.Version, record.InstallRoot, cancellationToken)
            .ConfigureAwait(false);

        return (record, values.Value?.Values ?? new Dictionary<string, string>(StringComparer.Ordinal));
    }

    private static bool Supplies(SuppliedPackage supplied, InstallationRecord record) =>
        supplied.PackageId == record.PackageId &&
        string.Equals(supplied.Version, record.Version, StringComparison.Ordinal);
}
