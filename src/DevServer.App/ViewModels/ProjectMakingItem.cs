using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;

namespace DevServer.App.ViewModels;

/// <summary>How far the making of a Project is, on its row and on its page (CR-88).</summary>
public sealed partial class ProjectMakingItem : ObservableObject
{
    private static readonly ProjectJobStep[] Made =
        [ProjectJobStep.Preparing, ProjectJobStep.Files, ProjectJobStep.Database, ProjectJobStep.Finishing];

    private static readonly ProjectJobStep[] SetUp =
        [ProjectJobStep.Installing, ProjectJobStep.Files, ProjectJobStep.Database, ProjectJobStep.Finishing];

    private readonly ProjectJobStep[] _expected;

    public ProjectMakingItem(ProjectJob job, bool takesLong)
    {
        ArgumentNullException.ThrowIfNull(job);

        JobId = job.Id;
        IsNew = job.Kind is ProjectJobKind.Make;
        Heading = IsNew ? Strings.Projects_Making_Heading : Strings.Projects_SettingUp_Heading;
        TakesLong = takesLong && IsNew;
        _expected = IsNew ? Made : SetUp;
        Steps = [.. _expected.Select(step => new ProjectStepItem(TextOf(step)))];
    }

    public Guid JobId { get; }

    /// <summary>Whether nothing was there before. Stopping it takes away what there is.</summary>
    public bool IsNew { get; }

    public string Heading { get; }

    /// <summary>Whether it is of a kind that compiles everything once, and is silent for minutes.</summary>
    public bool TakesLong { get; }

    public ObservableCollection<ProjectStepItem> Steps { get; }

    /// <summary>The step that goes on.</summary>
    [ObservableProperty]
    private string now = string.Empty;

    /// <summary>For how long it has been going on, all of it.</summary>
    [ObservableProperty]
    private string elapsed = string.Empty;

    /// <summary>What the program at work last said, or empty.</summary>
    [ObservableProperty]
    private string detail = string.Empty;

    /// <summary>Why this is shown instead of the form for another one, or empty.</summary>
    [ObservableProperty]
    private string note = string.Empty;

    /// <summary>Whether it was stopped or failed, and what there is is being removed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStop))]
    private bool isTakenAway;

    public bool CanStop => !IsTakenAway;

    /// <summary>What a row says about it in one line.</summary>
    public string Status => IsTakenAway ? Strings.Projects_TakingAway
        : Strings.Format(IsNew ? nameof(Strings.Projects_Making_Status) : nameof(Strings.Projects_SettingUp_Status), Elapsed);

    internal void Show(ProjectJob job, DateTimeOffset time)
    {
        var current = job.Steps.Count > 0 ? job.Steps[^1] : null;

        IsTakenAway = current?.Step is ProjectJobStep.TakingAway;
        Elapsed = TimeText.Of(time - job.StartedAt);
        Now = current is null ? TextOf(_expected[0]) : TextOf(current.Step);
        Detail = job.Install is { } install ? Fixes.Describe(install) : job.Detail ?? string.Empty;

        for (var index = 0; index < _expected.Length; index++)
        {
            Show(Steps[index], _expected[index], job, time);
        }

        OnPropertyChanged(nameof(Status));
    }

    private void Show(ProjectStepItem item, ProjectJobStep step, ProjectJob job, DateTimeOffset time)
    {
        for (var index = 0; index < job.Steps.Count; index++)
        {
            if (job.Steps[index].Step != step)
            {
                continue;
            }

            var isLast = index == job.Steps.Count - 1;
            item.State = isLast ? ProjectStepState.Now : ProjectStepState.Done;
            item.Time = TimeText.Of((isLast ? time : job.Steps[index + 1].StartedAt) - job.Steps[index].StartedAt);
            return;
        }

        // One that was not needed is not still to come once a later one began.
        item.State = job.Steps.Any(begun => Array.IndexOf(_expected, begun.Step) > Array.IndexOf(_expected, step))
            ? ProjectStepState.Done
            : ProjectStepState.Waiting;
        item.Time = string.Empty;
    }

    private static string TextOf(ProjectJobStep step) => step switch
    {
        ProjectJobStep.Installing => Strings.Projects_Step_Installing,
        ProjectJobStep.Files => Strings.Projects_Step_Files,
        ProjectJobStep.Database => Strings.Projects_Step_Database,
        ProjectJobStep.Finishing => Strings.Projects_Step_Finishing,
        ProjectJobStep.TakingAway => Strings.Projects_TakingAway,
        _ => Strings.Projects_Step_Preparing,
    };
}

/// <summary>One step of it.</summary>
public sealed partial class ProjectStepItem(string text) : ObservableObject
{
    public string Text { get; } = text;

    [ObservableProperty]
    private ProjectStepState state;

    /// <summary>How long it took, or has taken so far.</summary>
    [ObservableProperty]
    private string time = string.Empty;
}

public enum ProjectStepState
{
    Waiting = 0,

    Now = 1,

    Done = 2,
}
