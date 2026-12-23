using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

internal sealed class FakeSharedSites : ISharedSites
{
    private readonly Dictionary<ProjectId, Uri> _shared = [];

    public bool IsReady { get; set; } = true;

    public OperationResult<Uri> Answer { get; set; } = OperationResult<Uri>.Success(new Uri("https://quiet-river.trycloudflare.com/"));

    public int Asked { get; private set; }

    public IReadOnlyDictionary<ProjectId, Uri> Shared => new Dictionary<ProjectId, Uri>(_shared);

    public event EventHandler? Changed;

    public bool IsWatched => Changed is not null;

    public Task<bool> IsReadyAsync(CancellationToken cancellationToken = default) => Task.FromResult(IsReady);

    public Task<OperationResult<Uri>> ShareAsync(ProjectId project, IProgress<InstallProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        Asked++;

        if (Answer.Value is { } address)
        {
            _shared[project] = address;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return Task.FromResult(Answer);
    }

    public Task StopAsync(ProjectId project, CancellationToken cancellationToken = default)
    {
        End(project);
        return Task.CompletedTask;
    }

    /// <summary>As when the connection is lost.</summary>
    public void End(ProjectId project)
    {
        if (_shared.Remove(project))
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
