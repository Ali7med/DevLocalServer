using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>What is copied out of another tool, and what happens when some of it cannot be (CR-67).</summary>
public sealed class ProjectImporterTests
{
    private static readonly PackageId Store = Id("store");
    private static readonly PackageId Other = Id("other");

    private static readonly ProjectTypeMarks Kind = new()
    {
        Type = ProjectType.TryCreate("acme", out var type) ? type.Value : default,
        Name = "Acme",
        Settings = new ProjectSettingsFile { File = "settings", Format = ProjectSettingsFormat.Env },
    };

    private readonly FakeDatabases _databases = new();
    private readonly FakeProjectOperations _projects = new();
    private readonly FakeSuppliedServiceControl _services = new();
    private readonly FakeProjectBuilder _builder = new();
    private readonly Reader _reader = new();
    private readonly Settings _settings = new();
    private readonly FakeProjectEnvironmentSetup _setup = new();
    private readonly RunningWork _work = new();
    private readonly ProjectActivity _activity = new();

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : default;

    private ProjectImporter Importer() => new(
        new Known(), _reader, new FakeProjectTypes(), new Inspector(), _builder, _projects, _setup,
        _settings, _databases, _services, new FakePackageIndexSource(), _activity, _work);

    private static ImportRequest Request(params string[] databases)
    {
        var found = new FoundDatabases
        {
            Server = "server.exe", Dump = "dump.exe", Client = "client.exe", Data = "data", Names = ["shop", "blog"], Into = [Store, Other],
        };

        return new ImportRequest
        {
            Source = new ImportSource
            {
                Tool = new FoundTool { Name = "Old", Folder = @"C:\old", Sites = [], Databases = [found] }, Sites = [], Databases = ["shop", "blog"],
            },
            Sites = [new ImportSite("shop", @"C:\old\shop", Kind, "SHOP"), new ImportSite("photos", @"C:\old\photos", null, null)],
            Databases = databases,
            Parent = @"D:\sites",
        };
    }

    [Fact]
    public async Task Databases_come_first_and_a_site_is_told_the_name_of_its_own()
    {
        _databases.Add(Other, "1", running: true);
        _databases.Add(Store, "2", running: false);

        var report = (await Importer().ImportAsync(Request("shop", "blog"))).Value!;

        Assert.Equal(["store"], _services.Started);
        Assert.Equal(["save shop", "save blog"], _reader.Operations);
        Assert.Equal(["create shop", "load shop", "create blog", "load blog"], _databases.Operations.Select(operation => string.Join(' ', operation.Split(' ')[..2])));
        Assert.Equal(["claim", "copy", "discard"], [.. _builder.Operations, "discard"]);
        Assert.True(Assert.Single(report.Sites).KnowsDatabase);
        Assert.Equal((new ProjectDatabase(Store, "2", "shop"), ProjectSettingsUse.Moved), _settings.Written);

        // Another server is installed, and running. The data is on this one.
        Assert.Equal("store 2", _setup.Chosen);
        Assert.Equal(ProjectOrigin.Imported, Assert.Single(_projects.Registered).Origin);
        Assert.Equal("store 2", report.Server);
        Assert.True(_reader.Closed);
    }

    [Fact]
    public async Task Until_a_site_has_its_new_settings_nobody_starts_or_prepares_it()
    {
        var seen = new List<string>();
        _settings.Writing = () => seen.AddRange(_activity.Current.Where(job => job.IsMaking && job.Project == _projects.Registered.Single().Id).Select(job => job.Name));

        await Importer().ImportAsync(Request());

        Assert.Equal(["shop"], seen);
        Assert.Empty(_activity.Current);
    }

    [Fact]
    public async Task What_did_not_come_along_is_named()
    {
        _databases.Add(Store, "1", running: true);
        _databases.KeepsOptions = false;
        _reader.Events["shop"] = ["nightly"];
        _reader.Events["blog"] = null;
        _builder.LeftOut = new LeftOutOfCopy(["private"], [@"public\storage"]);

        var report = (await Importer().ImportAsync(Request("shop", "blog"))).Value!;

        Assert.Equal(
            [
                ("shop", ImportOmissionKind.Options, ""), ("shop", ImportOmissionKind.Events, "nightly"),
                ("blog", ImportOmissionKind.Options, ""), ("blog", ImportOmissionKind.EventsUnknown, ""),
                ("shop", ImportOmissionKind.Folders, "private"), ("shop", ImportOmissionKind.Links, @"public\storage"),
            ],
            report.LeftOut.Select(missing => (missing.Name, missing.Kind, string.Join(",", missing.Items))));
        Assert.Empty(report.Failures);
    }

    [Fact]
    public async Task Each_database_is_made_like_the_one_it_comes_from()
    {
        _databases.Add(Store, "1", running: true);

        var report = (await Importer().ImportAsync(Request("shop", "blog"))).Value!;

        Assert.Equal(_reader.Files, _databases.MadeLike);
        Assert.Equal(2, _databases.MadeLike.Count);
        Assert.Empty(report.LeftOut);
    }

    [Fact]
    public async Task One_database_that_cannot_be_read_does_not_stop_the_rest()
    {
        _databases.Add(Store, "1", running: true);
        _databases.Failing.Add("load shop");

        var report = (await Importer().ImportAsync(Request("shop", "blog"))).Value!;

        Assert.Equal("shop", Assert.Single(report.Failures).Name);
        Assert.Equal("blog", Assert.Single(report.Databases).Original);
        Assert.Contains("remove shop", _databases.Operations);
        Assert.False(Assert.Single(report.Sites).KnowsDatabase);
        Assert.Null(_settings.Written.Database);
    }

    [Fact]
    public async Task Stopped_from_the_list_of_running_work_it_keeps_what_is_complete()
    {
        _databases.Add(Store, "1", running: true);
        RunningWorkItem? seen = null;
        _databases.Doing = operation =>
        {
            if (operation.StartsWith("load shop", StringComparison.Ordinal))
            {
                seen = _work.Current.Single();
                _work.Stop(seen.Id);
            }
        };

        var report = (await Importer().ImportAsync(Request("shop", "blog"))).Value!;

        Assert.Equal((RunningWorkKind.Import, "Old", true), (seen!.Kind, seen.Name, seen.CanStop));
        Assert.Equal(["shop"], report.Databases.Select(database => database.Name));
        Assert.Empty(_work.Current);
        Assert.True(_reader.Closed);
    }

    [Fact]
    public async Task While_the_other_server_runs_nothing_is_copied()
    {
        _databases.Add(Store, "1", running: true);
        _reader.Refusal = Problem.Error(ProblemCodes.ImportToolRunning);

        var result = await Importer().ImportAsync(Request("shop"));

        Assert.Equal(ProblemCodes.ImportToolRunning, Assert.Single(result.Problems).Code);
        Assert.Empty(_builder.Operations);
        Assert.Empty(_projects.Registered);
    }

    [Fact]
    public async Task Without_a_server_of_ours_the_sites_alone_can_come()
    {
        var none = (await Importer().ImportAsync(Request("shop"))).Value!;
        Assert.Equal(["store", "other"], none.MissingServer);
        Assert.Empty(_builder.Operations);

        var sites = (await Importer().ImportAsync(Request())).Value!;
        Assert.Single(sites.Sites);
        Assert.Empty(_reader.Operations);
    }

    private sealed class Known : IOtherToolSource
    {
        public Task<IReadOnlyList<OtherTool>> ReadAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<OtherTool>>([]);
    }

    private sealed class Inspector : IProjectInspector
    {
        public Task<IReadOnlyList<ProjectProcessMark>> ProcessesAsync(string location, ProjectTypeMarks type, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string?> ReadWordAsync(string location, IReadOnlyList<string> files, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);

        public Task<OperationResult<ProjectLocation>> InspectAsync(string location, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ProjectTypeMarks?> RecogniseAsync(string fullPath, IReadOnlyList<ProjectTypeMarks> types, CancellationToken cancellationToken = default) =>
            Task.FromResult<ProjectTypeMarks?>(null);
    }

    private sealed class Settings : IProjectSettings
    {
        public (ProjectDatabase? Database, ProjectSettingsUse Use) Written { get; private set; }

        /// <summary>Called at the moment they are written.</summary>
        public Action? Writing { get; set; }

        public Task<OperationResult> WriteAsync(ProjectId projectId, ProjectDatabase? database, ProjectSettingsUse use, CancellationToken cancellationToken = default)
        {
            Writing?.Invoke();
            Written = (database, use);
            return Task.FromResult(OperationResult.Success());
        }

        public Task<OperationResult> MovePortAsync(PackageId package, int from, int to, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class Reader : IOtherToolReader, IOtherToolServer
    {
        public List<string> Operations { get; } = [];

        public List<string> Files { get; } = [];

        /// <summary>Null for a database whose events the server does not tell.</summary>
        public Dictionary<string, IReadOnlyList<string>?> Events { get; } = [];

        public Problem? Refusal { get; set; }

        public bool Closed { get; private set; }

        public string Folder => @"C:\work";

        public Task<IReadOnlyList<FoundTool>> FindAsync(IReadOnlyList<OtherTool> tools, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<FoundTool>>([]);

        public Task<FoundTool?> LookAsync(string folder, IReadOnlyList<OtherTool> tools, CancellationToken cancellationToken = default) =>
            Task.FromResult<FoundTool?>(null);

        public Task<OperationResult<IOtherToolServer>> OpenAsync(FoundDatabases databases, CancellationToken cancellationToken = default) =>
            Task.FromResult(Refusal is null
                ? OperationResult<IOtherToolServer>.Success(this)
                : OperationResult<IOtherToolServer>.Failure(Refusal));

        public Task<OperationResult> SaveAsync(string database, string file, CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromResult(OperationResult.Cancelled());
            }

            Operations.Add($"save {database}");
            Files.Add(Path.GetFileName(file));
            return Task.FromResult(OperationResult.Success());
        }

        public Task<IReadOnlyList<string>?> EventsAsync(string database, CancellationToken cancellationToken = default) =>
            Task.FromResult(Events.GetValueOrDefault(database, []));

        public ValueTask DisposeAsync()
        {
            Closed = true;
            return ValueTask.CompletedTask;
        }
    }
}
