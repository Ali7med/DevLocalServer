using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Core.Capabilities;

/// <inheritdoc />
public sealed class ProjectActivity(TimeProvider? time = null) : IProjectActivity
{
    private readonly Lock _gate = new();
    private readonly List<Handle> _current = [];
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public IReadOnlyList<ProjectJob> Current
    {
        get
        {
            lock (_gate)
            {
                return [.. _current.Select(handle => handle.Job)];
            }
        }
    }

    /// <inheritdoc />
    public IProjectJobHandle Begin(
        ProjectJobKind kind, string name, ProjectId? project = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(name);

        var handle = new Handle(
            this,
            new ProjectJob { Id = Guid.NewGuid(), Kind = kind, Name = name, Project = project, StartedAt = _time.GetUtcNow() },
            cancellationToken);

        lock (_gate)
        {
            _current.Add(handle);
        }

        Changed?.Invoke(this, EventArgs.Empty);

        return handle;
    }

    /// <inheritdoc />
    public void Stop(Guid id)
    {
        Handle? found;

        lock (_gate)
        {
            found = _current.Find(handle => handle.Job.Id == id);
        }

        found?.Stop();
    }

    private void Change(Handle handle, Func<ProjectJob, ProjectJob> change, bool tell)
    {
        lock (_gate)
        {
            handle.Job = change(handle.Job);
        }

        if (tell)
        {
            Changed?.Invoke(this, EventArgs.Empty);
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

    private sealed class Handle : IProjectJobHandle
    {
        private readonly ProjectActivity _owner;
        private readonly CancellationTokenSource _stop;

        public Handle(ProjectActivity owner, ProjectJob job, CancellationToken cancellationToken)
        {
            _owner = owner;
            _stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Job = job;
            Token = _stop.Token;
        }

        /// <summary>Read and written under the owner's lock.</summary>
        public ProjectJob Job { get; set; }

        public Guid Id => Job.Id;

        public CancellationToken Token { get; }

        public void Concerns(ProjectId project) => _owner.Change(this, job => job with { Project = project }, tell: true);

        public void Reaches(ProjectJobStep step, string? detail = null) => GoTo(step, detail, install: null);

        public void Installs(InstallProgress progress) => GoTo(ProjectJobStep.Installing, detail: null, progress);

        private void GoTo(ProjectJobStep step, string? detail, InstallProgress? install)
        {
            var isNew = false;

            _owner.Change(
                this,
                job =>
                {
                    isNew = job.Steps.Count == 0 || job.Steps[^1].Step != step;

                    return job with
                    {
                        Steps = isNew ? [.. job.Steps, new ProjectJobProgress(step, _owner._time.GetUtcNow())] : job.Steps,

                        // What was said in the step before says nothing about this one.
                        Detail = detail ?? (isNew ? null : job.Detail),
                        Install = install,
                    };
                },
                tell: false);

            if (isNew)
            {
                _owner.Changed?.Invoke(_owner, EventArgs.Empty);
            }
        }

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
