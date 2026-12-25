using System.IO;
using System.Windows;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Results;
using DevServer.Infrastructure.Projects;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>From a folder to its open site, without a form in between.</summary>
public sealed class OpenFolderTests
{
    private const string Shop = @"D:\work\shop";

    private readonly FakeProjectOperations _projects = new();
    private readonly FakeProjectSites _sites = new();
    private readonly FakeProjectEnvironmentSetup _setup = new() { Outcome = new ProjectEnvironmentOutcome { EnvironmentName = "PHP 8.6.1" } };

    private ProjectsViewModel Page(FakeDialogService dialogs, IProjectPreparation? preparation = null) =>
        ProjectsViewModelTests.Screen(_projects, dialogs: dialogs, sites: _sites, setup: _setup, preparation: preparation);

    [Fact]
    public async Task A_folder_that_is_recognised_is_added_started_and_opened_with_one_answer()
    {
        _projects.Recognises[Shop] = ("laravel", "Laravel");
        _projects.OnRegistered = project => _sites.Addresses[project.Id] = new Uri("http://shop.localhost/");
        var dialogs = new FakeDialogService { PickedFolder = Shop };
        var page = Page(dialogs);

        await page.OpenFolderCommand.ExecuteAsync(null);

        var row = Assert.Single(page.Projects);
        Assert.Equal(("shop", "laravel", true), (row.Name, row.Type, row.IsRunning));
        Assert.Equal(["http://shop.localhost/"], dialogs.OpenedPages.Select(address => address.AbsoluteUri));
        Assert.Equal((ProjectsMode.Project, row), (page.Mode, page.Selected));
        Assert.Contains("PHP 8.6.1", row.Notice, StringComparison.Ordinal);
        Assert.Empty(dialogs.Questions);

        // The same folder again is the same project, and is not added twice.
        page.BackCommand.Execute(null);
        await page.OpenFolderCommand.ExecuteAsync(Shop.ToUpperInvariant() + "\\");
        Assert.Same(row, page.Selected);
        Assert.Single(_projects.Registered);
    }

    [Fact]
    public async Task Closing_Windows_window_changes_nothing_that_was_there()
    {
        var page = Page(new FakeDialogService());
        await page.ShowNewCommand.ExecuteAsync(null);
        page.New.Name = "half a na";

        await page.OpenFolderCommand.ExecuteAsync(null);

        Assert.Equal((ProjectsMode.New, "half a na"), (page.Mode, page.New.Name));
    }

    [Fact]
    public async Task One_that_is_not_ready_is_shown_with_the_way_to_prepare_it_and_not_started()
    {
        _projects.Recognises[Shop] = ("laravel", "Laravel");
        var dialogs = new FakeDialogService { PickedFolder = Shop };
        var page = Page(dialogs, new Lacking());

        await page.OpenFolderCommand.ExecuteAsync(null);

        Assert.Equal((ProjectsMode.Project, true, false), (page.Mode, page.Selected!.CanBuild, page.Selected.IsRunning));
        Assert.DoesNotContain(_projects.Operations, operation => operation.StartsWith("start", StringComparison.Ordinal));
        Assert.Empty(dialogs.OpenedPages);
    }

    [Fact]
    public async Task Only_a_folder_nobody_can_tell_the_kind_of_asks_for_it_and_from_a_list_of_names()
    {
        var page = Page(new FakeDialogService { PickedFolder = @"D:\work\notes" });
        await page.OpenFolderCommand.ExecuteAsync(null);

        Assert.Equal((ProjectsMode.Folder, @"D:\work\notes", "notes"), (page.Mode, page.NewProjectLocation, page.NewProjectName));
        Assert.Null(page.NewKind);
        Assert.False(page.RegisterCommand.CanExecute(null));
        Assert.Equal(Strings.Projects_Kind_Other, page.KindChoices[^1].Name);
        Assert.True(page.KindChoices.Count > 1);

        page.NewKind = page.KindChoices[^1];
        await page.RegisterCommand.ExecuteAsync(null);
        Assert.Equal(("notes", "other"), (page.Selected?.Name, page.Selected?.Type));
    }

    [Fact]
    public async Task The_folder_that_holds_the_projects_offers_them_all_and_starts_none()
    {
        _projects.Inside[@"D:\work"] = [@"D:\work\blog", Shop];
        _projects.Recognises[Shop] = ("laravel", "Laravel");
        _projects.Recognises[@"D:\work\blog"] = ("wordpress", "WordPress");
        var dialogs = new FakeDialogService { PickedFolder = @"D:\work" };
        var page = Page(dialogs);

        await page.OpenFolderCommand.ExecuteAsync(null);
        var question = Assert.Single(dialogs.Asked);
        Assert.Contains("blog", question.Message, StringComparison.Ordinal);
        Assert.Contains("Laravel", question.Message, StringComparison.Ordinal);
        Assert.False(question.IsDestructive);
        Assert.Empty(page.Projects);

        dialogs.ConfirmResult = true;
        await page.OpenFolderCommand.ExecuteAsync(null);
        Assert.Equal(["blog", "shop"], page.Projects.Select(row => row.Name).Order());
        Assert.Equal(2, _setup.Asked.Count);
        Assert.Equal((ProjectsMode.List, Strings.Format(nameof(Strings.Projects_AddAll_Done), 2)), (page.Mode, page.PageNotice));
        Assert.Empty(_projects.Operations);
    }

    [Fact]
    public async Task What_is_dropped_while_the_page_is_busy_waits_for_it()
    {
        _projects.Recognises[Shop] = ("laravel", "Laravel");
        var page = Page(new FakeDialogService());
        await page.LoadCommand.ExecuteAsync(null);
        page.IsBusy = true;
        await page.OpenFoldersAsync([Shop]);
        Assert.Empty(page.Projects);

        page.IsBusy = false;
        await page.OpeningFolders;
        Assert.Equal("shop", Assert.Single(page.Projects).Name);
    }

    /// <remarks>The page is free for a moment between adding a project and starting it, and the next one began in it.</remarks>
    [Fact]
    public async Task Folders_dropped_one_after_another_are_all_opened_and_started()
    {
        string[] folders = [@"D:\work\alpha", @"D:\work\beta", @"D:\work\gamma"];

        foreach (var folder in folders)
        {
            _projects.Recognises[folder] = ("php", "PHP");
        }

        _projects.OnRegistered = project => _sites.Addresses[project.Id] = new Uri($"http://{project.Name}.localhost/");
        var held = new TaskCompletionSource();
        _setup.Waits = held.Task;
        var dialogs = new FakeDialogService();
        var page = Page(dialogs);
        await page.LoadCommand.ExecuteAsync(null);

        var first = page.OpenFoldersAsync([folders[0]]);
        await page.OpenFoldersAsync([folders[1]]);
        await page.OpenFoldersAsync([folders[2]]);
        Assert.Contains("gamma", page.PageNotice, StringComparison.Ordinal);

        held.SetResult();
        await first;

        for (var opening = page.OpeningFolders; ; opening = page.OpeningFolders)
        {
            await opening;

            if (opening == page.OpeningFolders)
            {
                break;
            }
        }

        Assert.Equal(["alpha", "beta", "gamma"], page.Projects.Select(row => row.Name).Order());
        Assert.All(page.Projects, row => Assert.True(row.IsRunning));
        Assert.Equal(3, dialogs.OpenedPages.Count);
        Assert.Equal("gamma", page.Selected?.Name);
        Assert.Empty(dialogs.Questions);
    }

    [Theory]
    [InlineData(DialogAnswer.Confirmed, "shop", 1)]
    [InlineData(DialogAnswer.Alternative, "public", 2)]
    [InlineData(DialogAnswer.Declined, null, 1)]
    public async Task A_folder_inside_a_project_is_not_taken_for_another_one_without_asking(DialogAnswer answer, string? open, int count)
    {
        _projects.Recognises[Shop] = ("laravel", "Laravel");
        _projects.Recognises[Shop + @"\public"] = ("php", "PHP");
        _projects.Recognises[Shop + "s"] = ("php", "PHP");
        var dialogs = new FakeDialogService { Chosen = () => answer };
        var page = Page(dialogs);
        await page.OpenFoldersAsync([Shop]);
        page.BackCommand.Execute(null);

        await page.OpenFoldersAsync([Shop + @"\public"]);
        Assert.Equal((open, count), (page.Selected?.Name, page.Projects.Count));

        // One whose name only begins alike is beside it.
        await page.OpenFoldersAsync([Shop + "s"]);
        Assert.Equal(("shops", count + 1), (page.Selected?.Name, page.Projects.Count));
    }

    [Fact]
    public async Task A_project_that_was_removed_meanwhile_is_said_to_be_gone()
    {
        var page = Page(new FakeDialogService());
        await page.LoadCommand.ExecuteAsync(null);

        page.OpenWhenListed(ProjectId.New(), start: true);
        Assert.Equal((ProjectsMode.List, Strings.Projects_Gone), (page.Mode, page.PageStatus));

        // Added by somebody else since the list was read: it is found.
        var added = ProjectsViewModelTests.SampleProject("added");
        _projects.With(added);
        page.OpenWhenListed(added.Id);
        Assert.Equal((added.Id, string.Empty), (page.Selected?.Id, page.PageStatus));
    }

    [Fact]
    public async Task Its_name_and_its_kind_can_be_changed_and_one_that_runs_is_started_again()
    {
        _projects.Recognises[Shop] = ("laravel", "Laravel");
        var page = Page(new FakeDialogService());
        await page.OpenFoldersAsync([Shop]);
        Assert.Equal(("shop", false), (page.EditedName, page.OffersIdentity));

        page.EditedName = "  Ali's shop ";
        Assert.True(page.SaveIdentityCommand.CanExecute(null));
        await page.SaveIdentityCommand.ExecuteAsync(null);
        Assert.Equal(("Ali's shop", "laravel", true), (page.Selected?.Name, page.Selected?.Type, page.Selected?.IsRunning));
        Assert.Equal(0, _setup.ChosenAgain);
        Assert.False(page.OffersIdentity);

        page.EditedKind = page.KindChoices.First(kind => kind.Type != page.Selected!.Type);
        var chosen = page.EditedKind!.Type;
        await page.SaveIdentityCommand.ExecuteAsync(null);
        Assert.Equal(("Ali's shop", chosen, true), (page.Selected?.Name, page.Selected?.Type, page.Selected?.IsRunning));

        // Another kind runs on something else.
        Assert.Equal(1, _setup.ChosenAgain);
    }

    [Fact]
    public async Task Projects_are_found_in_a_folder_and_not_in_what_a_project_has_inside_it()
    {
        using var directory = new TemporaryDirectory();
        string[] folders = ["shop", "blog", "node_modules", ".git", "hidden"];

        foreach (var folder in folders)
        {
            Directory.CreateDirectory(Path.Combine(directory.Path, folder));
        }

        File.SetAttributes(Path.Combine(directory.Path, "hidden"), FileAttributes.Directory | FileAttributes.Hidden);
        await File.WriteAllTextAsync(Path.Combine(directory.Path, "a file"), "x");
        var inspector = new FileSystemProjectInspector(NullLogger<FileSystemProjectInspector>.Instance);

        Assert.Equal(["blog", "shop"], (await inspector.FoldersAsync(directory.Path)).Select(Path.GetFileName));
        Assert.Empty(await inspector.FoldersAsync(Path.Combine(directory.Path, "nowhere")));
    }

    [Fact]
    public void Only_folders_are_taken_of_what_is_dropped()
    {
        using var directory = new TemporaryDirectory();
        var file = Path.Combine(directory.Path, "a file");
        File.WriteAllText(file, "x");

        Assert.Equal([directory.Path], new DraggedFolders().In(new DataObject(DataFormats.FileDrop, new[] { file, directory.Path })));
        Assert.Empty(new DraggedFolders().In(new DataObject(DataFormats.Text, directory.Path)));
    }

    /// <remarks>A computer on the network that does not answer would hold the window at every move of the pointer.</remarks>
    [Fact]
    public void What_is_dragged_is_looked_at_once_however_far_it_is_moved()
    {
        var asked = new List<string>();
        var dragged = new DraggedFolders(path =>
        {
            asked.Add(path);
            return true;
        });

        for (var move = 0; move < 5; move++)
        {
            Assert.Single(dragged.In(new DataObject(DataFormats.FileDrop, new[] { @"\\elsewhere\shop" })));
        }

        Assert.Single(asked);
        dragged.Forget();
        dragged.In(new DataObject(DataFormats.FileDrop, new[] { @"\\elsewhere\shop" }));
        Assert.Equal(2, asked.Count);
    }

    /// <summary>Of every project the libraries are missing.</summary>
    private sealed class Lacking : IProjectPreparation
    {
        public void Forget()
        {
        }

        public Task<OperationResult> MakeTablesAsync(
            ProjectId projectId, IProgress<BlueprintProgress>? progress = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ProjectReadiness> LookAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ProjectReadiness { IsKnown = true, Needs = [new ProjectNeed(ProjectNeedKind.Folder, "vendor")] });

        public Task<IReadOnlyList<WantedPackage>> PackagesAsync(ProjectId projectId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<OperationResult<BlueprintOutcome>> PrepareAsync(
            ProjectId projectId, IProgress<BlueprintProgress>? progress = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
