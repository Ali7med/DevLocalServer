using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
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
        FakeServiceOperations services) =>
        new(
            services,
            versions,
            catalog,
            new FakePackageConfigurationStore(),
            NullLogger<ServicesViewModel>.Instance);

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
}
