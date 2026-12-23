using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;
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

    /// <summary>Does it.</summary>
    /// <param name="activity">Told what is happening, for a fix that takes long.</param>
    /// <returns>Null when it is done, empty when the user stopped it, and otherwise why it failed.</returns>
    Task<string?> ApplyAsync(FixItem fix, Action<string>? activity = null, CancellationToken cancellationToken = default);
}

/// <summary>One thing that can be done about a failure, as a button.</summary>
/// <param name="Text">What it does, in the words of the thing it does it to.</param>
/// <param name="Doing">What the row says while it is done.</param>
public sealed record FixItem(ProblemFix Fix, string Text, string Doing);

internal sealed class Fixes(IProblemFixes fixes, ILogger<Fixes> log) : IFixes
{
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
        _ => new FixItem(fix, Strings.Fix_ChooseEnvironment, Strings.Fix_ChooseEnvironment_Doing),
    };

    internal static string Describe(InstallProgress progress) => progress.Download is { TotalBytes: > 0 and var total } download
        ? Strings.Format(nameof(Strings.Fix_Install_Percent), progress.Name, download.BytesReceived * 100 / total)
        : Strings.Format(nameof(Strings.Fix_Install_Doing), progress.Name);
}
