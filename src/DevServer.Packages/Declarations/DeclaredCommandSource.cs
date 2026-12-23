using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Packages.Declarations;

/// <summary>
/// The folder of the program a declaration asks for its version, which is the one people type.
/// A Package without such a question keeps its program at its root.
/// </summary>
public sealed class DeclaredCommandSource : IDeclaredCommandSource
{
    private readonly PackageCatalogProvider _provider;

    public DeclaredCommandSource(PackageCatalogProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        _provider = provider;
    }

    /// <inheritdoc />
    public string? DirectoryOf(InstallationRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (!_provider.IsLoaded || _provider.Current.Find(record.PackageId).Value is not { } declaration)
        {
            return null;
        }

        // A page is opened in a browser: there is nothing in its folder to type (CR-56).
        if (declaration.Tool is not null || declaration.Page is not null)
        {
            return null;
        }

        var folder = Path.GetDirectoryName(declaration.Discovery.VersionProbe?.Executable);

        return string.IsNullOrEmpty(folder) ? record.InstallRoot : Path.Combine(record.InstallRoot, folder);
    }
}
