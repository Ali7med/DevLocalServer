using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>
/// What the Projects lack on this computer. Finding that out reads their files and may ask a database server, so it is
/// done for those somebody sees, and again only when something may have changed it.
/// </summary>
public sealed partial class ProjectsViewModel
{
    /// <summary>More at a time and opening the page would keep the disk from whatever else needs it.</summary>
    internal const int MostLooks = 3;

    private readonly SemaphoreSlim _looks = new(MostLooks);

    /// <summary>The Projects on the screen, as the page said. Null while no page says it.</summary>
    private IReadOnlyList<ProjectListItem>? _seen;

    /// <summary>The looks that go on, for whoever needs what they find.</summary>
    internal Task Looking { get; private set; } = Task.CompletedTask;

    /// <summary>Which Projects are on the screen now: those a list shows, or none. The open one always is.</summary>
    internal void Sees(IReadOnlyList<ProjectListItem> rows)
    {
        _seen = rows;
        LookAtTheRest();
    }

    private bool IsSeen(ProjectListItem row) => ReferenceEquals(row, Selected) || _seen?.Contains(row) != false;

    /// <summary>Looks at what is on the screen and was not looked at since something changed.</summary>
    private void LookAtTheRest()
    {
        // While the list is read it is not known yet what of it stays. All that is seen is looked at after that.
        if (HasLoaded && !IsLoading && Projects.Where(row => !row.IsLookedAt && IsSeen(row)).ToArray() is { Length: > 0 } rows)
        {
            _ = LookAtAsync(rows);
        }
    }

    /// <summary>One Project, once it is known what it lacks. Null when it is not on the list.</summary>
    private async Task<ProjectListItem?> LookedAtAsync(ProjectId project)
    {
        if (Projects.FirstOrDefault(row => row.Id == project) is not { } row)
        {
            return null;
        }

        await (row.IsLookedAt ? Looking : LookAtAsync([row])).ConfigureAwait(true);
        return row;
    }

    private Task LookAtAsync(IReadOnlyList<ProjectListItem> rows)
    {
        // With those that go on already: whoever waits may need one of them.
        return Looking = Task.WhenAll([.. rows.Select(LookAtAsync), Looking.IsCompleted ? Task.CompletedTask : Looking]);
    }

    private async Task LookAtAsync(ProjectListItem row)
    {
        row.IsLookedAt = true;
        var mine = ++row.LastLook;
        await _looks.WaitAsync().ConfigureAwait(true);

        try
        {
            if (mine != row.LastLook)
            {
                return;
            }

            // One that is being made is missing something at every moment.
            var (readiness, isDescribed) = await LookAsync(row, isWhole: !row.IsUnfinished && !IsBeingMade(row)).ConfigureAwait(true);

            if (mine == row.LastLook)
            {
                row.ApplyReadiness(IsBeingMade(row) ? null : readiness, isDescribed);
                BuildCommand.NotifyCanExecuteChanged();
            }
        }
        catch (Exception ex)
        {
            // Nobody asked for this look. Without it the page says no more than before.
            _log.LogError(ex, "What {Project} lacks could not be found out", row.Id.Value);
        }
        finally
        {
            _looks.Release();
        }
    }

    private bool IsBeingMade(ProjectListItem row) => _live.Of(row.Id) is { IsMaking: true };

    private async Task<(ProjectReadiness? Readiness, bool IsDescribed)> LookAsync(ProjectListItem row, bool isWhole)
    {
        var described = await _blueprints.ReadAsync(row.Location).ConfigureAwait(false);
        var isDescribed = described is not null && !await _blueprints.IsMetAsync(row.Id, described).ConfigureAwait(false);

        return (isWhole && _preparation is { } preparation ? await preparation.LookAsync(row.Id).ConfigureAwait(false) : null, isDescribed);
    }
}
