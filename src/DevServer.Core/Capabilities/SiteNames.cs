using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <summary>Keeps the names Windows knows in step with the Projects there are.</summary>
public sealed class SiteNames : ISiteNames
{
    private readonly IApplicationSettingsService _settings;
    private readonly IProjectStore _projects;
    private readonly IDeclaredToolSource _tools;
    private readonly IHostNames _names;

    public SiteNames(IApplicationSettingsService settings, IProjectStore projects, IDeclaredToolSource tools, IHostNames names)
    {
        _settings = settings;
        _projects = projects;
        _tools = tools;
        _names = names;
    }

    /// <inheritdoc />
    public bool IsOn => _settings.Current.ShortSiteNames;

    /// <inheritdoc />
    public async Task<OperationResult> TurnOnAsync(CancellationToken cancellationToken = default)
    {
        var written = await WriteAsync(cancellationToken).ConfigureAwait(false);

        // Only once Windows took them, or the setting would promise addresses that lead nowhere.
        return written.IsSuccess
            ? await _settings.UpdateAsync(current => current with { ShortSiteNames = true }, cancellationToken).ConfigureAwait(false)
            : written;
    }

    /// <inheritdoc />
    public async Task<OperationResult> TurnOffAsync(CancellationToken cancellationToken = default)
    {
        if (_names.HasAny())
        {
            var removed = await _names.SetAsync([], cancellationToken).ConfigureAwait(false);

            if (!removed.IsSuccess)
            {
                return removed;
            }
        }

        return await _settings.UpdateAsync(current => current with { ShortSiteNames = false }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<OperationResult> EnsureAsync(CancellationToken cancellationToken = default) =>
        IsOn ? WriteAsync(cancellationToken) : Task.FromResult(OperationResult.Success());

    private async Task<OperationResult> WriteAsync(CancellationToken cancellationToken)
    {
        var projects = await _projects.GetAllAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyCollection<string> names = [.. SiteHost.Assign(projects, _tools.Hosts()).Values.Select(SiteHost.Short)];

        return _names.Missing(names).Count == 0
            ? OperationResult.Success()
            : await _names.SetAsync(names, cancellationToken).ConfigureAwait(false);
    }
}
