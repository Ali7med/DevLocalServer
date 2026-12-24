using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>What is being done with Projects, as the pages see it (CR-88).</summary>
public sealed class LiveProjectsTests : IDisposable
{
    private readonly TestTime _time = new();
    private readonly ProjectActivity _activity;
    private readonly LiveProjects _live;

    public LiveProjectsTests()
    {
        _activity = new ProjectActivity(_time);
        _live = new LiveProjects(_activity, null, _time);
    }

    public void Dispose() => _live.Dispose();

    [Fact]
    public void The_pages_are_told_at_every_step_and_every_second_and_never_while_nothing_goes_on()
    {
        var told = 0;
        _live.Changed += (_, _) => told++;
        var project = ProjectId.New();
        Assert.Equal((0, null), (_time.Timers, _live.Of(project)));

        var job = _activity.Begin(ProjectJobKind.Make, "shop");
        job.Concerns(project);
        job.Reaches(ProjectJobStep.Files);
        Assert.Equal((3, 1, "shop"), (told, _time.Timers, _live.Of(project)?.Name));

        job.Reaches(ProjectJobStep.Files, "one line");
        Assert.Null(_live.Of(project)!.Detail);
        _time.Pass(TimeSpan.FromSeconds(1));
        Assert.Equal((4, "one line"), (told, _live.Of(project)!.Detail));

        _live.Stop(_live.Current[0].Id);
        Assert.True(job.Token.IsCancellationRequested);

        job.Dispose();
        Assert.Equal((5, 0, null), (told, _time.Timers, _live.Of(project)));

        _live.Dispose();
        _activity.Begin(ProjectJobKind.Make, "blog").Dispose();
        Assert.Equal((5, 0), (told, _time.Timers));
    }

    [Fact]
    public void Each_step_says_how_long_it_took_and_the_last_one_how_long_it_has_been()
    {
        using var job = _activity.Begin(ProjectJobKind.Make, "shop");
        var item = new ProjectMakingItem(_activity.Current[0], takesLong: true);
        void Look() => item.Show(_activity.Current[0], _time.Now);
        Look();
        Assert.Equal((Strings.Projects_Making_Heading, true, true, Strings.Projects_Step_Preparing), (item.Heading, item.IsNew, item.TakesLong, item.Now));
        Assert.All(item.Steps, step => Assert.Equal((ProjectStepState.Waiting, string.Empty), (step.State, step.Time)));

        job.Reaches(ProjectJobStep.Preparing);
        _time.Now += TimeSpan.FromSeconds(2);
        job.Reaches(ProjectJobStep.Files, "compiling");
        _time.Now += TimeSpan.FromSeconds(65);
        Look();

        Assert.Equal([ProjectStepState.Done, ProjectStepState.Now, ProjectStepState.Waiting, ProjectStepState.Waiting], item.Steps.Select(step => step.State));
        Assert.Equal((App.Presentation.TimeText.Of(TimeSpan.FromSeconds(2)), App.Presentation.TimeText.Of(TimeSpan.FromSeconds(65))), (item.Steps[0].Time, item.Steps[1].Time));
        Assert.Equal((Strings.Projects_Step_Files, "compiling", App.Presentation.TimeText.Of(TimeSpan.FromSeconds(67))), (item.Now, item.Detail, item.Elapsed));

        // One that this kind has no use for is not still to come once a later one began.
        job.Reaches(ProjectJobStep.Finishing);
        Look();
        Assert.Equal([ProjectStepState.Done, ProjectStepState.Done, ProjectStepState.Done, ProjectStepState.Now], item.Steps.Select(step => step.State));
        Assert.Equal((string.Empty, string.Empty), (item.Steps[2].Time, item.Detail));

        job.Reaches(ProjectJobStep.TakingAway);
        Look();
        Assert.Equal((true, false, Strings.Projects_TakingAway), (item.IsTakenAway, item.CanStop, item.Status));
    }

    [Fact]
    public void A_project_that_is_set_up_from_its_file_begins_with_what_is_installed()
    {
        using var job = _activity.Begin(ProjectJobKind.SetUp, "shop", ProjectId.New());
        job.Installs(new InstallProgress("Acme 1.0", new RetrievalProgress { BytesReceived = 25, TotalBytes = 100 }));
        var item = new ProjectMakingItem(_activity.Current[0], takesLong: true);
        item.Show(_activity.Current[0], _time.Now);

        Assert.Equal((false, false, Strings.Projects_SettingUp_Heading), (item.IsNew, item.TakesLong, item.Heading));
        Assert.Equal((Strings.Projects_Step_Installing, ProjectStepState.Now), (item.Steps[0].Text, item.Steps[0].State));
        Assert.Equal(Strings.Format(nameof(Strings.Fix_Install_Percent), "Acme 1.0", 25), item.Detail);
    }
}
