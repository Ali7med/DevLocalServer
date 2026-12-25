using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>What a user reads and can press when a server did not start, on every page that starts one.</summary>
public sealed class ServerFailureTests
{
    private static readonly PackageId Store = PackageId.TryCreate("store", out var id) ? id.Value : default;
    private static readonly ServiceFailure Known = new() { Name = "The Store 2.1", Said = "unknown variable 'x'.", Log = @"C:\logs\store.log", SettingsFile = @"C:\store.ini" };
    private static readonly Problem NotStarted = Problem.Error(ProblemCodes.ServiceStartFailed);

    private readonly FakeFixes _fixes = new() { Explanation = Known, Fixable = { ProblemCodes.ServiceStartFailed } };

    private static string Expected => Strings.Format(nameof(Strings.Services_DidNotStart), "\u200EThe Store 2.1\u200E", "\u200Eunknown variable 'x'.\u200E");

    private sealed class Row(ServiceSubject subject) : ServiceRowItem(subject, "The Store");

    private static Row NewRow() => new(new ServiceSubject
    {
        Installation = FakeVersionManager.Record(Store, "2.1"), ConfigurationValues = new Dictionary<string, string>(),
    });

    private static Task FailAsync(Row row, bool shouldRun = true) => row.ControlAsync("…", shouldRun, () => Task.FromResult(new ServiceReport
    {
        PackageId = Store, Version = "2.1", Name = ServiceName.Derive(Store, "2.1"), IsDeclared = true, IsRegistered = true,
        State = shouldRun ? ServiceRunState.Stopped : ServiceRunState.Running, Problems = [NotStarted],
    }), NullLogger.Instance);

    [Fact]
    public void What_it_said_keeps_its_own_direction_and_silence_is_said_too()
    {
        Assert.Equal(Expected, FailureText.Describe(Known));
        Assert.Equal(Strings.Format(nameof(Strings.Services_DidNotStart_Silent), "\u200EThe Store 2.1\u200E"), FailureText.Describe(Known with { Said = null }));
    }

    [Fact]
    public async Task A_service_says_why_and_leads_to_its_log_and_its_settings()
    {
        var row = NewRow();
        await FailAsync(row);
        await row.OfferAsync(_fixes);

        Assert.Equal(Expected, row.Failure);
        Assert.NotNull(row.Fix);
        Assert.True(row.Explanation!.HasSettingsFile);

        row.Explanation.ShowLogCommand.Execute(null);
        row.Explanation.OpenSettingsFileCommand.Execute(null);
        Assert.Equal([Known], _fixes.ShownLogs);
        Assert.Equal([Known], _fixes.OpenedSettings);

        // The page looks every few seconds, and the logs are not read again each time.
        await row.OfferAsync(_fixes);
        Assert.Equal((1, Expected), (_fixes.Explained, row.Failure));
    }

    [Fact]
    public async Task What_was_said_is_over_with_the_next_attempt_and_with_a_fix()
    {
        var row = NewRow();
        await FailAsync(row);
        await row.OfferAsync(_fixes);

        _fixes.Refusal = "The repair did not work.";
        await row.ApplyFixAsync(_fixes, CancellationToken.None);
        await row.OfferAsync(_fixes);
        Assert.Equal(("The repair did not work.", null), (row.Failure, row.Explanation));

        await FailAsync(row);
        await row.OfferAsync(_fixes);
        Assert.NotNull(row.Explanation);

        // One that will not stop did start.
        await FailAsync(row, shouldRun: false);
        await row.OfferAsync(_fixes);
        Assert.Null(row.Explanation);
        Assert.NotEmpty(row.Failure);
    }

    [Fact]
    public async Task A_project_says_which_of_its_servers_did_not_start_and_why()
    {
        var projects = new FakeProjectOperations { StartRefusal = NotStarted };
        var project = ProjectsViewModelTests.SampleProject();
        projects.With(project);
        await projects.AssignEnvironmentAsync(project.Id, EnvironmentId.New());
        var screen = ProjectsViewModelTests.Screen(projects, fixes: _fixes);
        await screen.LoadCommand.ExecuteAsync(null);

        await screen.StartCommand.ExecuteAsync(screen.Projects[0]);
        Assert.Equal(Expected, screen.Projects[0].Failure);
        screen.Projects[0].Explanation!.ShowLogCommand.Execute(null);
        Assert.Equal([Known], _fixes.ShownLogs);

        projects.StartRefusal = Problem.Error(ProblemCodes.ServicePortInUse);
        await screen.StartCommand.ExecuteAsync(screen.Projects[0]);
        Assert.Null(screen.Projects[0].Explanation);
    }

    [Fact]
    public async Task A_database_server_says_it_on_its_page()
    {
        var databases = new FakeDatabases();
        databases.Add(Store, "2.1", running: false);
        var services = new FakeSuppliedServiceControl();
        services.RefusingStart(Store, NotStarted);
        var page = new DatabasesViewModel(
            databases, new FakeDatabaseBackups(), services, new FakeApplicationSettingsService(), new FakeDialogService(), new TestClock(),
            _fixes, new FakeWebTools(), new FakeInstalledServices(), new FakeProjectDatabases(), new DatabaseJobs(), new FakeDatabaseConnections(), new FakePackageInstaller(), NullLogger<DatabasesViewModel>.Instance);
        await page.LoadCommand.ExecuteAsync(null);

        await page.StartServerCommand.ExecuteAsync(page.Servers[0]);

        Assert.Equal(Expected, page.Servers[0].Failure);
        Assert.NotNull(page.Servers[0].Explanation);
    }

    [Fact]
    public async Task Show_log_opens_the_page_on_that_log()
    {
        var files = new Logs();
        var logs = new LogsViewModel(
            files,
            new InstalledServices(
                new FakePackageIndexSource { Packages = [FakePackageIndexSource.Summary("store")] },
                new FakeVersionManager
                {
                    Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>> { [Store] = [FakeVersionManager.Record(Store, "1.0"), FakeVersionManager.Record(Store, "2.1")] },
                },
                new FakePackageConfigurationStore()),
            new FakeProjectOperations(), new FakeProjectProcesses(), new FakeDialogService(), NullLogger<LogsViewModel>.Instance);
        var navigation = new To(logs);
        var fixes = new Fixes(null!, null!, navigation, new FakeDialogService(), NullLogger<Fixes>.Instance);

        fixes.ShowLog(Known with { Log = @"c:\LOGS\store-2.1.log" });
        Assert.Null(logs.Selected);
        await logs.LoadCommand.ExecuteAsync(null);
        Assert.Equal(@"C:\logs\store-2.1.log", logs.Selected!.File.Path);

        // Chosen once: whoever goes on to another log is not brought back when the list is read again.
        logs.Selected = logs.Sources[0];
        logs.Sources.RemoveAt(1);
        await logs.LoadCommand.ExecuteAsync(null);
        Assert.Equal(@"C:\logs\store-1.0.log", logs.Selected.File.Path);

        // The page is open already.
        fixes.ShowLog(Known with { Log = @"C:\logs\store-2.1.log" });
        Assert.Equal(@"C:\logs\store-2.1.log", logs.Selected.File.Path);
        Assert.Equal([typeof(LogsViewModel), typeof(LogsViewModel)], navigation.Asked);
    }

    [Fact]
    public void A_settings_file_that_is_gone_is_said_to_be()
    {
        var dialogs = new FakeDialogService { MissingFolders = { Known.SettingsFile! } };
        var fixes = new Fixes(null!, null!, new FakeNavigationService(), dialogs, NullLogger<Fixes>.Instance);

        fixes.OpenSettingsFile(Known with { SettingsFile = @"C:\other.ini" });
        Assert.Equal([@"C:\other.ini"], dialogs.OpenedFiles);
        Assert.Empty(dialogs.Errors);

        fixes.OpenSettingsFile(Known);
        Assert.Equal("The Store 2.1", Assert.Single(dialogs.Errors).Title);
    }

    private sealed class To(ObservableObject page) : INavigationService
    {
        public List<Type> Asked { get; } = [];

        public ObservableObject? Current => page;

        public event EventHandler<ObservableObject>? Navigated;

        public void NavigateTo(Type viewModelType)
        {
            Asked.Add(viewModelType);
            Navigated?.Invoke(this, page);
        }
    }

    private sealed class Logs : ILogFiles
    {
        public Task<IReadOnlyList<LogFile>> OfAsync(InstallationRecord record, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LogFile>>([new LogFile(LogKind.Service, $@"C:\logs\store-{record.Version}.log")]);

        public LogFile OfService(ServiceName name) => throw new NotSupportedException();

        public Task<LogFile?> OwnAsync(CancellationToken cancellationToken = default) => Task.FromResult<LogFile?>(null);

        public Task<LogTail?> ReadAsync(string path, long from = 0, CancellationToken cancellationToken = default) => Task.FromResult<LogTail?>(null);

        public LogStamp? StampOf(string path) => null;
    }
}
