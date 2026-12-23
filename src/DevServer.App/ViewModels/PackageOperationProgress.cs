using DevServer.App.Resources;
using DevServer.Core.Abstractions;

namespace DevServer.App.ViewModels;

/// <summary>
/// How far the retrieval inside an install or an update has got, shaped for display.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="IPackageOperations.InstallAsync"/> and
/// <see cref="IPackageOperations.UpdateAsync"/> are the two operations that spend real time
/// before they change anything, and `13` §11.2 requires a long operation to report progress
/// and to be cancellable. This is the reporting half; the cancelling half is the token every
/// command on the Packages screen carries.
/// </para>
/// <para>
/// <b>The reason this type exists rather than a bound percentage.</b>
/// <see cref="RetrievalProgress.TotalBytes"/> is null whenever the source did not say how
/// large the artifact is, and the contract says so deliberately: it is "reported as null
/// rather than guessed, so the presentation layer can show activity without showing a
/// progress bar that is lying about how nearly it is done". A screen that bound a bare
/// percentage would render that case as a bar frozen at zero — which reads as a hang, and
/// is the single most common way a working download looks broken. So the unknown-total case
/// becomes an <em>indeterminate</em> bar with its own sentence, and only a known total ever
/// produces a proportion.
/// </para>
/// <para>
/// <see cref="RetrievalProgress.Verifying"/> is a phase of its own for the same reason: on a
/// large archive the hash takes long enough that a transfer which has visibly reached the
/// end while the application is still working looks like a hang. It is shown as indeterminate
/// too, because nothing reports how far a hash has got.
/// </para>
/// <para>
/// Immutable, and replaced rather than mutated: a progress report arrives many times a
/// second, and a type that raised a notification per property would raise three where one
/// will do. A presentation type rather than <see cref="RetrievalProgress"/> bound directly,
/// per 14-SOLUTION_ARCHITECTURE.md §7.2 rule 6.
/// </para>
/// <para>
/// <b>No byte counts reach the screen.</b> A proportion says everything the user acts on,
/// and the exact size of an artifact is a fact about the vendor's file rather than about
/// their machine — showing it would invite the next line, which is where the file is being
/// written, and `11` forbids that.
/// </para>
/// </remarks>
public sealed class PackageOperationProgress
{
    /// <summary>Builds the display state for one progress report.</summary>
    /// <param name="progress">The report as the retrieval made it.</param>
    public PackageOperationProgress(RetrievalProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);

        // A total of zero is treated exactly like an absent one. It is not a finished
        // download; it is a source that answered with a length nothing can be divided by,
        // and dividing anyway is how a progress bar comes to show a percentage of nothing.
        var hasTotal = progress.TotalBytes is > 0;

        IsIndeterminate = progress.Verifying || !hasTotal;

        Percent = IsIndeterminate
            ? 0d
            : Math.Clamp(progress.BytesReceived * 100d / progress.TotalBytes!.Value, 0d, 100d);

        Text = progress.Verifying
            ? Strings.Packages_Progress_Verifying
            : hasTotal
                // Whole percent, formatted through the active culture like every other
                // number this application shows (§7.2 rule 12 covers versions and paths;
                // this is neither).
                ? Strings.Format("Packages_Progress_Retrieving_Known", Math.Floor(Percent))
                : Strings.Packages_Progress_Retrieving;
    }

    /// <summary>The same for a download asked how far it is, whichever page began it (CR-87).</summary>
    public PackageOperationProgress(DownloadState state)
        : this(new RetrievalProgress { BytesReceived = state.BytesReceived, TotalBytes = state.TotalBytes, Verifying = state.IsChecking })
    {
        if (!state.IsPaused)
        {
            return;
        }

        IsPaused = true;
        Text = IsIndeterminate ? Strings.Downloads_Paused : Strings.Format(nameof(Strings.Packages_Progress_Paused), Math.Floor(Percent));

        // A bar that runs would say that something does.
        IsIndeterminate = false;
    }

    /// <summary>Work that has no file to wait for, or has it.</summary>
    public PackageOperationProgress(PackageWorkKind kind)
    {
        IsIndeterminate = true;
        Text = kind switch
        {
            PackageWorkKind.Update => Strings.Work_Update,
            PackageWorkKind.Remove => Strings.Work_Remove,
            PackageWorkKind.Repair => Strings.Work_Repair,
            _ => Strings.Work_Install,
        };
    }

    public bool IsPaused { get; }

    /// <summary>What is happening right now, already localized.</summary>
    /// <remarks>
    /// Always present. A bar with no sentence beside it cannot distinguish "downloading with
    /// no known size" from "checking the file", and those take different amounts of time for
    /// different reasons.
    /// </remarks>
    public string Text { get; }

    /// <summary>
    /// True when nothing here says how nearly the work is done.
    /// </summary>
    /// <remarks>
    /// The view binds this to the progress bar's indeterminate mode, so an unknown total
    /// animates instead of sitting at zero. Presentation state, not a condition: a source
    /// that does not publish a length is ordinary (`14` §12.5), and reporting it as a
    /// problem would put a warning in front of a user whose download is working.
    /// </remarks>
    public bool IsIndeterminate { get; }

    /// <summary>How much of the artifact has arrived, from 0 to 100. Zero when unknown.</summary>
    /// <remarks>
    /// Clamped rather than trusted. The value is a ratio of two numbers the application did
    /// not produce — one counted locally, one stated by the source — and a source that
    /// understates its own length would otherwise drive a bar past its own end.
    /// </remarks>
    public double Percent { get; }
}
