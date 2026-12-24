using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Packages.Declarations;

/// <summary>How a Package serves one site per Project, as its declaration writes it (CR-53).</summary>
public sealed record SitesDeclaration
{
    public required string Template { get; init; }

    /// <summary>The file sites are written to, starting at <c>{root}</c>.</summary>
    public required string File { get; init; }

    /// <summary>The settings file that reads <see cref="File"/>, starting at <c>{root}</c>.</summary>
    public required string IncludedBy { get; init; }

    public IReadOnlyList<string> PublicFolders { get; init; } = [];

    /// <summary>One site over HTTPS, written after <see cref="Template"/>, or null when there is none (CR-55).</summary>
    public string? SecureTemplate { get; init; }

    /// <summary>For a Project that a program of its own answers for (CR-79).</summary>
    public string? AppTemplate { get; init; }

    public string? SecureAppTemplate { get; init; }

    /// <summary>What HTTPS needs once, before every site, or null when it needs nothing.</summary>
    public string? SecureServerTemplate { get; init; }

    /// <summary>Refuses every name that is no site's, written after all of them.</summary>
    public string? UnknownTemplate { get; init; }

    public string? SecureUnknownTemplate { get; init; }

    /// <summary>A page as a folder of the web server's own address, or null when there is none (CR-56).</summary>
    public string? FolderTemplate { get; init; }

    /// <summary>The file those are written to, starting at <c>{root}</c>.</summary>
    public string? FoldersFile { get; init; }
}

/// <summary>Resolves the declared sites of one installation.</summary>
public sealed class DeclaredSiteSource : IDeclaredSiteSource
{
    internal const string RootPrefix = "{root}/";

    /// <summary>
    /// From a port to its HTTPS one: 80 to 443, 8080 to 8443, 8081 to 8444. Derived, so that there
    /// is no second port to ask for and none to disagree with.
    /// </summary>
    private const int SecurePortDistance = 443 - 80;

    private readonly PackageCatalogProvider _provider;
    private readonly IServiceEndpointSource _endpoints;

    public DeclaredSiteSource(PackageCatalogProvider provider, IServiceEndpointSource endpoints)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(endpoints);

        _provider = provider;
        _endpoints = endpoints;
    }

    /// <inheritdoc />
    public DeclaredSites? Sites(InstallationRecord record, IReadOnlyDictionary<string, string> configurationValues)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(configurationValues);

        if (!_provider.IsLoaded ||
            _provider.Current.Find(record.PackageId).Value is not { Sites: { } sites } declaration ||
            _endpoints.Endpoints(record.PackageId, configurationValues) is not [{ } endpoint, ..])
        {
            return null;
        }

        return new DeclaredSites
        {
            Template = sites.Template,
            File = InRoot(record, sites.File),
            IncludedBy = InRoot(record, sites.IncludedBy),
            InstallRoot = record.InstallRoot,
            Port = endpoint.Port,
            PublicFolders = sites.PublicFolders,
            SecurePort = sites.SecureTemplate is not null && endpoint.Port + SecurePortDistance <= 65535
                ? endpoint.Port + SecurePortDistance
                : null,
            SecureTemplate = sites.SecureTemplate,
            AppTemplate = sites.AppTemplate,
            SecureAppTemplate = sites.SecureAppTemplate,
            SecureServerTemplate = sites.SecureServerTemplate,
            UnknownTemplate = sites.UnknownTemplate,
            SecureUnknownTemplate = sites.SecureUnknownTemplate,
            FolderTemplate = sites.FolderTemplate,
            FoldersFile = sites.FoldersFile is { } folders ? InRoot(record, folders) : null,
            Runtimes = [.. declaration.DependsOn.Select(dependency => dependency.PackageId)],
            RuntimeAddress = configurationValues.GetValueOrDefault(DeclaredRuntimeAddressSource.RuntimeAddressPlaceholder),
        };
    }

    private static string InRoot(InstallationRecord record, string path) =>
        Path.Combine(record.InstallRoot, path[RootPrefix.Length..].Replace('/', Path.DirectorySeparatorChar));
}
