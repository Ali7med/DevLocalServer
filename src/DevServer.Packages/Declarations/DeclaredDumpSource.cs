using System.IO;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Packages.Declarations;

/// <summary>The <c>dumps</c> section: two files inside the installation (CR-72).</summary>
public sealed record DumpsDeclaration(string Script, string Watch);

/// <inheritdoc cref="IDeclaredDumpSource"/>
public sealed class DeclaredDumpSource : IDeclaredDumpSource
{
    private readonly PackageCatalogProvider _provider;

    public DeclaredDumpSource(PackageCatalogProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        _provider = provider;
    }

    public DeclaredDumpHook? Hook(InstallationRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return _provider.IsLoaded && _provider.Current.Find(record.PackageId).Value?.Dumps is { } dumps
            ? new DeclaredDumpHook(Resolve(dumps.Script), Resolve(dumps.Watch))
            : null;

        string Resolve(string file) => Path.GetFullPath(file[DeclaredSiteSource.RootPrefix.Length..], record.InstallRoot);
    }
}
