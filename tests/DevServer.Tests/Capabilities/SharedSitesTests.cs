using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>A site is open to others only between a yes and the end of the connection (CR-73).</summary>
public sealed class SharedSitesTests
{
    private const string Name = "quiet-river.trycloudflare.com";

    private readonly FakePublicNames _names = new();
    private readonly FakeProjectSites _sites = new();
    private readonly Outside _outside = new();
    private readonly Project _project = new()
    {
        Id = ProjectId.New(), Name = "Shop", Location = @"D:\shop", Type = Kind(), Origin = ProjectOrigin.Registered, RegisteredAt = DateTimeOffset.UnixEpoch,
    };

    private static PackageId Tool()
    {
        Assert.True(PackageId.TryCreate("tunnel", out var id));
        return id.Value;
    }

    private static ProjectType Kind()
    {
        Assert.True(ProjectType.TryCreate("php", out var type));
        return type.Value;
    }

    private SharedSites Shared(FakeProjectOperations projects, bool installed = true)
    {
        projects.With(_project);
        _outside.IsInstalled = installed;
        _outside.OnOpen = () => Assert.Null(_names.NameOf(_project.Id));

        return new SharedSites(_outside, _outside, _names, _outside.Versions, _outside, projects, _sites, NullLogger<SharedSites>.Instance);
    }

    [Fact]
    public async Task The_site_learns_its_name_before_it_starts_and_forgets_it_after()
    {
        var projects = new FakeProjectOperations();
        using var shared = Shared(projects, installed: false);
        var changes = 0;
        shared.Changed += (_, _) => changes++;

        Assert.False(await shared.IsReadyAsync());
        var address = await shared.ShareAsync(_project.Id);

        Assert.Equal(new Uri($"https://{Name}/"), address.Value);
        Assert.Equal(1, _outside.Installs);
        Assert.Equal("http://127.0.0.1/", _outside.Site!.AbsoluteUri);
        Assert.Equal(Name, _names.NameOf(_project.Id));
        Assert.Single(projects.Operations);

        // Asked again it is the same one.
        Assert.Equal(address.Value, (await shared.ShareAsync(_project.Id)).Value);
        Assert.Equal(1, _outside.Opened);

        await shared.StopAsync(_project.Id);
        Assert.Empty(shared.Shared);
        Assert.Null(_names.NameOf(_project.Id));
        Assert.True(_outside.Last!.HasEnded);
        Assert.Equal(2, changes);

        // Its site is written once more, without the name.
        Assert.Equal(2, projects.Operations.Count);
    }

    [Fact]
    public async Task A_connection_that_ends_by_itself_takes_the_name_away()
    {
        var projects = new FakeProjectOperations();
        using var shared = Shared(projects);
        await shared.ShareAsync(_project.Id);

        _outside.Last!.Lose();

        Assert.Empty(shared.Shared);
        Assert.Null(_names.NameOf(_project.Id));
        Assert.Equal(2, projects.Operations.Count);
    }

    [Fact]
    public async Task Whatever_goes_wrong_nothing_stays_open()
    {
        using (var shared = Shared(new FakeProjectOperations { StartRefusal = Problem.Error(ProblemCodes.ServicePortInUse) }))
        {
            Assert.Equal(ProblemCodes.ServicePortInUse, Assert.Single((await shared.ShareAsync(_project.Id)).Problems).Code);
            Assert.True(_outside.Last!.HasEnded);
            Assert.Null(_names.NameOf(_project.Id));
        }

        _outside.IsUnreachable = true;

        using (var shared = Shared(new FakeProjectOperations()))
        {
            Assert.Equal(ProblemCodes.ShareNotOpened, Assert.Single((await shared.ShareAsync(_project.Id)).Problems).Code);
            Assert.True(_outside.Last!.HasEnded);
            Assert.Null(_names.NameOf(_project.Id));
        }

        _outside.IsUnreachable = false;
        _sites.Origin = null;
        var opened = _outside.Opened;

        using (var shared = Shared(new FakeProjectOperations()))
        {
            Assert.Equal(ProblemCodes.ShareNoSite, Assert.Single((await shared.ShareAsync(_project.Id)).Problems).Code);
            Assert.Equal(opened, _outside.Opened);
        }
    }

    [Fact]
    public async Task A_site_that_is_not_served_under_its_public_name_is_not_shared()
    {
        // Its folder is gone, for one. The server starts all the same and only warns.
        _sites.IsServed = false;
        using var shared = Shared(new FakeProjectOperations());

        var result = await shared.ShareAsync(_project.Id);

        Assert.Equal(ProblemCodes.ShareNotServed, Assert.Single(result.Problems).Code);
        Assert.Empty(shared.Shared);
        Assert.True(_outside.Last!.HasEnded);
        Assert.Null(_names.NameOf(_project.Id));
    }

    [Fact]
    public async Task A_name_the_other_processes_cannot_be_told_is_not_used()
    {
        _names.Refuses = true;
        var projects = new FakeProjectOperations();
        using var shared = Shared(projects);

        Assert.Equal(ProblemCodes.ShareNotServed, Assert.Single((await shared.ShareAsync(_project.Id)).Problems).Code);

        Assert.True(_outside.Last!.HasEnded);
        Assert.Empty(projects.Operations);
    }

    [Fact]
    public async Task A_server_that_answers_every_name_is_started_again_before_there_is_an_address()
    {
        var projects = new FakeProjectOperations();
        _sites.RefusesUnknownNames = () => projects.Operations.Count > 0;
        using var shared = Shared(projects);
        var openedAfter = -1;
        _outside.OnOpen = () => openedAfter = projects.Operations.Count;

        Assert.True((await shared.ShareAsync(_project.Id)).IsSuccess);

        Assert.Equal(1, openedAfter);
        Assert.Equal(2, projects.Operations.Count);
    }

    [Fact]
    public async Task A_server_that_goes_on_answering_every_name_shares_nothing()
    {
        _sites.RefusesUnknownNames = () => false;
        using var shared = Shared(new FakeProjectOperations());

        Assert.Equal(ProblemCodes.ShareNotServed, Assert.Single((await shared.ShareAsync(_project.Id)).Problems).Code);
        Assert.Equal(0, _outside.Opened);
    }

    [Fact]
    public async Task Closing_the_application_ends_every_connection()
    {
        var shared = Shared(new FakeProjectOperations());
        await shared.ShareAsync(_project.Id);

        shared.Dispose();

        Assert.True(_outside.Last!.HasEnded);
    }

    /// <summary>The catalog, the installer and the program, as far as sharing sees them.</summary>
    private sealed class Outside : IDeclaredTunnelSource, ITunnels, IPackageInstaller
    {
        public Task<OperationResult<IReadOnlyList<ApprovalItem>>> PreviewAsync(
            IReadOnlyList<WantedPackage> wanted, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        private readonly Dictionary<PackageId, IReadOnlyList<InstallationRecord>> _records = [];

        public Outside() => Versions = new FakeVersionManager { Installed = _records };

        public FakeVersionManager Versions { get; }

        public bool IsInstalled
        {
            set => _records[Tool()] = value ? [FakeVersionManager.Record(Tool(), "1.0")] : [];
        }

        public bool IsUnreachable { get; set; }

        public Action OnOpen { get; set; } = () => { };

        public int Installs { get; private set; }

        public int Opened { get; private set; }

        public Uri? Site { get; private set; }

        public Line? Last { get; private set; }

        public IReadOnlyList<PackageId> Tools() => [Tool()];

        public DeclaredTunnel? Tunnel(InstallationRecord record) => new("tunnel.exe", [], "/name", "(x)", "/ready");

        public Task<OperationResult<IReadOnlyList<InstallationRecord>>> InstallAsync(
            IReadOnlyList<WantedPackage> wanted, IProgress<InstallProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            Installs++;
            Assert.Equal(Tool(), Assert.Single(wanted).PackageId);
            IsInstalled = true;
            return Task.FromResult(OperationResult<IReadOnlyList<InstallationRecord>>.Success(_records[Tool()]));
        }

        public Task<OperationResult<ITunnel>> OpenAsync(DeclaredTunnel declared, Uri site, CancellationToken cancellationToken = default)
        {
            OnOpen();
            Opened++;
            Site = site;
            Last = new Line { IsUnreachable = IsUnreachable };
            return Task.FromResult(OperationResult<ITunnel>.Success(Last));
        }
    }

    private sealed class Line : ITunnel
    {
        public string Name => SharedSitesTests.Name;

        public bool IsUnreachable { get; init; }

        public bool HasEnded { get; private set; }

        public event EventHandler? Ended;

        public Task<OperationResult> ReadyAsync(CancellationToken cancellationToken = default) => Task.FromResult(
            IsUnreachable ? OperationResult.Failure(Problem.Error(ProblemCodes.ShareNotOpened, "share")) : OperationResult.Success());

        public void Lose()
        {
            HasEnded = true;
            Ended?.Invoke(this, EventArgs.Empty);
        }

        public void Dispose() => HasEnded = true;
    }
}
