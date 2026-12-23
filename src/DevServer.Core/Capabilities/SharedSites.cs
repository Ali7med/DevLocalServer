using System.Collections.Concurrent;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Capabilities;

/// <inheritdoc cref="IPublicNames"/>
public sealed class PublicNames : IPublicNames
{
    private readonly ConcurrentDictionary<ProjectId, string> _names = new();

    public string? NameOf(ProjectId project) => _names.GetValueOrDefault(project);

    public void Set(ProjectId project, string name) => _names[project] = name;

    public void Remove(ProjectId project) => _names.TryRemove(project, out _);
}

/// <inheritdoc cref="ISharedSites"/>
public sealed class SharedSites : ISharedSites, IDisposable
{
    private const string Component = "share";

    private readonly IDeclaredTunnelSource _declared;
    private readonly ITunnels _tunnels;
    private readonly IPublicNames _names;
    private readonly IVersionManager _versions;
    private readonly IPackageInstaller _installer;
    private readonly IProjectOperations _projects;
    private readonly IProjectSites _sites;
    private readonly ILogger<SharedSites> _log;
    private readonly ConcurrentDictionary<ProjectId, ITunnel> _open = new();
    private readonly SemaphoreSlim _one = new(1, 1);

    public SharedSites(
        IDeclaredTunnelSource declared,
        ITunnels tunnels,
        IPublicNames names,
        IVersionManager versions,
        IPackageInstaller installer,
        IProjectOperations projects,
        IProjectSites sites,
        ILogger<SharedSites> log)
    {
        _declared = declared;
        _tunnels = tunnels;
        _names = names;
        _versions = versions;
        _installer = installer;
        _projects = projects;
        _sites = sites;
        _log = log;
    }

    public event EventHandler? Changed;

    public IReadOnlyDictionary<ProjectId, Uri> Shared => _open.ToDictionary(entry => entry.Key, entry => AddressOf(entry.Value));

    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken = default) =>
        await ToolAsync(cancellationToken).ConfigureAwait(false) is not null;

    public async Task<OperationResult<Uri>> ShareAsync(
        ProjectId project, IProgress<InstallProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return _open.TryGetValue(project, out var there)
                ? OperationResult<Uri>.Success(AddressOf(there))
                : await OpenAsync(project, progress, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _one.Release();
        }
    }

    public async Task StopAsync(ProjectId project, CancellationToken cancellationToken = default)
    {
        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (!_open.TryRemove(project, out var tunnel))
            {
                return;
            }

            // First the way in, then the name: a visitor in between finds nobody.
            tunnel.Dispose();
            Changed?.Invoke(this, EventArgs.Empty);
            await ForgetNameAsync(project, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _one.Release();
        }
    }

    public void Dispose()
    {
        foreach (var tunnel in _open.Values)
        {
            tunnel.Dispose();
        }

        _open.Clear();
        _one.Dispose();
    }

    private static Uri AddressOf(ITunnel tunnel) => new($"https://{tunnel.Name}/");

    private async Task<OperationResult<Uri>> OpenAsync(
        ProjectId project, IProgress<InstallProgress>? progress, CancellationToken cancellationToken)
    {
        var declared = await ToolAsync(cancellationToken).ConfigureAwait(false);

        if (declared is null)
        {
            var installed = await _installer
                .InstallAsync([.. _declared.Tools().Take(1).Select(tool => new WantedPackage(tool))], progress, cancellationToken)
                .ConfigureAwait(false);

            if (!installed.IsSuccess)
            {
                return installed.IsCancelled ? OperationResult<Uri>.Cancelled() : OperationResult<Uri>.Failure([.. installed.Problems]);
            }

            declared = await ToolAsync(cancellationToken).ConfigureAwait(false);
        }

        // Before anything runs: a Project without a web server has nothing to show.
        if (declared is null || await _sites.OriginAsync(project, cancellationToken).ConfigureAwait(false) is not { } origin)
        {
            return OperationResult<Uri>.Failure(Problem.Error(ProblemCodes.ShareNoSite, Component));
        }

        var opened = await _tunnels.OpenAsync(declared, origin, cancellationToken).ConfigureAwait(false);

        if (opened.Value is not { } tunnel)
        {
            return opened.IsCancelled ? OperationResult<Uri>.Cancelled() : OperationResult<Uri>.Failure([.. opened.Problems]);
        }

        var kept = false;

        try
        {
            // The start writes the site again, now with the public name in it.
            _names.Set(project, tunnel.Name);
            var started = await _projects.StartAsync(project, cancellationToken).ConfigureAwait(false);

            if (!started.IsSuccess)
            {
                return started.IsCancelled ? OperationResult<Uri>.Cancelled() : OperationResult<Uri>.Failure([.. started.Problems]);
            }

            var ready = await tunnel.ReadyAsync(cancellationToken).ConfigureAwait(false);

            if (!ready.IsSuccess)
            {
                return ready.IsCancelled ? OperationResult<Uri>.Cancelled() : OperationResult<Uri>.Failure([.. ready.Problems]);
            }

            _open[project] = tunnel;
            tunnel.Ended += (_, _) => OnEnded(project, tunnel);

            if (tunnel.HasEnded)
            {
                _open.TryRemove(project, out _);
                return OperationResult<Uri>.Failure(Problem.Error(ProblemCodes.ShareNotOpened, Component));
            }

            kept = true;
            _log.LogInformation("{Project} is shared at {Name}", project.Value, tunnel.Name);
            Changed?.Invoke(this, EventArgs.Empty);

            return OperationResult<Uri>.Success(AddressOf(tunnel));
        }
        finally
        {
            if (!kept)
            {
                tunnel.Dispose();
                await ForgetNameAsync(project, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private void OnEnded(ProjectId project, ITunnel tunnel)
    {
        if (_open.TryRemove(new KeyValuePair<ProjectId, ITunnel>(project, tunnel)))
        {
            _log.LogWarning("The connection that shared {Project} ended", project.Value);
            tunnel.Dispose();
            Changed?.Invoke(this, EventArgs.Empty);
            _ = AfterEndAsync(project);
        }
    }

    private async Task AfterEndAsync(ProjectId project)
    {
        try
        {
            await _one.WaitAsync().ConfigureAwait(false);

            try
            {
                // Shared again meanwhile, it has another name already.
                if (!_open.ContainsKey(project))
                {
                    await ForgetNameAsync(project, CancellationToken.None).ConfigureAwait(false);
                }
            }
            finally
            {
                _one.Release();
            }
        }
        catch (ObjectDisposedException)
        {
            // The application is closing.
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "The site of {Project} still has the name it was shared under", project.Value);
        }
    }

    /// <summary>Writes the site again without the public name.</summary>
    private async Task ForgetNameAsync(ProjectId project, CancellationToken cancellationToken)
    {
        // Asked before the name is gone: a site that is served under a name it no longer has does not
        // count as running, and would keep that name.
        var runs = await _projects.StatusAsync(project, cancellationToken).ConfigureAwait(false) is { Value.Status: ProjectStatus.Running };
        _names.Remove(project);

        if (runs)
        {
            await _projects.StartAsync(project, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<DeclaredTunnel?> ToolAsync(CancellationToken cancellationToken)
    {
        foreach (var tool in _declared.Tools())
        {
            foreach (var record in await _versions.InstalledAsync(tool, cancellationToken).ConfigureAwait(false))
            {
                if (_declared.Tunnel(record) is { } declared)
                {
                    return declared;
                }
            }
        }

        return null;
    }
}
