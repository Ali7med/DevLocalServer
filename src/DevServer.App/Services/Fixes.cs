using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.App.Services;

/// <summary>What a page needs to put "Fix this" beside a failure (CR-68).</summary>
public interface IFixes
{
    /// <summary>The button for these problems, or null when there is nothing this application could do.</summary>
    Task<FixItem?> ForAsync(IReadOnlyList<Problem> problems, ProblemContext context);

    /// <summary>The button that installs what is missing.</summary>
    Task<FixItem?> ForMissingAsync(IReadOnlyList<IReadOnlyList<string>> missing);

    /// <summary>Why the server did not start that one of these problems is about, or null when none is.</summary>
    Task<ServiceFailure?> ExplainAsync(IReadOnlyList<Problem> problems, ServiceSubject? service = null);

    /// <summary>Opens the Logs page on the log that says so.</summary>
    void ShowLog(ServiceFailure failure);

    /// <summary>Opens the settings file it complains about.</summary>
    void OpenSettingsFile(ServiceFailure failure);

    /// <summary>Does it.</summary>
    /// <param name="activity">Told what is happening, for a fix that takes long.</param>
    /// <returns>Null when it is done, empty when the user stopped it, and otherwise why it failed.</returns>
    Task<string?> ApplyAsync(FixItem fix, Action<string>? activity = null, CancellationToken cancellationToken = default);
}

/// <summary>One thing that can be done about a failure, as a button.</summary>
/// <param name="Text">What it does, in the words of the thing it does it to.</param>
/// <param name="Doing">What the row says while it is done.</param>
public sealed record FixItem(ProblemFix Fix, string Text, string Doing);

internal sealed class Fixes(
    IProblemFixes fixes, IServiceFailures failures, INavigationService navigation, IDialogService dialogs, ILogger<Fixes> log,
    IDatabaseRescue? rescue = null) : IFixes
{
    public async Task<ServiceFailure?> ExplainAsync(IReadOnlyList<Problem> problems, ServiceSubject? service = null)
    {
        try
        {
            return await failures.ExplainAsync(problems, service).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // That it did not start is on the screen. Without the reason it is no worse than before.
            log.LogError(ex, "Why a server did not start could not be found out");
            return null;
        }
    }

    public void ShowLog(ServiceFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        navigation.NavigateTo(typeof(LogsViewModel));

        if (navigation.Current is LogsViewModel page)
        {
            page.OpenWhenListed(failure.Log);
        }
    }

    public void OpenSettingsFile(ServiceFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        if (failure.SettingsFile is { } file && !dialogs.OpenTextFile(file))
        {
            dialogs.ShowError(failure.Name, Strings.Format(nameof(Strings.Common_FolderMissing), file));
        }
    }

    public async Task<FixItem?> ForAsync(IReadOnlyList<Problem> problems, ProblemContext context)
    {
        try
        {
            return problems.Count > 0 && await fixes.FindAsync(problems, context).ConfigureAwait(true) is { } fix ? Describe(fix) : null;
        }
        catch (Exception ex)
        {
            // The failure itself is on the screen. Without a button it is no worse than before.
            log.LogError(ex, "What would fix {Code} could not be worked out", problems[0].Code);
            return null;
        }
    }

    public async Task<FixItem?> ForMissingAsync(IReadOnlyList<IReadOnlyList<string>> missing)
    {
        try
        {
            return await fixes.InstallingAsync(missing).ConfigureAwait(true) is { } fix ? Describe(fix) : null;
        }
        catch (Exception ex)
        {
            log.LogError(ex, "What is missing could not be looked up");
            return null;
        }
    }

    public async Task<string?> ApplyAsync(FixItem fix, Action<string>? activity = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fix);

        try
        {
            if (fix.Fix is ProblemFix.Rescue damaged && rescue is not null)
            {
                return await RescueAsync(damaged, activity, cancellationToken).ConfigureAwait(true);
            }

            var result = await fixes.ApplyAsync(
                fix.Fix,
                activity is null ? null : new Progress<InstallProgress>(progress => activity(Describe(progress))),
                cancellationToken).ConfigureAwait(true);

            return result.IsSuccess ? null
                : result.IsCancelled ? string.Empty
                : OperationText.Describe(result, Strings.Fix_Failed);
        }
        catch (OperationCanceledException)
        {
            return string.Empty;
        }
        catch (Exception ex)
        {
            log.LogError(ex, "{Fix} did not complete", fix.Fix.GetType().Name);
            return Strings.Fix_Failed;
        }
    }

    /// <summary>It takes minutes and changes where the data is, so it is asked for, and what came of it is told by name.</summary>
    private async Task<string?> RescueAsync(ProblemFix.Rescue fix, Action<string>? activity, CancellationToken cancellationToken)
    {
        if (!dialogs.Ask(new DialogContent(
            Strings.Format(nameof(Strings.Rescue_Title), fix.Name),
            Strings.Rescue_Message,
            Strings.Rescue_Confirm,
            Strings.Common_Cancel,
            IsDestructive: false)))
        {
            return string.Empty;
        }

        var result = await rescue!.RescueAsync(
            fix.Service,
            activity is null ? null : new Progress<DatabaseRescueStage>(stage => activity(stage switch
            {
                DatabaseRescueStage.Copying => Strings.Rescue_Copying,
                DatabaseRescueStage.Reading => Strings.Rescue_Reading,
                _ => Strings.Rescue_Filling,
            })),
            cancellationToken).ConfigureAwait(true);

        if (result.Value is not { } rescued)
        {
            return result.IsCancelled ? string.Empty : ProblemText.Describe(result.Problems[0]);
        }

        dialogs.ShowMessage(Strings.Rescue_Done_Title, Describe(rescued));
        return null;
    }

    internal static string Describe(DatabasesRescued rescued)
    {
        ArgumentNullException.ThrowIfNull(rescued);

        var lines = new List<string>();

        if (rescued.Whole.Count > 0)
        {
            lines.Add(Strings.Format(nameof(Strings.Rescue_Done_Whole), string.Join(", ", rescued.Whole)));
        }

        lines.AddRange(rescued.Parts.Select(part =>
            Strings.Format(nameof(Strings.Rescue_Done_Part), part.Database, string.Join(", ", part.LostTables))));

        if (rescued.Lost.Count > 0)
        {
            lines.Add(Strings.Format(nameof(Strings.Rescue_Done_Lost), string.Join(", ", rescued.Lost)));
        }

        if (rescued.WithoutExtras)
        {
            lines.Add(Strings.Rescue_Done_Extras);
        }

        lines.Add(Strings.Format(nameof(Strings.Rescue_Done_Folder), ProblemText.LeftToRight(rescued.Folder)));

        return string.Join(Environment.NewLine + Environment.NewLine, lines);
    }

    internal static FixItem Describe(ProblemFix fix) => fix switch
    {
        ProblemFix.ChangePort port => new FixItem(
            fix, Strings.Format(nameof(Strings.Fix_ChangePort), port.To), Strings.Format(nameof(Strings.Fix_ChangePort_Doing), port.Name, port.To)),
        ProblemFix.StopOther other => new FixItem(
            fix, Strings.Format(nameof(Strings.Fix_StopOther), other.Name), Strings.Format(nameof(Strings.Fix_StopOther_Doing), other.Name)),
        ProblemFix.StartOther other => new FixItem(
            fix, Strings.Format(nameof(Strings.Fix_StartOther), other.Name), Strings.Format(nameof(Strings.Fix_StartOther_Doing), other.Name)),
        ProblemFix.Repair repair => new FixItem(
            fix, Strings.Format(nameof(Strings.Fix_Repair), repair.Name), Strings.Format(nameof(Strings.Fix_Repair_Doing), repair.Name)),
        ProblemFix.Install install => new FixItem(
            fix,
            Strings.Format(nameof(Strings.Fix_Install), string.Join(Strings.Projects_NeedsPackages_And, install.Names)),
            Strings.Format(nameof(Strings.Fix_Install_Doing), string.Join(Strings.Projects_NeedsPackages_And, install.Names))),
        ProblemFix.Rescue rescue => new FixItem(fix, Strings.Fix_Rescue, Strings.Format(nameof(Strings.Fix_Rescue_Doing), rescue.Name)),
        ProblemFix.TurnOnModule module => new FixItem(
            fix, Strings.Format(nameof(Strings.Fix_TurnOnModule), module.Module), Strings.Format(nameof(Strings.Fix_TurnOnModule_Doing), module.Module, module.Name)),
        _ => new FixItem(fix, Strings.Fix_ChooseEnvironment, Strings.Fix_ChooseEnvironment_Doing),
    };

    internal static string Describe(InstallProgress progress) => progress.Download is { TotalBytes: > 0 and var total } download
        ? Strings.Format(nameof(Strings.Fix_Install_Percent), progress.Name, download.BytesReceived * 100 / total)
        : Strings.Format(nameof(Strings.Fix_Install_Doing), progress.Name);
}
