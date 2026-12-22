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
}

/// <summary>Resolves the declared sites of one installation.</summary>
public sealed class DeclaredSiteSource : IDeclaredSiteSource
{
    internal const string RootPrefix = "{root}/";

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
            Runtimes = [.. declaration.DependsOn.Select(dependency => dependency.PackageId)],
            RuntimeAddress = configurationValues.GetValueOrDefault(DeclaredRuntimeAddressSource.RuntimeAddressPlaceholder),
        };
    }

    private static string InRoot(InstallationRecord record, string path) =>
        Path.Combine(record.InstallRoot, path[RootPrefix.Length..].Replace('/', Path.DirectorySeparatorChar));
}
