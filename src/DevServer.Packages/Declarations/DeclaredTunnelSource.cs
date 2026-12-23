using System.IO;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Packages.Declarations;

/// <summary>The <c>tunnel</c> section: a program that gives a local site a public address (CR-73).</summary>
public sealed record TunnelDeclaration(
    string Executable, IReadOnlyList<string> Arguments, string NamePath, string NamePattern, string ReadyPath);

/// <inheritdoc cref="IDeclaredTunnelSource"/>
public sealed class DeclaredTunnelSource : IDeclaredTunnelSource
{
    private readonly PackageCatalogProvider _provider;

    public DeclaredTunnelSource(PackageCatalogProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        _provider = provider;
    }

    public IReadOnlyList<PackageId> Tools() => _provider.IsLoaded
        ? [.. _provider.Current.Declarations.Where(declaration => declaration.Tunnel is not null).Select(declaration => declaration.Id)]
        : [];

    public DeclaredTunnel? Tunnel(InstallationRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return _provider.IsLoaded && _provider.Current.Find(record.PackageId).Value?.Tunnel is { } tunnel
            ? new DeclaredTunnel(
                Path.GetFullPath(tunnel.Executable, record.InstallRoot),
                [.. tunnel.Arguments.Select(argument => argument.Replace(DeclaredSiteSource.RootPrefix, record.InstallRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal))],
                tunnel.NamePath,
                tunnel.NamePattern,
                tunnel.ReadyPath)
            : null;
    }
}
