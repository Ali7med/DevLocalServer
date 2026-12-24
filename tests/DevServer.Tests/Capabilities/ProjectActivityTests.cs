using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>What is being done with Projects, as everybody sees it (CR-88).</summary>
public sealed class ProjectActivityTests
{
    private readonly TestTime _time = new();
    private readonly ProjectActivity _activity;
    private int _told;

    public ProjectActivityTests()
    {
        _activity = new ProjectActivity(_time);
        _activity.Changed += (_, _) => _told++;
    }

    private ProjectJob Job => Assert.Single(_activity.Current);

    [Fact]
    public void A_job_is_seen_from_its_beginning_to_its_end_with_each_step_and_when_it_began()
    {
        var began = _time.Now;
        var project = ProjectId.New();
        var job = _activity.Begin(ProjectJobKind.Make, "shop");
        Assert.Equal((ProjectJobKind.Make, "shop", null, true, began), (Job.Kind, Job.Name, Job.Project, Job.IsMaking, Job.StartedAt));
        Assert.Empty(Job.Steps);

        job.Reaches(ProjectJobStep.Preparing);
        job.Concerns(project);
        _time.Now += TimeSpan.FromSeconds(2);
        job.Reaches(ProjectJobStep.Files);
        Assert.Equal(4, _told);

        // What a program says comes many times a second, and whoever wants it asks.
        job.Reaches(ProjectJobStep.Files, "one");
        job.Reaches(ProjectJobStep.Files, "two");
        job.Reaches(ProjectJobStep.Files);
        Assert.Equal(4, _told);
        Assert.Equal((project, "two"), (Job.Project, Job.Detail));
        Assert.Equal(
            [new ProjectJobProgress(ProjectJobStep.Preparing, began), new ProjectJobProgress(ProjectJobStep.Files, began.AddSeconds(2))], Job.Steps);

        // It says nothing about the next step.
        job.Reaches(ProjectJobStep.Database);
        Assert.Null(Job.Detail);

        job.Dispose();
        Assert.Empty(_activity.Current);
        Assert.Equal(6, _told);

        job.Dispose();
        Assert.Equal(6, _told);
    }

    [Fact]
    public void What_is_installed_for_it_is_part_of_it_until_something_else_is_done()
    {
        using var job = _activity.Begin(ProjectJobKind.SetUp, "shop", ProjectId.New());

        job.Installs(new InstallProgress("Acme 1.0"));
        Assert.Equal((ProjectJobStep.Installing, "Acme 1.0"), (Job.Steps[^1].Step, Job.Install!.Name));

        job.Reaches(ProjectJobStep.Files, "copied");
        Assert.Equal((null, "copied"), (Job.Install, Job.Detail));
        Assert.Equal(2, Job.Steps.Count);
    }

    [Theory]
    [InlineData(ProjectJobKind.Make, true)]
    [InlineData(ProjectJobKind.SetUp, true)]
    [InlineData(ProjectJobKind.Import, false)]
    [InlineData(ProjectJobKind.Start, false)]
    [InlineData(ProjectJobKind.Restart, false)]
    public void Only_a_project_that_is_made_cannot_be_used_meanwhile(ProjectJobKind kind, bool isMaking)
    {
        using var job = _activity.Begin(kind, "shop");
        Assert.Equal(isMaking, Job.IsMaking);
    }

    [Fact]
    public void Anybody_can_stop_one_and_only_its_owner_ends_it()
    {
        using var first = _activity.Begin(ProjectJobKind.Make, "shop");
        using var second = _activity.Begin(ProjectJobKind.Make, "blog");

        _activity.Stop(Guid.NewGuid());
        _activity.Stop(_activity.Current[1].Id);

        Assert.Equal((false, true), (first.Token.IsCancellationRequested, second.Token.IsCancellationRequested));

        // It still has to take away what it made.
        Assert.Equal(["shop", "blog"], _activity.Current.Select(job => job.Name));

        // Whoever asked for it can stop it as before, and one that is over is nothing to stop.
        using var asked = new CancellationTokenSource();
        var third = _activity.Begin(ProjectJobKind.Make, "forum", cancellationToken: asked.Token);
        var id = _activity.Current[^1].Id;
        asked.Cancel();
        Assert.True(third.Token.IsCancellationRequested);
        third.Dispose();
        _activity.Stop(id);
    }
}
