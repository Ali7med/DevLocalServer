using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Capabilities;

/// <inheritdoc cref="IDumps"/>
public sealed class Dumps : IDumps, IDisposable
{
    /// <summary>More than this and the oldest are let go.</summary>
    internal const int Most = 300;

    private readonly IDumpListener _listener;
    private readonly IDeclaredDumpSource _declared;
    private readonly IPackageIndexSource _catalog;
    private readonly IVersionManager _versions;
    private readonly IPackageConfigurationStore _configuration;
    private readonly IApplicationSettingsService _settings;
    private readonly ILogger<Dumps> _log;
    private readonly Lock _gate = new();
    private readonly List<CaughtDump> _caught = [];

    public Dumps(
        IDumpListener listener,
        IDeclaredDumpSource declared,
        IPackageIndexSource catalog,
        IVersionManager versions,
        IPackageConfigurationStore configuration,
        IApplicationSettingsService settings,
        ILogger<Dumps> log)
    {
        _listener = listener;
        _declared = declared;
        _catalog = catalog;
        _versions = versions;
        _configuration = configuration;
        _settings = settings;
        _log = log;
        _listener.Caught += OnCaught;
    }

    public event EventHandler? Changed;

    public bool IsOn => _listener.IsOpen;

    public IReadOnlyList<CaughtDump> Caught
    {
        get
        {
            lock (_gate)
            {
                return [.. _caught];
            }
        }
    }

    public async Task RestoreAsync(CancellationToken cancellationToken = default)
    {
        if (_settings.Current.CatchDumps)
        {
            await OpenAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<OperationResult> TurnOnAsync(CancellationToken cancellationToken = default)
    {
        var opened = await OpenAsync(cancellationToken).ConfigureAwait(false);

        return opened.IsSuccess
            ? await _settings.UpdateAsync(current => current with { CatchDumps = true }, cancellationToken).ConfigureAwait(false)
            : opened;
    }

    public async Task<OperationResult> TurnOffAsync(CancellationToken cancellationToken = default)
    {
        foreach (var (_, _, hook) in await HooksAsync(cancellationToken).ConfigureAwait(false))
        {
            _listener.Withdraw(hook);
        }

        _listener.Close();

        return await _settings.UpdateAsync(current => current with { CatchDumps = false }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<DumpSources> RefreshAsync(CancellationToken cancellationToken = default)
    {
        var ready = 0;
        var needRepair = new List<ProblemFix.Repair>();

        foreach (var (record, name, hook) in await HooksAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!_listener.CanSend(hook))
            {
                var values = await _configuration
                    .ReadAsync(record.PackageId, record.Version, record.InstallRoot, cancellationToken)
                    .ConfigureAwait(false);

                needRepair.Add(new ProblemFix.Repair(
                    new ServiceSubject
                    {
                        Installation = record,
                        ConfigurationValues = values.Value?.Values ?? new Dictionary<string, string>(StringComparer.Ordinal),
                    },
                    $"{name} {record.Version}",
                    SettingsOnly: true));

                continue;
            }

            if (_listener.IsOpen)
            {
                var announced = await _listener.AnnounceAsync(hook, cancellationToken).ConfigureAwait(false);

                if (!announced.IsSuccess)
                {
                    _log.LogWarning("{Package} {Version} could not be told where to send", record.PackageId.Value, record.Version);
                    continue;
                }
            }

            ready++;
        }

        return new DumpSources(ready, needRepair);
    }

    public void Clear()
    {
        lock (_gate)
        {
            _caught.Clear();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        _listener.Caught -= OnCaught;
        _listener.Dispose();
    }

    private async Task<OperationResult> OpenAsync(CancellationToken cancellationToken)
    {
        var opened = _listener.Open();

        if (opened.IsSuccess)
        {
            await RefreshAsync(cancellationToken).ConfigureAwait(false);
        }

        return opened;
    }

    private async Task<IReadOnlyList<(InstallationRecord Record, string Name, DeclaredDumpHook Hook)>> HooksAsync(CancellationToken cancellationToken)
    {
        var found = new List<(InstallationRecord, string, DeclaredDumpHook)>();

        foreach (var package in (await _catalog.ReadAsync(cancellationToken).ConfigureAwait(false)).Value ?? [])
        {
            foreach (var record in await _versions.InstalledAsync(package.PackageId, cancellationToken).ConfigureAwait(false))
            {
                if (_declared.Hook(record) is { } hook)
                {
                    found.Add((record, package.Name, hook));
                }
            }
        }

        return found;
    }

    private void OnCaught(object? sender, CaughtDump dump)
    {
        lock (_gate)
        {
            _caught.Insert(0, dump);

            if (_caught.Count > Most)
            {
                _caught.RemoveRange(Most, _caught.Count - Most);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
