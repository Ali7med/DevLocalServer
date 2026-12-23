using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <summary>Starts what a page needs, in order, and answers with where it is.</summary>
public sealed class WebTools : IWebTools
{
    private readonly IWebToolSites _sites;
    private readonly IDeclaredToolSource _tools;
    private readonly IDeclaredSiteSource _webServers;
    private readonly ISitePublisher _publisher;
    private readonly IServiceOperations _services;
    private readonly IInstalledPackageStore _installed;
    private readonly IVersionManager _versions;
    private readonly IPackageConfigurationStore _configuration;
    private readonly IServiceEndpointSource _endpoints;

    public WebTools(
        IWebToolSites sites,
        IDeclaredToolSource tools,
        IDeclaredSiteSource webServers,
        ISitePublisher publisher,
        IServiceOperations services,
        IInstalledPackageStore installed,
        IVersionManager versions,
        IPackageConfigurationStore configuration,
        IServiceEndpointSource endpoints)
    {
        _sites = sites;
        _tools = tools;
        _webServers = webServers;
        _publisher = publisher;
        _services = services;
        _installed = installed;
        _versions = versions;
        _configuration = configuration;
        _endpoints = endpoints;
    }

    public bool CanManage(PackageId database) => _tools.Manages(database);

    public bool IsPage(PackageId package) => _tools.Tools().Contains(package) || _tools.Page(package) is not null;

    public async Task<Uri?> AddressAsync(PackageId tool, CancellationToken cancellationToken = default)
    {
        if (_tools.Page(tool) is { } page)
        {
            return await RunningOrFirstAsync([tool], cancellationToken).ConfigureAwait(false) is { } subject
                ? OwnAddress(subject, page)
                : null;
        }

        return await InstalledAsync(tool, cancellationToken).ConfigureAwait(false) is { } declared &&
            await WebServerAsync(cancellationToken).ConfigureAwait(false) is { } server
                ? Address(declared, server.Sites, query: string.Empty)
                : null;
    }

    public async Task<IReadOnlyList<WebTool>> ForAsync(
        PackageId database,
        CancellationToken cancellationToken = default)
    {
        // A service with a page of its own is opened from the same place as a database is.
        if (_tools.Page(database) is { } page)
        {
            return [new WebTool(database, page.Name)];
        }

        var found = new List<WebTool>();

        foreach (var packageId in _tools.Tools())
        {
            if (await InstalledAsync(packageId, cancellationToken).ConfigureAwait(false) is { } tool &&
                tool.Connections.Any(connection => connection.Database == database))
            {
                found.Add(new WebTool(packageId, tool.Name));
            }
        }

        return found;
    }

    public async Task<OperationResult<Uri>> OpenAsync(
        PackageId tool,
        ServiceSubject? database,
        CancellationToken cancellationToken = default)
    {
        if (_tools.Page(tool) is { } page)
        {
            return await OpenOwnAsync(tool, page, database, cancellationToken).ConfigureAwait(false);
        }

        if (await InstalledAsync(tool, cancellationToken).ConfigureAwait(false) is not { } declared)
        {
            return Refused(ProblemCodes.PackageNotInstalled, tool.Value);
        }

        var site = (await _sites.PrepareAsync(cancellationToken).ConfigureAwait(false))
            .FirstOrDefault(prepared => prepared.Tool.PackageId == tool);

        if (site is null)
        {
            return Refused(ProblemCodes.WebToolRuntimeMissing, declared.Name);
        }

        if (await WebServerAsync(cancellationToken).ConfigureAwait(false) is not { } server)
        {
            return Refused(ProblemCodes.WebToolServerMissing, declared.Name);
        }

        database ??= await RunningOrFirstAsync(
            [.. declared.Connections.Select(connection => connection.Database)], cancellationToken).ConfigureAwait(false);

        if (database is null)
        {
            return Refused(ProblemCodes.WebToolDatabaseMissing, declared.Name);
        }

        // The web server last: it is what makes the address answer, and it is asked even when it
        // is running, because starting it is also what puts a page installed since into it.
        foreach (var subject in new[] { database, site.Runtime, server.Subject })
        {
            var report = await StartAsync(subject, cancellationToken).ConfigureAwait(false);

            if (!report.IsRunning)
            {
                return NotStarted(report);
            }

            // Running and not serving it: a web server installed before it could serve sites
            // answers this address with its own first page, which looks like the wrong page
            // opening. One repair fixes it, and the condition says so.
            if (report.Problems.Any(problem => problem.Code == ProblemCodes.SitesNotIncluded))
            {
                return Refused(ProblemCodes.WebToolServerOutdated, report.DisplayName.Length > 0 ? report.DisplayName : report.PackageId.Value);
            }
        }

        return OperationResult<Uri>.Success(Address(declared, server.Sites, QueryFor(declared, database)));
    }

    /// <summary>Starts a service that serves its own page: this version of it when one was chosen.</summary>
    private async Task<OperationResult<Uri>> OpenOwnAsync(
        PackageId tool,
        DeclaredPage page,
        ServiceSubject? chosen,
        CancellationToken cancellationToken)
    {
        var subject = chosen?.Installation.PackageId == tool
            ? chosen
            : await RunningOrFirstAsync([tool], cancellationToken).ConfigureAwait(false);

        if (subject is null)
        {
            return Refused(ProblemCodes.PackageNotInstalled, tool.Value);
        }

        var report = await StartAsync(subject, cancellationToken).ConfigureAwait(false);

        return !report.IsRunning ? NotStarted(report)
            : OwnAddress(subject, page) is { } address ? OperationResult<Uri>.Success(address)
            : Refused(ProblemCodes.PackageConfigurationMissing, page.Name);
    }

    private Uri? OwnAddress(ServiceSubject subject, DeclaredPage page) =>
        _endpoints.Endpoints(subject.Installation.PackageId, subject.ConfigurationValues) is [{ } endpoint, ..]
            ? new UriBuilder(Uri.UriSchemeHttp, "localhost", endpoint.Port, page.Path).Uri
            : null;

    private Task<ServiceReport> StartAsync(ServiceSubject subject, CancellationToken cancellationToken) =>
        _services.StartAsync(
            new ServiceStartRequest { Subject = subject, RequestedBy = ServiceRequester.Person }, cancellationToken);

    private static OperationResult<Uri> NotStarted(ServiceReport report) =>
        OperationResult<Uri>.Failure(report.Problems.Count > 0
            ? [.. report.Problems]
            : [Problem.Error(ProblemCodes.ServiceStartFailed, report.Name.Value)]);

    /// <summary>
    /// Its own name over HTTPS when that is on. Otherwise a folder of the web server's own address,
    /// which is where people look for it, or its own name when this web server cannot do that.
    /// </summary>
    private Uri Address(DeclaredTool tool, DeclaredSites server, string query) =>
        server.SecurePort is { } secure && _publisher.ServesSecurely(server)
            ? new UriBuilder(Uri.UriSchemeHttps, tool.Host + WebToolSites.Suffix, secure) { Query = query }.Uri
            : _publisher.ServesFolders(server)
                ? new UriBuilder(Uri.UriSchemeHttp, "localhost", server.Port, tool.Host + "/") { Query = query }.Uri
                : new UriBuilder(Uri.UriSchemeHttp, tool.Host + WebToolSites.Suffix, server.Port) { Query = query }.Uri;

    /// <summary>Of these Packages, a version that is running, otherwise the first installed.</summary>
    private async Task<ServiceSubject?> RunningOrFirstAsync(
        IReadOnlyList<PackageId> packages, CancellationToken cancellationToken)
    {
        ServiceSubject? first = null;

        foreach (var package in packages)
        {
            foreach (var record in await _versions.InstalledAsync(package, cancellationToken).ConfigureAwait(false))
            {
                var subject = await SubjectAsync(record, cancellationToken).ConfigureAwait(false);

                if ((await _services.StatusAsync(subject, cancellationToken).ConfigureAwait(false)).IsRunning)
                {
                    return subject;
                }

                first ??= subject;
            }
        }

        return first;
    }

    private string QueryFor(DeclaredTool tool, ServiceSubject database)
    {
        if (tool.Connections.FirstOrDefault(connection => connection.Database == database.Installation.PackageId) is not { } connection ||
            _endpoints.Endpoints(connection.Database, database.ConfigurationValues) is not [{ } endpoint, ..])
        {
            return string.Empty;
        }

        return connection.Open.Replace(
            "{port}", endpoint.Port.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    private async Task<DeclaredTool?> InstalledAsync(PackageId packageId, CancellationToken cancellationToken) =>
        await _versions.InstalledAsync(packageId, cancellationToken).ConfigureAwait(false) is [{ } record, ..]
            ? _tools.Tool(record)
            : null;

    /// <summary>The web server to serve through: one that is running, otherwise the first installed.</summary>
    private async Task<(ServiceSubject Subject, DeclaredSites Sites)?> WebServerAsync(CancellationToken cancellationToken)
    {
        (ServiceSubject, DeclaredSites)? first = null;

        foreach (var record in await _installed.GetAllAsync(cancellationToken).ConfigureAwait(false))
        {
            var subject = await SubjectAsync(record, cancellationToken).ConfigureAwait(false);

            if (_webServers.Sites(record, subject.ConfigurationValues) is not { } sites)
            {
                continue;
            }

            if ((await _services.StatusAsync(subject, cancellationToken).ConfigureAwait(false)).IsRunning)
            {
                return (subject, sites);
            }

            first ??= (subject, sites);
        }

        return first;
    }

    private async Task<ServiceSubject> SubjectAsync(InstallationRecord record, CancellationToken cancellationToken)
    {
        var values = await _configuration
            .ReadAsync(record.PackageId, record.Version, record.InstallRoot, cancellationToken)
            .ConfigureAwait(false);

        return new ServiceSubject
        {
            Installation = record,
            ConfigurationValues = values.Value?.Values ?? new Dictionary<string, string>(StringComparer.Ordinal),
        };
    }

    private static OperationResult<Uri> Refused(string code, string component) =>
        OperationResult<Uri>.Failure(Problem.Error(code, component));
}
