using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Core.Capabilities;

/// <inheritdoc />
public sealed class PackageActivity : IPackageActivity
{
    private readonly Lock _gate = new();
    private readonly List<Handle> _current = [];
    private readonly List<Held> _held = [];

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public IReadOnlyList<PackageWork> Current
    {
        get
        {
            lock (_gate)
            {
                return [.. _current.Select(handle => handle.Work)];
            }
        }
    }

    /// <inheritdoc />
    public IPackageWorkHandle Begin(PackageId package, PackageWorkKind kind, CancellationToken cancellationToken = default)
    {
        var handle = new Handle(this, new PackageWork(package, kind), cancellationToken);

        lock (_gate)
        {
            _current.Add(handle);
        }

        Changed?.Invoke(this, EventArgs.Empty);

        return handle;
    }

    /// <inheritdoc />
    public void Stop(PackageId package)
    {
        Handle[] found;

        lock (_gate)
        {
            found = [.. _current.Where(handle => handle.Work.Package == package)];
        }

        foreach (var handle in found)
        {
            handle.Stop();
        }
    }

    /// <inheritdoc />
    public IDisposable Hold(ServiceName service)
    {
        var held = new Held(this, service);

        lock (_gate)
        {
            _held.Add(held);
        }

        return held;
    }

    /// <inheritdoc />
    public bool IsHeld(ServiceName service)
    {
        lock (_gate)
        {
            return _held.Exists(held => held.Service == service);
        }
    }

    private void End(Handle handle)
    {
        bool removed;

        lock (_gate)
        {
            removed = _current.Remove(handle);
        }

        if (removed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class Held(PackageActivity owner, ServiceName service) : IDisposable
    {
        public ServiceName Service { get; } = service;

        public void Dispose()
        {
            lock (owner._gate)
            {
                owner._held.Remove(this);
            }
        }
    }

    private sealed class Handle : IPackageWorkHandle
    {
        private readonly PackageActivity _owner;
        private readonly CancellationTokenSource _stop;

        public Handle(PackageActivity owner, PackageWork work, CancellationToken cancellationToken)
        {
            _owner = owner;
            Work = work;
            _stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Token = _stop.Token;
        }

        public PackageWork Work { get; }

        public CancellationToken Token { get; }

        public void Stop()
        {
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
            _owner.End(this);
            _stop.Dispose();
        }
    }
}
