using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>
/// Whether a Project that runs really answers. Its servers run also when its page shows nothing but an error, so the
/// first page is asked for once after each start, and what is wrong with it is said here with what helps.
/// </summary>
public sealed partial class ProjectsViewModel
{
    private readonly SiteChecks? _checks;

    /// <summary>The check that follows a start, while it goes on. Nothing waits for it.</summary>
    internal Task CheckingSite { get; private set; } = Task.CompletedTask;

    private void OnSitesChecked(object? sender, EventArgs e) => ShowSites();

    private void ShowSites()
    {
        foreach (var row in Projects.ToArray())
        {
            // Somebody stopped it. Started again by somebody else it would show what was so before.
            if (row is { IsRunning: false, IsAtWork: false } && IsIdle && _checks?.Of(row.Id) is { IsChecking: false })
            {
                _checks.Forget(row.Id);
            }

            row.ShowSite(_checks?.Of(row.Id));
        }

        CheckSiteCommand.NotifyCanExecuteChanged();
        FixSiteCommand.NotifyCanExecuteChanged();
    }

    private void ForgetSite(ProjectListItem? project)
    {
        if (project is not null)
        {
            _checks?.Forget(project.Id);
        }
    }

    /// <summary>
    /// Once for each start, and not of a Project that lacks something: that is on its page already, and nobody has said
    /// yet that its code may run by itself.
    /// </summary>
    private async Task FollowStartAsync(ProjectListItem? started)
    {
        if (started is not null && _checks is { FollowsStarts: true } checks &&
            await LookedAtAsync(started.Id).ConfigureAwait(true) is { IsRunning: true, HasAddress: true, IsNotReady: false })
        {
            await checks.CheckAsync(started.Id).ConfigureAwait(true);
        }
    }

    private bool CanCheckSite(ProjectListItem? item) =>
        _checks is not null && (item ?? Selected) is { IsRunning: true, IsReady: true, HasAddress: true, IsCheckingSite: false };

    [RelayCommand(CanExecute = nameof(CanCheckSite), AllowConcurrentExecutions = true)]
    private Task CheckSiteAsync(ProjectListItem? item) =>
        (item ?? Selected) is { } project && _checks is { } checks ? checks.CheckAsync(project.Id) : Task.CompletedTask;

    /// <summary>Opens the log that says more about what is wrong with the first page.</summary>
    [RelayCommand]
    private void OpenSiteLog(ProjectListItem? item)
    {
        if ((item ?? Selected) is { } project)
        {
            ShowLogs(project, project.Site?.Log);
        }
    }

    private bool CanFixSite(ProjectListItem? item) => CanActOn(item) && (item ?? Selected) is { HasSiteRemedy: true };

    /// <summary>Does what the button beside it says, and asks for the page again where that may have helped.</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanFixSite))]
    private async Task FixSiteAsync(ProjectListItem? item, CancellationToken cancellationToken)
    {
        if ((item ?? Selected) is not { Site.Remedy: { } remedy } project)
        {
            return;
        }

        switch (remedy)
        {
            case SiteRemedy.OpenSettings settings:
                About(project.Id);
                StatusMessage = _dialogs.OpenTextFile(settings.Path) ? string.Empty : Strings.Format(nameof(Strings.Common_FolderMissing), settings.Path);
                return;

            case SiteRemedy.OpenFolder folder:
                About(project.Id);
                StatusMessage = _dialogs.OpenFolder(folder.Path) ? string.Empty : Strings.Format(nameof(Strings.Common_FolderMissing), folder.Path);
                return;

            case SiteRemedy.FindVersion:
                _navigation?.NavigateTo(typeof(PackagesViewModel));
                return;

            case SiteRemedy.Prepare:
                await LookAtAsync([project]).ConfigureAwait(true);
                await BuildAsync(project, cancellationToken).ConfigureAwait(true);

                // It was started again, which forgets what was said, and nothing follows that when the user wants it so.
                if (project.IsRunning && _checks?.Of(project.Id) is null)
                {
                    await CheckUnlessFollowedAsync(project).ConfigureAwait(true);
                }

                return;

            case SiteRemedy.MakeTables:
                if (_preparation is { } preparation && _dialogs.Ask(new DialogContent(
                    Strings.Format(nameof(Strings.SiteCheck_Tables_Title), project.Name),
                    Strings.SiteCheck_Tables_Message,
                    Strings.SiteCheck_Do_Tables,
                    Strings.Common_Cancel,
                    IsDestructive: false)))
                {
                    await HelpAsync(
                        project,
                        Strings.NewProject_Stage_Finishing,
                        async () => await preparation.MakeTablesAsync(project.Id, null, cancellationToken).ConfigureAwait(true) is var made && made.IsSuccess
                            ? null : made.IsCancelled ? string.Empty : WithItsLastWords(made),
                        Strings.Format(nameof(Strings.SiteCheck_Tables_Done), project.Name)).ConfigureAwait(true);
                }

                return;

            case SiteRemedy.Fix fix:
                var button = Fixes.Describe(fix.What);
                await HelpAsync(
                    project, button.Doing, () => _fixes.ApplyAsync(button, activity => project.Status = activity, cancellationToken), done: string.Empty).ConfigureAwait(true);
                return;

            case SiteRemedy.UseVersion version:
                if (await HelpAsync(
                    project,
                    Strings.Services_Restarting,
                    async () => await _setup.UseRuntimeAsync(project.Id, version.Package, version.Version, cancellationToken).ConfigureAwait(true) is var moved && moved.IsSuccess
                        ? null : OperationText.Describe(moved, Strings.Projects_AssignFailed),
                    done: string.Empty,
                    checks: false).ConfigureAwait(true))
                {
                    await RestartAsync(project, cancellationToken).ConfigureAwait(true);
                    await CheckUnlessFollowedAsync(project).ConfigureAwait(true);
                }

                return;
        }
    }

    /// <param name="help">Null when it is done, empty when the user stopped it, and otherwise why it failed.</param>
    /// <param name="checks">Whether the page is asked for again now.</param>
    private async Task<bool> HelpAsync(ProjectListItem project, string activity, Func<Task<string?>> help, string done, bool checks = true)
    {
        string? reason;
        IsBusy = true;
        About(project.Id);

        try
        {
            using var showing = project.Showing(activity);
            reason = await help().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            reason = string.Empty;
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "What was to help {Project} did not complete", project.Id.Value);
            reason = Strings.Fix_Failed;
        }
        finally
        {
            IsBusy = false;
        }

        // What it runs on may be another version now, or run now.
        await ReadAsync(CancellationToken.None).ConfigureAwait(true);
        _subject = project.Id;
        StatusMessage = reason ?? string.Empty;
        NoticeMessage = reason is null ? done : string.Empty;

        if (reason is null && checks && _checks is { } site)
        {
            CheckingSite = site.CheckAsync(project.Id);
        }

        return reason is null;
    }

    private Task CheckUnlessFollowedAsync(ProjectListItem project) =>
        _checks is { FollowsStarts: false } checks ? checks.CheckAsync(project.Id) : Task.CompletedTask;
}
