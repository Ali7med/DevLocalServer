using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.VersionManager;

namespace DevServer.Core.Capabilities;

/// <inheritdoc />
public sealed class InstalledServices : IInstalledServices
{
    private readonly IPackageIndexSource _catalog;
    private readonly IVersionManager _versions;
    private readonly IPackageConfigurationStore _configuration;
    private readonly IOutsideServers? _outside;

    public InstalledServices(
        IPackageIndexSource catalog,
        IVersionManager versions,
        IPackageConfigurationStore configuration,
        IOutsideServers? outside = null)
    {
        _outside = outside;
        _catalog = catalog;
        _versions = versions;
        _configuration = configuration;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<InstalledService>> ListAsync(CancellationToken cancellationToken = default) =>
        await DescribeAsync(
            await _versions.AllInstalledAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<IReadOnlyList<InstalledService>> EverythingAsync(CancellationToken cancellationToken = default) =>
        [.. await ListAsync(cancellationToken).ConfigureAwait(false), .. await OutsideAsync(cancellationToken).ConfigureAwait(false)];

    /// <inheritdoc />
    public async Task<IReadOnlyList<InstalledService>> OfAsync(PackageId package, CancellationToken cancellationToken = default) =>
        (await OutsideAsync(cancellationToken).ConfigureAwait(false)).Where(entry => entry.Record.PackageId == package).ToArray() is { Length: > 0 } others
            ? others
            : await DescribeAsync(
                await _versions.InstalledAsync(package, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);

    private async Task<IReadOnlyList<InstalledService>> OutsideAsync(CancellationToken cancellationToken) =>
        _outside is null ? [] : await _outside.ListAsync(cancellationToken).ConfigureAwait(false);

    private async Task<IReadOnlyList<InstalledService>> DescribeAsync(
        IReadOnlyList<InstallationRecord> records,
        CancellationToken cancellationToken)
    {
        if (records.Count == 0)
        {
            return [];
        }

        var known = (await _catalog.ReadAsync(cancellationToken).ConfigureAwait(false)).Value ?? [];
        var places = known.Index().ToDictionary(entry => entry.Item.PackageId, entry => entry.Index);
        var found = new List<InstalledService>(records.Count);

        // A stable sort, so the versions of one Package stay as the Version Manager ordered them.
        foreach (var record in records.OrderBy(record => places.GetValueOrDefault(record.PackageId, int.MaxValue)))
        {
            var settings = await _configuration
                .ReadAsync(record.PackageId, record.Version, record.InstallRoot, cancellationToken)
                .ConfigureAwait(false);

            // A reading that was stopped answers without settings, and nobody may take that for an answer.
            cancellationToken.ThrowIfCancellationRequested();

            found.Add(new InstalledService
            {
                Subject = ServiceSubjectFactory.Of(record, settings.Value),
                Settings = settings,
                Package = places.TryGetValue(record.PackageId, out var place) ? known[place] : null,
            });
        }

        return found;
    }
}
