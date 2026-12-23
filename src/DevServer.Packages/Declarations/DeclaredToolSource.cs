using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Packages.Declarations;

/// <summary>What makes a Package a page to open in a browser (CR-56).</summary>
public sealed record ToolDeclaration
{
    /// <summary>The first part of its address.</summary>
    public required string Host { get; init; }

    /// <summary>Where the list of databases is written, inside the installation.</summary>
    public required string ConnectionsFile { get; init; }

    public required IReadOnlyList<ToolConnection> Connections { get; init; }
}

/// <summary>Reads which Packages are pages out of the catalog.</summary>
public sealed class DeclaredToolSource : IDeclaredToolSource
{
    private readonly PackageCatalogProvider _provider;

    public DeclaredToolSource(PackageCatalogProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        _provider = provider;
    }

    public DeclaredTool? Tool(InstallationRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (!_provider.IsLoaded ||
            _provider.Current.Find(record.PackageId).Value is not { Tool: { } tool } declaration)
        {
            return null;
        }

        return new DeclaredTool
        {
            PackageId = declaration.Id,
            Name = declaration.Name,
            Host = tool.Host,
            Folder = record.InstallRoot,
            ConnectionsFile = Path.Combine(
                record.InstallRoot,
                tool.ConnectionsFile[DeclaredSiteSource.RootPrefix.Length..].Replace('/', Path.DirectorySeparatorChar)),
            Connections = tool.Connections,
        };
    }

    public IReadOnlyList<PackageId> Tools() => [.. Declared().Select(declaration => declaration.Id)];

    public IReadOnlyList<string> Hosts() => [.. Declared().Select(declaration => declaration.Tool!.Host)];

    public bool Manages(PackageId database) =>
        Declared().Any(declaration => declaration.Tool!.Connections.Any(connection => connection.Database == database));

    /// <inheritdoc />
    public DeclaredPage? Page(PackageId package) =>
        _provider.IsLoaded && _provider.Current.Find(package).Value is { Page: { } path } declaration
            ? new DeclaredPage(declaration.Name, path)
            : null;

    private IEnumerable<PackageDeclaration> Declared() =>
        _provider.IsLoaded ? _provider.Current.Declarations.Where(declaration => declaration.Tool is not null) : [];
}
