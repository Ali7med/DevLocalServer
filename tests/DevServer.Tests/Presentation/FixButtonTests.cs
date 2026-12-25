using System.Windows.Input;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>
/// The button beside a failure can be pressed when it appears (CR-68). Asking the command would not
/// show that: a button asks once, and again only when the command says that something changed.
/// </summary>
public sealed class FixButtonTests
{
    private readonly FakeFixes _fixes = new() { Installs = true };

    [Fact]
    public async Task On_the_form_for_a_new_project()
    {
        var creator = new FakeProjectCreator { Result = OperationResult<NewProject>.Success(new NewProject { Missing = [["One"]] }) };
        var screen = ProjectsViewModelTests.Screen(new FakeProjectOperations(), creator: creator, fixes: _fixes);
        await screen.LoadCommand.ExecuteAsync(null);
        var button = new Button(screen.FixCommand, screen.New);
        await screen.New.OpenCommand.ExecuteAsync(null);
        screen.New.Name = "Shop";

        await screen.New.CreateCommand.ExecuteAsync(null);

        Assert.NotNull(screen.New.Fix);
        Assert.True(button.IsEnabled);

        // It did not work, and can be tried again.
        _fixes.Refusal = "no";
        await screen.FixCommand.ExecuteAsync(screen.New);
        Assert.Equal((1, "no"), (_fixes.Applied, screen.New.Failure));
        Assert.True(button.IsEnabled);
    }

    [Fact]
    public async Task On_the_form_for_importing()
    {
        var importer = new FakeProjectImporter { Result = OperationResult<ImportReport>.Success(new ImportReport { MissingServer = ["One"] }) };
        importer.Found.Add(ImportViewModelTests.Source("Old", @"C:\old"));
        var screen = ProjectsViewModelTests.Screen(new FakeProjectOperations(), importer: importer, fixes: _fixes);
        await screen.LoadCommand.ExecuteAsync(null);
        var button = new Button(screen.FixCommand, screen.Import);
        await screen.Import.OpenCommand.ExecuteAsync(null);

        await screen.Import.ImportCommand.ExecuteAsync(null);

        Assert.NotNull(screen.Import.Fix);
        Assert.True(button.IsEnabled);
    }

    [Fact]
    public async Task On_a_project_also_after_a_fix_that_did_not_work()
    {
        var projects = new FakeProjectOperations { StartRefusal = Problem.Error(ProblemCodes.ServicePortInUse) };
        var project = ProjectsViewModelTests.SampleProject();
        projects.With(project);
        await projects.AssignEnvironmentAsync(project.Id, EnvironmentId.New());
        _fixes.Fixable.Add(ProblemCodes.ServicePortInUse);
        _fixes.Refusal = "no";
        var screen = ProjectsViewModelTests.Screen(projects, fixes: _fixes);
        await screen.LoadCommand.ExecuteAsync(null);
        var button = new Button(screen.FixCommand, screen.Projects[0]);

        await screen.StartCommand.ExecuteAsync(screen.Projects[0]);
        Assert.NotNull(screen.Projects[0].Fix);
        Assert.True(button.IsEnabled);

        await screen.FixCommand.ExecuteAsync(screen.Projects[0]);
        Assert.Equal("no", screen.Projects[0].Failure);
        Assert.NotNull(screen.Projects[0].Fix);
        Assert.True(button.IsEnabled);
    }

    [Fact]
    public async Task On_a_database_server_that_did_not_start()
    {
        Assert.True(PackageId.TryCreate("acme", out var acme));
        var databases = new FakeDatabases();
        databases.Add(acme!.Value, "1", running: false, "shop");
        _fixes.Fixable.Add(ProblemCodes.ServicePortInUse);
        var services = new FakeSuppliedServiceControl();
        services.RefusingStart(acme.Value, Problem.Error(ProblemCodes.ServicePortInUse));
        var page = new DatabasesViewModel(
            databases, new FakeDatabaseBackups(), services,
            new FakeApplicationSettingsService(), new FakeDialogService(), new TestClock(), _fixes,
            new FakeWebTools(), new FakeInstalledServices(), new FakeProjectDatabases(), new DatabaseJobs(), new FakeDatabaseConnections(), new FakePackageInstaller(), NullLogger<DatabasesViewModel>.Instance);
        await page.LoadCommand.ExecuteAsync(null);
        Button? button = null;

        // The list is read again after the start, and its button is there before the fix is found.
        page.Servers.CollectionChanged += (_, change) =>
            button = change.NewItems?[0] is { } row ? new Button(page.FixCommand, row) : null;

        await page.StartServerCommand.ExecuteAsync(page.Servers[0]);

        Assert.NotNull(page.Servers[0].Fix);
        Assert.True(button!.IsEnabled);
    }

    /// <summary>What a button on a page knows of its command.</summary>
    private sealed class Button
    {
        public Button(ICommand command, object parameter)
        {
            IsEnabled = command.CanExecute(parameter);
            command.CanExecuteChanged += (_, _) => IsEnabled = command.CanExecute(parameter);
        }

        public bool IsEnabled { get; private set; }
    }
}
