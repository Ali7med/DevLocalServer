using System.IO;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Packages.Declarations;

/// <summary>One log a Package writes (CR-63).</summary>
public sealed record LogDeclaration(LogKind Kind, string File);

/// <summary>Reads which logs a Package writes out of the catalog.</summary>
public sealed class DeclaredLogSource : IDeclaredLogSource
{
    internal const string DataPrefix = "{" + DeclaredValueSource.DataDirectoryPlaceholder + "}/";

    private readonly PackageCatalogProvider _provider;

    public DeclaredLogSource(PackageCatalogProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        _provider = provider;
    }

    /// <inheritdoc />
    public IReadOnlyList<DeclaredLog> Logs(InstallationRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (!_provider.IsLoaded || _provider.Current.Find(record.PackageId).Value is not { } declaration)
        {
            return [];
        }

        return [.. declaration.Logs
            .Select(log => (log.Kind, Path: Resolve(log.File, record)))
            .Where(log => log.Path is not null)
            .Select(log => new DeclaredLog(log.Kind, log.Path!))];
    }

    private static string? Resolve(string file, InstallationRecord record) =>
        file.StartsWith(DeclaredSiteSource.RootPrefix, StringComparison.Ordinal)
            ? Path.GetFullPath(file[DeclaredSiteSource.RootPrefix.Length..], record.InstallRoot)
            : record.DataDirectory is { Length: > 0 } data
                ? Path.GetFullPath(file[DataPrefix.Length..], data)
                : null;
}
