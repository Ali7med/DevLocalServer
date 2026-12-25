using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>Database pages whose answers are arranged by the test.</summary>
internal sealed class FakeWebTools : IWebTools, IWebToolSites, IDeclaredToolSource
{
    public Dictionary<PackageId, IReadOnlyList<WebTool>> Installed { get; } = [];

    public HashSet<PackageId> Manageable { get; } = [];

    public List<(PackageId Tool, ServiceSubject? Database)> Opened { get; } = [];

    public OperationResult<Uri> Opening { get; set; } =
        OperationResult<Uri>.Success(new Uri("http://page.localhost/"));

    public List<WebToolSite> Sites { get; } = [];

    public List<string> ReservedHosts { get; } = [];

    public int Preparations { get; private set; }

    public Task<IReadOnlyList<WebTool>> ForAsync(PackageId database, CancellationToken cancellationToken = default) =>
        Task.FromResult(Installed.GetValueOrDefault(database) ?? []);

    public bool CanManage(PackageId database) => Manageable.Contains(database);

    public HashSet<PackageId> Pages { get; } = [];

    public bool IsPage(PackageId package) => Pages.Contains(package);

    public Task<Uri?> AddressAsync(PackageId tool, CancellationToken cancellationToken = default) =>
        Task.FromResult(Opening.Value);

    public Task<OperationResult<Uri>> OpenAsync(
        PackageId tool,
        ServiceSubject? database,
        CancellationToken cancellationToken = default)
    {
        Opened.Add((tool, database));

        return Task.FromResult(Opening);
    }

    /// <summary>The databases a page was opened on, by name.</summary>
    public List<string> OpenedOn { get; } = [];

    public Task<OperationResult<Uri>> OpenAsync(
        PackageId tool,
        ServiceSubject server,
        string name,
        CancellationToken cancellationToken = default)
    {
        OpenedOn.Add(name);

        return OpenAsync(tool, server, cancellationToken);
    }

    public Task<IReadOnlyList<WebToolSite>> PrepareAsync(CancellationToken cancellationToken = default)
    {
        Preparations++;

        return Task.FromResult<IReadOnlyList<WebToolSite>>(Sites);
    }

    public DeclaredTool? Tool(InstallationRecord record) => null;

    public DeclaredPage? Page(PackageId package) => null;

    public IReadOnlyList<PackageId> Tools() => [];

    public IReadOnlyList<string> Hosts() => ReservedHosts;

    public bool Manages(PackageId database) => Manageable.Contains(database);
}
