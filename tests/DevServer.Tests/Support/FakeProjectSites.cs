using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

internal sealed class FakeProjectSites : IProjectSites
{
    public OperationResult<bool> Prepared { get; set; } = OperationResult<bool>.Success(false);

    public Dictionary<ProjectId, Uri> Addresses { get; } = [];

    public List<ServiceSubject> Asked { get; } = [];

    public bool IsServed { get; set; } = true;

    public Uri? Origin { get; set; } = new("http://127.0.0.1:80/");

    public Task<Uri?> OriginAsync(ProjectId projectId, CancellationToken cancellationToken = default) => Task.FromResult(Origin);

    /// <summary>Asked each time, so that a test can let a start change it.</summary>
    public Func<bool> RefusesUnknownNames { get; set; } = () => true;

    public Task<bool> RefusesUnknownNamesAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
        Task.FromResult(RefusesUnknownNames());

    /// <summary>Whether what a server serves needs what it is declared to need.</summary>
    public bool Needs { get; set; } = true;

    public Task<bool> NeedsAsync(
        PackageId server, string version, IReadOnlyCollection<PackageId> packages, CancellationToken cancellationToken = default) => Task.FromResult(Needs);

    public Task<bool> IsServedAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
        Task.FromResult(IsServed);

    public Task<OperationResult<bool>> PrepareAsync(ServiceSubject subject, bool running, CancellationToken cancellationToken = default)
    {
        Asked.Add(subject);
        return Task.FromResult(Prepared);
    }

    public Task<IReadOnlyDictionary<ProjectId, Uri>> AddressesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyDictionary<ProjectId, Uri>>(Addresses);
}
