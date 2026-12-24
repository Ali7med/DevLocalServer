using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Core.Capabilities;

/// <inheritdoc />
public sealed class RunningWork : IRunningWork
{
    private readonly Lock _gate = new();
    private readonly List<Handle> _current = [];
    private readonly IPackageActivity _packages;
    private readonly IPackageIndexSource? _index;
    private IReadOnlyDictionary<PackageId, string>? _names;

    public RunningWork(IPackageActivity? packages = null, IPackageIndexSource? index = null)
    {
        _packages = packages ?? new PackageActivity();
        _index = index;
        _packages.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public IReadOnlyList<RunningWorkItem> Current
    {
        get
        {
            var packages = _packages.Current
                .DistinctBy(work => work.Package)
                .Select(work => new RunningWorkItem(IdOf(work.Package), KindOf(work.Kind), NameOf(work.Package), CanStop: true, work.Package));

            lock (_gate)
            {
                return [.. packages, .. _current.Select(handle => handle.Item)];
            }
        }
    }

    /// <inheritdoc />
    public IRunningWorkHandle Begin(
        RunningWorkKind kind,
        string name,
        bool canStop = true,
        CancellationToken cancellationToken = default)
    {
        var handle = new Handle(this, new RunningWorkItem(Guid.NewGuid().ToString("N"), kind, name, canStop), cancellationToken);

        lock (_gate)
        {
            _current.Add(handle);
        }

        Changed?.Invoke(this, EventArgs.Empty);

        return handle;
    }

    /// <inheritdoc />
    public void Stop(string id)
    {
        foreach (var work in _packages.Current.Where(work => IdOf(work.Package) == id).DistinctBy(work => work.Package))
        {
            _packages.Stop(work.Package);
        }

        Handle? found;

        lock (_gate)
        {
            found = _current.FirstOrDefault(handle => handle.Item.Id == id);
        }

        found?.Stop();
    }

    private static string IdOf(PackageId package) => $"package {package.Value}";

    private static RunningWorkKind KindOf(PackageWorkKind kind) => kind switch
    {
        PackageWorkKind.Update => RunningWorkKind.UpdatePackage,
        PackageWorkKind.Remove => RunningWorkKind.RemovePackage,
        PackageWorkKind.Repair => RunningWorkKind.RepairPackage,
        _ => RunningWorkKind.InstallPackage,
    };

    /// <summary>Its name in the catalog, or its identifier while that has not been read.</summary>
    private string NameOf(PackageId package)
    {
        // The catalog is in memory. Were it ever not, this must not wait for it: whoever closes the window does.
        if (_names is null && _index?.ReadAsync() is { IsCompletedSuccessfully: true, Result.Value: { Count: > 0 } listed })
        {
            _names = listed.DistinctBy(entry => entry.PackageId).ToDictionary(entry => entry.PackageId, entry => entry.Name);
        }

        return _names?.GetValueOrDefault(package) ?? package.Value;
    }

    private sealed class Handle : IRunningWorkHandle
    {
        private readonly RunningWork _owner;
        private readonly CancellationTokenSource _stop;
        private bool _asked;

        public Handle(RunningWork owner, RunningWorkItem item, CancellationToken cancellationToken)
        {
            _owner = owner;
            Item = item;
            _stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Token = _stop.Token;
        }

        public RunningWorkItem Item { get; private set; }

        public CancellationToken Token { get; }

        public bool Commit()
        {
            lock (_owner._gate)
            {
                if (_asked || Token.IsCancellationRequested)
                {
                    return false;
                }

                Item = Item with { CanStop = false };
            }

            _owner.Changed?.Invoke(_owner, EventArgs.Empty);

            return true;
        }

        public void Stop()
        {
            lock (_owner._gate)
            {
                // Between this and Commit exactly one is first, and the other one hears of it.
                if (!Item.CanStop)
                {
                    return;
                }

                _asked = true;
            }

            try
            {
                _stop.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // It ended in this very moment.
            }
        }

        public void Dispose()
        {
            bool removed;

            lock (_owner._gate)
            {
                removed = _owner._current.Remove(this);
            }

            _stop.Dispose();

            if (removed)
            {
                _owner.Changed?.Invoke(_owner, EventArgs.Empty);
            }
        }
    }
}
