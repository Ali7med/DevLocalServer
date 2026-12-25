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

/// <summary>
/// The services screen, and the one claim it is now easiest for it to get wrong.
/// </summary>
/// <remarks>
/// <para>
/// CR-40 answered by having the runtime declare its own service, so two services have to be
/// started rather than one. The consequence a user meets is a web server that starts, serves
/// its static files, and fails every dynamic page — and the row that says "Running" is the
/// row that has to carry the correction, because that word is the part that misleads.
/// </para>
/// <para>
/// The correction is only answerable from several installed versions at once, so what these
/// assert is not the sentence but <em>where the screen reads it from</em>: a refresh of one
/// row would come back without it and the screen would withdraw a warning that is still true.
/// </para>
/// </remarks>
public sealed class ServicesViewModelTests
{
    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    private static PackageSummary Summary(string packageId, string name) => new()
    {
        PackageId = Id(packageId),
        Name = name,
        Type = PackageType.WebServer,
        Revision = "1",
        Versions = [],
    };

    private static ServicesViewModel Screen(
        FakePackageIndexSource catalog,
        FakeVersionManager versions,
        FakeServiceOperations services,
        FakeWebTools? tools = null,
        FakeDialogService? dialogs = null,
        FakeFixes? fixes = null,
        LiveWork? live = null,
        FakePackageConfigurationStore? configuration = null) =>
        new(
            services,
            new InstalledServices(catalog, versions, configuration ?? new FakePackageConfigurationStore()),
            new FakeDeclaredValueSource(),
            tools ?? new FakeWebTools(),
            dialogs ?? new FakeDialogService(),
            fixes ?? new FakeFixes(), live ?? LiveWorks.Quiet(), NullLogger<ServicesViewModel>.Instance);

    [Fact]
    public async Task The_folder_a_web_server_publishes_is_the_setting_that_is_a_folder()
    {
        var record = FakeVersionManager.Record(Id("nginx"), "1.30.4");
        var screen = Screen(
            new FakePackageIndexSource { Packages = [Summary("nginx", "nginx")] },
            new FakeVersionManager { Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>> { [Id("nginx")] = [record] } },
            new FakeServiceOperations().Declaring(record, ServiceRunState.Stopped),
            configuration: new FakePackageConfigurationStore().With(
                new PackageConfiguration
                {
                    PackageId = record.PackageId, Version = record.Version, DeclarationRevision = "1",
                    Values = new Dictionary<string, string> { ["port"] = "80", ["documentRoot"] = @"D:\www" },
                },
                record.InstallRoot));

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.Equal((@"D:\www", true), (screen.Services[0].RootFolder, screen.Services[0].HasRootFolder));
    }

    [Fact]
    public async Task A_start_that_fails_offers_what_would_fix_it_and_then_starts()
    {
        var record = FakeVersionManager.Record(Id("nginx"), "1.30.4");
        var services = new FakeServiceOperations { Startable = true };
        services.Declaring(record, ServiceRunState.Stopped);
        services.Unstartable.Add("nginx");
        var fixes = new FakeFixes { Refusal = "no" };
        fixes.Applying = () => services.Unstartable.Clear();
        var screen = Screen(
            new FakePackageIndexSource { Packages = [Summary("nginx", "nginx")] },
            new FakeVersionManager { Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>> { [Id("nginx")] = [record] } },
            services,
            fixes: fixes);
        await screen.LoadCommand.ExecuteAsync(null);
        Assert.Null(screen.Services[0].Fix);

        await screen.StartCommand.ExecuteAsync(screen.Services[0]);
        Assert.NotEmpty(screen.Services[0].Failure);
        Assert.Null(screen.Services[0].Fix);

        foreach (var code in fixes.Asked)
        {
            fixes.Fixable.Add(code);
        }

        await screen.StartCommand.ExecuteAsync(screen.Services[0]);
        Assert.Equal(FakeFixes.Item, screen.Services[0].Fix);
        services.Unstartable.Add("nginx");

        // It did not work: said here, and the button stays.
        await screen.FixCommand.ExecuteAsync(screen.Services[0]);
        Assert.Equal("no", screen.Services[0].Failure);
        Assert.False(screen.Services[0].IsRunning);

        fixes.Refusal = null;
        services.Unstartable.Add("nginx");
        await screen.StartCommand.ExecuteAsync(screen.Services[0]);
        await screen.FixCommand.ExecuteAsync(screen.Services[0]);
        Assert.True(screen.Services[0].IsRunning);
        Assert.Empty(screen.Services[0].Failure);
        Assert.Null(screen.Services[0].Fix);
    }

    [Fact]
    public async Task A_row_that_is_running_without_something_it_needs_says_so_in_the_list()
    {
        // In the list, not in the detail pane. A user scanning the rows would otherwise read
        // "Running", stop there, and meet the web server's own error instead of this
        // application's — which is exactly what CR-40 consequence 1 rules out.
        var record = FakeVersionManager.Record(Id("nginx"), "1.30.4");

        var screen = Screen(
            new FakePackageIndexSource { Packages = [Summary("nginx", "nginx")] },
            new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("nginx")] = [record],
                },
            },
            new FakeServiceOperations().Declaring(
                record,
                ServiceRunState.Running,
                requirementNotRunning: true,
                problems: Problem.Warning(ProblemCodes.ServiceRequirementNotRunning, "sample")));

        await screen.LoadCommand.ExecuteAsync(null);

        var row = Assert.Single(screen.Services);

        Assert.True(row.IsRunning);
        Assert.True(row.RequirementNotRunning);

        // And the sentence itself, resolved through the code-to-text boundary rather than
        // composed here (`14` §17.3 rule 5).
        Assert.True(row.HasNotices);
        Assert.NotEmpty(row.Notices);
    }

    [Fact]
    public async Task Acting_on_one_service_re_reads_every_row_and_not_only_that_one()
    {
        // The whole reason the previous test can keep passing. The Service Manager can only
        // answer "running without what it requires" when it is handed more than one
        // installation, so a screen that refreshed the single row it had just acted on would
        // get a report with the notice missing and quietly clear a warning that still holds.
        //
        // Asserted on the number of batch reads, because a screen that refreshed one row and
        // one that refreshed all of them look identical otherwise.
        var server = FakeVersionManager.Record(Id("nginx"), "1.30.4");
        var runtime = FakeVersionManager.Record(Id("php"), "8.4.24");

        var services = new FakeServiceOperations()
            .Declaring(server, ServiceRunState.Running, requirementNotRunning: true)
            .Declaring(runtime, ServiceRunState.Stopped);

        var screen = Screen(
            new FakePackageIndexSource { Packages = [Summary("nginx", "nginx"), Summary("php", "PHP")] },
            new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("nginx")] = [server],
                    [Id("php")] = [runtime],
                },
            },
            services);

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.Equal(1, services.StatusReads);
        Assert.Equal(2, screen.Services.Count);

        screen.Selected = screen.Services.First(row => row.RequirementNotRunning);

        await screen.StopCommand.ExecuteAsync(null);

        // A second batch read, which is the whole list asked again — not a single subject.
        Assert.Equal(2, services.StatusReads);
    }

    [Fact]
    public async Task Nothing_is_opened_until_a_row_is_and_the_same_press_closes_it_again()
    {
        var screen = OneService(new FakeServiceOperations { Startable = true }, ServiceRunState.Stopped);
        await screen.LoadCommand.ExecuteAsync(null);
        Assert.Null(screen.Selected);

        screen.ToggleDetailsCommand.Execute(screen.Services[0]);
        Assert.Same(screen.Services[0], screen.Selected);

        // A refresh rebuilds the rows and keeps the open one open.
        await screen.LoadCommand.ExecuteAsync(null);
        Assert.Same(screen.Services[0], screen.Selected);

        screen.ToggleDetailsCommand.Execute(screen.Services[0]);
        Assert.Null(screen.Selected);
    }

    [Fact]
    public async Task A_row_is_started_and_stopped_by_its_own_buttons_without_being_chosen()
    {
        var services = new FakeServiceOperations { Startable = true };
        var screen = OneService(services, ServiceRunState.Stopped);
        await screen.LoadCommand.ExecuteAsync(null);
        var row = screen.Services[0];
        Assert.Equal(Strings.Format(nameof(Strings.Services_Summary), 0, 1), screen.Summary);

        await screen.StartCommand.ExecuteAsync(row);
        Assert.True(row.IsRunning);
        Assert.Equal(string.Empty, row.Failure);
        Assert.Equal(Strings.Format(nameof(Strings.Services_Summary), 1, 1), screen.Summary);

        await screen.StopCommand.ExecuteAsync(row);
        Assert.False(row.IsRunning);
        Assert.Equal(["start:nginx", "stop:nginx"], services.Operations);
    }

    [Fact]
    public async Task Why_a_start_failed_stays_on_its_row_after_the_states_are_read_again()
    {
        // The next reading only knows that the service is stopped. The reason used to vanish with it.
        var refusal = Problem.Error(ProblemCodes.ServicePortInUse, "sample", "80: somebody");
        var screen = OneService(new FakeServiceOperations { Startable = true, StartRefusal = refusal }, ServiceRunState.Stopped);
        await screen.LoadCommand.ExecuteAsync(null);
        var row = screen.Services[0];

        await screen.StartCommand.ExecuteAsync(row);

        Assert.False(row.IsRunning);
        Assert.Equal(ProblemText.Describe(refusal), row.Failure);
    }

    [Fact]
    public async Task What_is_being_done_is_said_while_it_is_done()
    {
        var item = new ServiceListItem(new ServiceSubject { Installation = FakeVersionManager.Record(Id("nginx"), "1.31") }, "nginx");
        var gate = new TaskCompletionSource<ServiceReport>();

        var control = item.ControlAsync(Strings.Services_Starting, shouldRun: true, () => gate.Task, NullLogger.Instance);
        Assert.Equal((Strings.Services_Starting, ServiceIndicator.Settling), (item.State, item.Indicator));

        gate.SetException(new InvalidOperationException());
        await control;
        Assert.Equal(Strings.Services_ControlFailed, item.Failure);
    }

    private static ServicesViewModel OneService(FakeServiceOperations services, ServiceRunState state)
    {
        var record = FakeVersionManager.Record(Id("nginx"), "1.31");

        return Screen(
            new FakePackageIndexSource { Packages = [Summary("nginx", "nginx")] },
            new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>> { [Id("nginx")] = [record] },
            },
            services.Declaring(record, state));
    }

    private static ServicesViewModel OneDatabase(FakeWebTools tools, FakeDialogService? dialogs = null)
    {
        var record = FakeVersionManager.Record(Id("store"), "1.0");

        return Screen(
            new FakePackageIndexSource { Packages = [Summary("store", "Store")] },
            new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>> { [Id("store")] = [record] },
            },
            new FakeServiceOperations().Declaring(record, ServiceRunState.Stopped),
            tools,
            dialogs);
    }

    [Fact]
    public async Task A_database_offers_the_pages_that_manage_it_and_opens_on_that_database()
    {
        var tools = new FakeWebTools();
        tools.Installed[Id("store")] = [new WebTool(Id("page"), "Page")];
        var dialogs = new FakeDialogService();
        var screen = OneDatabase(tools, dialogs);

        await screen.LoadCommand.ExecuteAsync(null);
        screen.ToggleDetailsCommand.Execute(screen.Services[0]);
        await screen.ShowingTools;
        var button = Assert.Single(screen.Tools);
        await screen.OpenToolCommand.ExecuteAsync(button);

        Assert.Contains("Page", button.Text, StringComparison.Ordinal);
        Assert.False(screen.SuggestsTool);

        var opened = Assert.Single(tools.Opened);
        Assert.Equal(Id("page"), opened.Tool);
        Assert.Equal(Id("store"), opened.Database!.Installation.PackageId);
        Assert.Equal([new Uri("http://page.localhost/")], dialogs.OpenedPages);
    }

    [Fact]
    public async Task A_page_that_could_not_be_opened_says_why_and_opens_nothing()
    {
        var tools = new FakeWebTools
        {
            Opening = OperationResult<Uri>.Failure(Problem.Error(ProblemCodes.WebToolServerMissing, "Page")),
        };
        tools.Installed[Id("store")] = [new WebTool(Id("page"), "Page")];
        var dialogs = new FakeDialogService();
        var screen = OneDatabase(tools, dialogs);

        await screen.LoadCommand.ExecuteAsync(null);
        screen.ToggleDetailsCommand.Execute(screen.Services[0]);
        await screen.ShowingTools;
        await screen.OpenToolCommand.ExecuteAsync(screen.Tools[0]);

        Assert.NotEmpty(screen.StatusMessage);
        Assert.Empty(dialogs.OpenedPages);
    }

    [Fact]
    public async Task A_database_with_no_page_installed_says_that_there_is_one_to_install()
    {
        var tools = new FakeWebTools();
        tools.Manageable.Add(Id("store"));
        var screen = OneDatabase(tools);

        await screen.LoadCommand.ExecuteAsync(null);
        screen.ToggleDetailsCommand.Execute(screen.Services[0]);
        await screen.ShowingTools;

        Assert.Empty(screen.Tools);
        Assert.True(screen.SuggestsTool);
    }
}
