using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>Why a server did not start: which one, what it said, where, and whether its settings file is the reason.</summary>
public sealed class ServiceFailuresTests
{
    private const string Settings = @"C:\packages\store\2.1\store.ini";
    private static readonly PackageId Store = PackageId.TryCreate("store", out var id) ? id.Value : default;
    private static readonly InstallationRecord Record = FakeVersionManager.Record(Store, "2.1");
    private static readonly string Name = ServiceName.Derive(Store, "2.1").Value;
    private static readonly Problem NotStarted = Problem.Error(ProblemCodes.ServiceStartFailed, Name, "from the registry");

    private readonly Logs _logs = new();
    private readonly Files _files = new();

    private ServiceFailures Failures() => new(
        new FakePackageIndexSource { Packages = [FakePackageIndexSource.Summary("store") with { Name = "The Store" }] },
        new FakeVersionManager
        {
            Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>> { [Store] = [FakeVersionManager.Record(Store, "1.0"), Record] },
        },
        _logs,
        new FakePackageOperationPlanner { WritesSettings = [@"C:\packages\store\2.1\generated.conf", Settings] },
        _files);

    private void Said(params string[] lines) => _logs.Content[Path(Name)] = ["2026-12-24 07:00:00.123 +03:00 [Information] Started", .. lines];

    private static string Path(string name) => $@"C:\logs\{name}.log";

    [Theory]
    [InlineData(ProblemCodes.ServiceStartFailed)]
    [InlineData(ProblemCodes.ServiceTerminatedUnexpectedly)]
    public async Task It_is_called_by_its_name_whoever_asked_and_its_log_is_known(string code)
    {
        Said("error: the disk is full");
        Problem[] problems = [Problem.Warning(ProblemCodes.ServiceNotReady, Name), Problem.Error(code, Name)];

        var asked = await Failures().ExplainAsync(problems, new ServiceSubject { Installation = Record, ConfigurationValues = new Dictionary<string, string>() });
        var found = await Failures().ExplainAsync(problems);

        Assert.Equal(new ServiceFailure { Name = "The Store 2.1", Said = "error: the disk is full", Log = Path(Name) }, asked);
        Assert.Equal(asked, found);
    }

    [Fact]
    public async Task Nothing_is_explained_that_is_not_a_server_which_did_not_start()
    {
        Assert.Null(await Failures().ExplainAsync([Problem.Error(ProblemCodes.ServicePortInUse, Name)]));
        Assert.Null(await Failures().ExplainAsync([Problem.Error(ProblemCodes.ServiceStartFailed, "DevServer_other_1")]));
        Assert.Null(await Failures().ExplainAsync([Problem.Error(ProblemCodes.ServiceStartFailed)]));
        Assert.Null(await Failures().ExplainAsync([]));
    }

    [Theory]
    [InlineData(@"syntax error in C:\packages\store\2.1\store.ini on line 9", "", true)]
    [InlineData("unknown variable 'max_conections=200'", "max_conections = 200", true)]
    [InlineData("Unrecognized option: profiling.mode", "profiling:\n  mode: all\nprofiling.mode: x", true)]
    [InlineData("the configuration file contains errors", "", true)]

    // Not every word of the file is a reason to open it, and a remark is none.
    [InlineData("unknown variable 'max_conections=200'", "# max_conections = 200", false)]
    [InlineData("unknown variable 'max_conections=200'", "max_conections_total = 200", false)]
    [InlineData("error: the disk is full", "disk_cache = 1", false)]
    [InlineData("error: access denied for user 'root'", "user = root", false)]
    [InlineData("error: the disk is full\nusing the configuration file store.ini", "", false)]
    public async Task The_settings_file_is_offered_only_when_it_is_what_it_complains_about(string said, string userPart, bool offered)
    {
        Said(said.Split('\n'));
        _files.UserPart = userPart;

        Assert.Equal(offered ? Settings : null, (await Failures().ExplainAsync([NotStarted]))!.SettingsFile);
    }

    [Fact]
    public async Task One_that_writes_its_errors_elsewhere_is_read_there_and_only_what_is_new()
    {
        Said();
        _logs.Errors = @"C:\packages\store\2.1\error.log";
        _logs.Content[_logs.Errors] =
        [
            "2026-12-23T07:00:00+03:00 [error] what was wrong yesterday",
            "2026-12-24T07:00:01+03:00 [error] what is wrong today",
        ];

        var failure = await Failures().ExplainAsync([NotStarted]);
        Assert.Equal(("what is wrong today", _logs.Errors), (failure!.Said, failure.Log));

        // Nothing new there: it did not say why, and yesterday's reason would be a wrong one.
        _logs.Content[_logs.Errors] = _logs.Content[_logs.Errors][..1];
        failure = await Failures().ExplainAsync([NotStarted]);
        Assert.Equal((null, Path(Name)), (failure!.Said, failure.Log));
    }

    [Fact]
    public async Task Without_a_log_what_the_start_reported_is_all_there_is()
    {
        var failure = await Failures().ExplainAsync([NotStarted]);

        Assert.Equal("from the registry", failure!.Said);
    }

    [Fact]
    public async Task What_Windows_said_is_told_without_the_folders_of_the_host()
    {
        var problem = Problem.Error(
            ProblemCodes.ServiceStartFailed, Name,
            @"An error occurred trying to start process 'C:\Users\me\host.exe' with working directory 'C:\Users\me'. Access is denied.");

        Assert.Equal("Access is denied.", (await Failures().ExplainAsync([problem]))!.Said);
    }

    private sealed class Files : IUserSettingsFiles
    {
        public string UserPart { get; set; } = string.Empty;

        public IReadOnlyList<string> Among(IReadOnlyList<string> files) => [.. files.Where(file => file == Settings)];

        public string? UserPartOf(string file) => UserPart;
    }

    private sealed class Logs : ILogFiles
    {
        public Dictionary<string, string[]> Content { get; } = [];

        public string? Errors { get; set; }

        public Task<IReadOnlyList<LogFile>> OfAsync(InstallationRecord record, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LogFile>>(Errors is { } path ? [new LogFile(LogKind.Requests, "requests"), new LogFile(LogKind.Errors, path)] : []);

        public LogFile OfService(ServiceName name) => new(LogKind.Service, Path(name.Value));

        public Task<LogFile?> OwnAsync(CancellationToken cancellationToken = default) => Task.FromResult<LogFile?>(null);

        public Task<LogTail?> ReadAsync(string path, long from = 0, CancellationToken cancellationToken = default) =>
            Task.FromResult(Content.TryGetValue(path, out var lines) ? new LogTail(lines, false, default, 0, false, false) : null);

        public LogStamp? StampOf(string path) => null;
    }
}
