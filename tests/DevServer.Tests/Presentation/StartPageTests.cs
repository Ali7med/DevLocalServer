using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Configuration;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>The page DevServer opens with, and what came to other pages when Home went.</summary>
public sealed class StartPageTests
{
    private static readonly PackageId Mail = Id("post");
    private static readonly InstallationRecord Catcher = FakeVersionManager.Record(Mail, "1.0");

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : default;

    [Fact]
    public async Task What_runs_comes_first_and_no_row_moves_under_the_pointer()
    {
        var operations = new FakeProjectOperations();
        var all = Enumerable.Range(1, 4).Select(number => ProjectsViewModelTests.SampleProject($"site{number}")).ToArray();

        foreach (var project in all)
        {
            operations.With(project);
            await operations.AssignEnvironmentAsync(project.Id, EnvironmentId.New());
        }

        await operations.StartAsync(all[2].Id);
        var screen = ProjectsViewModelTests.Screen(operations);
        await screen.LoadCommand.ExecuteAsync(null);
        Assert.Equal(["site3", "site1", "site2", "site4"], screen.Projects.Select(project => project.Name));

        // Started here, and one more added meanwhile: nothing changes places.
        await screen.StartCommand.ExecuteAsync(screen.Projects[3]);
        operations.With(ProjectsViewModelTests.SampleProject("new"));
        await screen.LoadCommand.ExecuteAsync(null);
        Assert.True(screen.Projects[3].IsRunning);
        Assert.Equal(["site3", "site1", "site2", "site4", "new"], screen.Projects.Select(project => project.Name));
    }

    [Fact]
    public async Task What_was_typed_is_there_after_a_look_at_another_page_and_not_in_the_way_of_a_project()
    {
        var live = new LiveProjects(new ProjectActivity());
        var operations = new FakeProjectOperations();
        var shop = ProjectsViewModelTests.SampleProject("shop");
        operations.With(shop);
        var left = ProjectsViewModelTests.Screen(operations, live: live);
        await left.ShowNewCommand.ExecuteAsync(null);
        left.New.Name = "half a na";
        left.DetachForms();

        var next = ProjectsViewModelTests.Screen(operations, live: live);
        next.AttachForms();
        Assert.Equal((ProjectsMode.New, "half a na"), (next.Mode, next.New.Name));

        // Another page asks for a project by its name: it is shown, and the form keeps what is in it.
        await next.LoadCommand.ExecuteAsync(null);
        next.OpenWhenListed(shop.Id);
        Assert.Equal((ProjectsMode.Project, "half a na"), (next.Mode, next.New.Name));
    }

    [Fact]
    public async Task The_mail_opens_by_itself_and_what_keeps_it_is_started_first()
    {
        var services = new FakeServiceOperations { Startable = true }.Declaring(Catcher, ServiceRunState.Stopped);
        var dialogs = new FakeDialogService();
        var page = MailPage(services, dialogs, new FakeFixes());

        await page.OpenCommand.ExecuteAsync(null);

        Assert.Equal(["start:post"], services.Operations);
        Assert.Single(dialogs.OpenedPages);
        Assert.Contains("1025", page.SendTo, StringComparison.Ordinal);
        Assert.Equal(Strings.Mail_Opened, page.StatusMessage);

        // It runs now, and is not started again.
        await page.OpenCommand.ExecuteAsync(null);
        Assert.Single(services.Operations);
        Assert.Equal(2, dialogs.OpenedPages.Count);
    }

    [Fact]
    public async Task Mail_that_cannot_be_kept_says_why_and_opens_after_the_fix()
    {
        var services = new FakeServiceOperations { Startable = true, Unstartable = { "post" } }.Declaring(Catcher, ServiceRunState.Stopped);
        var dialogs = new FakeDialogService();
        var fixes = new FakeFixes { Fixable = { ProblemCodes.ServiceStartFailed }, Applying = () => services.Unstartable.Clear() };
        var page = MailPage(services, dialogs, fixes);

        await page.OpenCommand.ExecuteAsync(null);
        Assert.Empty(dialogs.OpenedPages);
        Assert.NotEmpty(page.Service!.Failure);
        Assert.Equal(FakeFixes.Item, page.Service.Fix);

        await page.FixCommand.ExecuteAsync(page.Service);
        Assert.Single(dialogs.OpenedPages);
        Assert.Empty(page.Service!.Failure);
    }

    /// <summary>Told by its declaration and not by its name: a page alone, or a mail port alone, is something else.</summary>
    [Theory]
    [InlineData(true, "mail", true)]
    [InlineData(false, "mail", false)]
    [InlineData(true, "files", false)]
    public async Task What_catches_mail_is_told_by_its_declaration(bool hasPage, string place, bool expected)
    {
        var (catcher, _) = Parts(hasPage, place);

        Assert.Equal(expected, await catcher.FindAsync() is not null);
    }

    [Fact]
    public async Task An_environment_is_renamed_and_then_the_users_own_and_deleted_only_when_nobody_uses_it()
    {
        var environments = new FakeEnvironmentOperations();
        var made = (await environments.CreateAsync(new CreateEnvironmentRequest { Name = "PHP 8.6.1", IsAutomatic = true })).Value!;
        var projects = new FakeProjectOperations();
        var project = ProjectsViewModelTests.SampleProject("shop");
        projects.With(project);
        await projects.AssignEnvironmentAsync(project.Id, made.Id);
        var dialogs = new FakeDialogService();
        var screen = new EnvironmentsViewModel(
            environments, new FakeVersionManager(), new FakePackageIndexSource(), new FakeSuppliedServiceControl(), projects, new FakeFixes(),
            NullLogger<EnvironmentsViewModel>.Instance, dialogs);
        await screen.LoadCommand.ExecuteAsync(null);

        screen.Environments[0].NewName = " Old shops ";
        await screen.RenameCommand.ExecuteAsync(screen.Environments[0]);
        var renamed = Assert.Single(await environments.ListAsync());
        Assert.Equal(("Old shops", false), (renamed.Name, renamed.IsAutomatic));
        Assert.Equal(("Old shops", false), (screen.Environments[0].Name, screen.Environments[0].IsUnused));

        // Asked first, and refused below the page too.
        await screen.DeleteCommand.ExecuteAsync(screen.Environments[0]);
        Assert.True(Assert.Single(dialogs.Asked).IsDestructive);
        dialogs.ConfirmResult = true;
        await screen.DeleteCommand.ExecuteAsync(screen.Environments[0]);
        Assert.Empty(projects.RemovedEnvironments);
        Assert.NotEmpty(screen.Environments[0].Failure);

        await projects.AssignEnvironmentAsync(project.Id, EnvironmentId.New());
        await screen.LoadCommand.ExecuteAsync(null);
        Assert.True(screen.Environments[0].IsUnused);
        await screen.DeleteCommand.ExecuteAsync(screen.Environments[0]);
        Assert.Equal([made.Id], projects.RemovedEnvironments);
    }

    private static MailViewModel MailPage(FakeServiceOperations services, FakeDialogService dialogs, FakeFixes fixes)
    {
        var (catcher, tools) = Parts(hasPage: true, "mail");
        return new MailViewModel(catcher, services, tools, dialogs, fixes, NullLogger<MailViewModel>.Instance);
    }

    private static (MailCatcher Catcher, FakeWebTools Tools) Parts(bool hasPage, string place)
    {
        var configuration = new FakePackageConfigurationStore().With(
            new PackageConfiguration
            {
                PackageId = Mail, Version = "1.0", DeclarationRevision = "1",
                Values = new Dictionary<string, string> { ["port"] = "8025", ["smtp"] = "1025" },
            },
            Catcher.InstallRoot);
        var installed = new InstalledServices(
            new FakePackageIndexSource { Packages = [FakePackageIndexSource.Summary("post") with { Name = "Post" }] },
            new FakeVersionManager { Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>> { [Mail] = [Catcher] } },
            configuration);
        var tools = new FakeWebTools();

        if (hasPage)
        {
            tools.Pages.Add(Mail);
        }

        return (new MailCatcher(installed, new FakeDeclaredValueSource { Said = { ["smtp"] = new DeclaredSetting(DeclaredValueKind.Port, place) } }, tools), tools);
    }
}
