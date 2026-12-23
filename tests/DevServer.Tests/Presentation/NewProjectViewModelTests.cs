using DevServer.App.Resources;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>The form that makes a new Project (CR-65).</summary>
public sealed class NewProjectViewModelTests
{
    private readonly FakeProjectCreator _creator = new();
    private readonly FakeApplicationSettingsService _settings = new();

    private NewProjectViewModel Form() =>
        new(_creator, _settings, new FakeDialogService(), NullLogger<NewProjectViewModel>.Instance);

    [Fact]
    public async Task It_opens_ready_to_be_given_a_name()
    {
        var form = Form();
        await form.OpenCommand.ExecuteAsync(null);

        Assert.True(form.IsOpen);
        Assert.Equal(["Acme", "Other"], form.Kinds.Select(kind => kind.Name));
        Assert.True(form.Kinds[0].IsChosen);
        Assert.True(Path.IsPathFullyQualified(form.Parent));
        Assert.False(form.CreateCommand.CanExecute(null));

        form.Name = "Shop";
        Assert.True(form.CreateCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_project_that_was_made_is_handed_on_and_its_place_remembered()
    {
        var form = Form();
        NewProject? made = null;
        form.Created += (_, project) => made = project;
        await form.OpenCommand.ExecuteAsync(null);
        form.ChooseCommand.Execute(form.Kinds[1]);
        form.Name = " Shop ";
        form.Parent = @"D:\work";

        await form.CreateCommand.ExecuteAsync(null);

        Assert.Equal("Shop", made!.Project!.Name);
        Assert.Equal("other", _creator.Asked!.Type.Value);
        Assert.Equal(@"D:\work", _settings.Current.ProjectsFolder);
        Assert.False(form.IsOpen);
        Assert.False(form.IsWorking);

        await form.OpenCommand.ExecuteAsync(null);
        Assert.Empty(form.Name);
        Assert.Equal(@"D:\work", form.Parent);
    }

    [Fact]
    public async Task What_is_missing_is_named_and_the_form_stays()
    {
        _creator.Result = OperationResult<NewProject>.Success(new NewProject { Missing = [["One", "Two"], ["Three"]] });
        var form = Form();
        await form.OpenCommand.ExecuteAsync(null);
        form.Name = "Shop";

        await form.CreateCommand.ExecuteAsync(null);

        Assert.True(form.IsOpen);
        Assert.Equal("Shop", form.Name);
        Assert.Contains("One" + Strings.Projects_NeedsPackages_Or + "Two" + Strings.Projects_NeedsPackages_And + "Three", form.Failure);
    }

    [Fact]
    public async Task A_failure_is_said_and_stopping_it_is_not_one()
    {
        var form = Form();
        await form.OpenCommand.ExecuteAsync(null);
        form.Name = "Shop";

        _creator.Result = OperationResult<NewProject>.Failure(Problem.Error(ProblemCodes.ProjectFolderTaken));
        await form.CreateCommand.ExecuteAsync(null);
        Assert.Equal(Strings.Get("Problem_ProjectFolderTaken"), form.Failure);

        _creator.Result = OperationResult<NewProject>.Cancelled();
        await form.CreateCommand.ExecuteAsync(null);
        Assert.Empty(form.Failure);
        Assert.True(form.IsOpen);
    }
}
