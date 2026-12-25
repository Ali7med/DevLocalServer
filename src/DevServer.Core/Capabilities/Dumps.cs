using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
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
    private readonly IInstalledServices _installed;
    private readonly IApplicationSettingsService _settings;
    private readonly ILogger<Dumps> _log;
    private readonly Lock _gate = new();
    private readonly List<CaughtDump> _caught = [];

    public Dumps(
        IDumpListener listener,
        IDeclaredDumpSource declared,
        IInstalledServices installed,
        IApplicationSettingsService settings,
        ILogger<Dumps> log)
    {
        _listener = listener;
        _declared = declared;
        _installed = installed;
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
        foreach (var (_, hook) in await HooksAsync(cancellationToken).ConfigureAwait(false))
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

        foreach (var (entry, hook) in await HooksAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!_listener.CanSend(hook))
            {
                needRepair.Add(new ProblemFix.Repair(entry.Subject, entry.Title, SettingsOnly: true));
                continue;
            }

            if (_listener.IsOpen)
            {
                var announced = await _listener.AnnounceAsync(hook, cancellationToken).ConfigureAwait(false);

                if (!announced.IsSuccess)
                {
                    _log.LogWarning("{Package} {Version} could not be told where to send", entry.Record.PackageId.Value, entry.Record.Version);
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

    private async Task<IReadOnlyList<(InstalledService Entry, DeclaredDumpHook Hook)>> HooksAsync(CancellationToken cancellationToken)
    {
        var found = new List<(InstalledService, DeclaredDumpHook)>();

        foreach (var entry in await _installed.ListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (_declared.Hook(entry.Record) is { } hook)
            {
                found.Add((entry, hook));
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
