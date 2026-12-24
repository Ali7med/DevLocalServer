using DevServer.App.Resources;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>The form that brings things over from another tool (CR-67).</summary>
public sealed class ImportViewModelTests
{
    private static readonly ProjectTypeMarks Kind = new()
    {
        Type = ProjectType.TryCreate("acme", out var type) ? type.Value : default,
        Name = "Acme",
    };

    private readonly FakeFixes _fixes = new();
    private readonly FakeProjectImporter _importer = new();

    internal static ImportSource Source(string name, string folder) => new()
    {
        Tool = new FoundTool { Name = name, Folder = folder, Sites = [], Databases = [] },
        Sites = [new ImportSite("shop", folder + @"\shop", Kind, "shop"), new ImportSite("photos", folder + @"\photos", null, null)],
        Databases = ["shop", "blog"],
    };

    private ImportViewModel Form(string? picks = null) => new(
        _importer, new FakeApplicationSettingsService(), new FakeDialogService { PickedFolder = picks }, _fixes, NullLogger<ImportViewModel>.Instance);

    [Fact]
    public async Task Everything_that_can_be_brought_over_is_chosen_at_first()
    {
        _importer.Found.Add(Source("Old", @"C:\old"));
        var form = Form();
        await form.OpenCommand.ExecuteAsync(null);

        Assert.Equal([true, false], form.Sites.Select(site => site.IsChosen));
        Assert.Equal(Strings.Import_SiteUnknown, form.Sites[1].Detail);
        Assert.False(form.Sites[1].CanChoose);
        Assert.True(form.ImportCommand.CanExecute(null));

        form.Databases[1].IsChosen = false;
        form.Parent = @"D:\work";
        await form.ImportCommand.ExecuteAsync(null);

        Assert.Equal(["shop"], _importer.Asked!.Sites.Select(site => site.Name));
        Assert.Equal(["shop"], _importer.Asked.Databases);
        Assert.Equal(@"D:\work", _importer.Asked.Parent);

        form.Sites[0].IsChosen = form.Databases[0].IsChosen = false;
        Assert.False(form.ImportCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_tool_somewhere_else_is_found_by_its_folder()
    {
        var form = Form(picks: @"E:\old");
        await form.OpenCommand.ExecuteAsync(null);
        Assert.Equal(Strings.Import_NoneFound, form.Message);

        await form.ChooseToolFolderCommand.ExecuteAsync(null);
        Assert.Equal(Strings.Import_NotATool, form.Message);

        _importer.Chosen = Source("Old", @"E:\old");
        await form.ChooseToolFolderCommand.ExecuteAsync(null);
        await form.ChooseToolFolderCommand.ExecuteAsync(null);
        Assert.Empty(form.Message);
        Assert.True(Assert.Single(form.Sources).IsChosen);
        Assert.True(form.HasSource);
    }

    [Fact]
    public async Task What_came_over_is_told_and_cannot_come_twice_by_accident()
    {
        _importer.Found.Add(Source("Old", @"C:\old"));
        var project = new Project
        {
            Id = ProjectId.New(), Name = "shop", Location = @"D:\work\shop", Type = Kind.Type, Origin = ProjectOrigin.Imported, RegisteredAt = DateTimeOffset.UnixEpoch,
        };
        _importer.Result = OperationResult<ImportReport>.Success(new ImportReport
        {
            Sites = [new ImportedSite(project, KnowsDatabase: true)],
            Databases = [new ImportedDatabase("shop", "shop_2")],
            Failures = [new ImportFailure("blog", [Problem.Error(ProblemCodes.DatabaseNameUnusable)])],
            Server = "Store 1",
        });
        var form = Form();
        var told = 0;
        form.Imported += (_, _) => told++;
        await form.OpenCommand.ExecuteAsync(null);

        await form.ImportCommand.ExecuteAsync(null);

        Assert.Equal(1, told);
        Assert.Equal(3, form.Results.Count);
        Assert.Contains("shop_2", form.Results[1]);
        Assert.Contains(Strings.Get("Problem_DatabaseNameUnusable"), form.Results[2]);
        Assert.True(form.IsOpen);
        Assert.False(form.ImportCommand.CanExecute(null));
    }

    [Fact]
    public async Task What_was_left_out_is_counted_and_named()
    {
        _importer.Found.Add(Source("Old", @"C:\old"));
        _importer.Result = OperationResult<ImportReport>.Success(new ImportReport
        {
            Databases = [new ImportedDatabase("shop", "shop")],
            LeftOut =
            [
                new ImportOmission("site", ImportOmissionKind.Folders, ["private"]),
                new ImportOmission("site", ImportOmissionKind.Links, [.. Enumerable.Range(1, 7).Select(number => $"link{number}")]),
                new ImportOmission("shop", ImportOmissionKind.Events, ["nightly", "weekly"]),
                new ImportOmission("blog", ImportOmissionKind.EventsUnknown, []),
                new ImportOmission("blog", ImportOmissionKind.Options, []),
            ],
        });
        var form = Form();
        await form.OpenCommand.ExecuteAsync(null);

        await form.ImportCommand.ExecuteAsync(null);

        Assert.Equal(6, form.Results.Count);
        Assert.Contains("(1): private", form.Results[1]);
        Assert.Contains("(7): " + Strings.Format(nameof(Strings.Import_LeftOut_More), "link1, link2, link3, link4, link5", 2), form.Results[2]);
        Assert.Contains("(2): nightly, weekly", form.Results[3]);
        Assert.Equal(Strings.Format(nameof(Strings.Import_LeftOut_EventsUnknown), "blog"), form.Results[4]);
        Assert.Equal(Strings.Format(nameof(Strings.Import_LeftOut_Options), "blog"), form.Results[5]);
    }

    [Fact]
    public async Task A_missing_server_and_a_refusal_are_said()
    {
        _importer.Found.Add(Source("Old", @"C:\old"));
        var form = Form();
        await form.OpenCommand.ExecuteAsync(null);

        _importer.Result = OperationResult<ImportReport>.Success(new ImportReport { MissingServer = ["One", "Two"] });
        await form.ImportCommand.ExecuteAsync(null);
        Assert.Contains("One" + Strings.Projects_NeedsPackages_Or + "Two", form.Message);
        Assert.True(form.ImportCommand.CanExecute(null));

        _importer.Result = OperationResult<ImportReport>.Failure(Problem.Error(ProblemCodes.ImportToolRunning));
        await form.ImportCommand.ExecuteAsync(null);
        Assert.Equal(Strings.Get("Problem_ImportToolRunning"), form.Message);
    }
}
