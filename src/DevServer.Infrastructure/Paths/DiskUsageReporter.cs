using System.Globalization;
using System.IO;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Infrastructure.Paths;

/// <summary>
/// Measures how many bytes one of the application's storage areas holds, by walking it.
/// </summary>
/// <remarks>
/// <para>
/// The realization of <see cref="IDiskUsageReporter"/>. There is no cheaper way to get this
/// number on Windows: no counter reports the size of an arbitrary directory, so the tree is
/// walked. That is why the contract is asynchronous — the cost is real and it is paid on a
/// pool thread, never on the thread that draws the window.
/// </para>
/// <para>
/// <b>The walk is explicit rather than recursive, and enumerates one directory at a
/// time.</b> The obvious implementation — <c>EnumerateFiles(root, "*",
/// SearchOption.AllDirectories)</c> — throws the moment it meets a folder this process may
/// not open, and everything counted up to that point is lost. That failure mode is exactly
/// the one this capability exists to avoid: it turns "part of this is unreadable" into "no
/// figure at all", and on a machine with one locked subtree the dashboard would never show
/// a number again. Enumerating per directory means a refusal costs that directory and
/// nothing else, and the caller is told the total is an undercount.
/// </para>
/// <para>
/// <b>Reparse points are counted as names, not as trees.</b> A junction or symbolic link
/// pointing back up its own tree makes the walk run forever, and one pointing at another
/// volume would attribute somebody else's bytes to this application. Neither is a size of
/// this area, so the link is not followed.
/// </para>
/// <para>
/// <b>Nothing here decides anything</b> (`14` §5.7). It counts what it could count, says
/// which parts it could not, and never converts an unreadable folder into a zero — the
/// judgement about what to show belongs to the caller and the wording to the presentation
/// layer.
/// </para>
/// </remarks>
public sealed class DiskUsageReporter : IDiskUsageReporter
{
    private readonly IAppPaths _paths;

    public DiskUsageReporter(IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        _paths = paths;
    }

    /// <inheritdoc />
    public async Task<OperationResult<long>> MeasureAsync(
        DiskArea area,
        CancellationToken cancellationToken = default)
    {
        var root = RootOf(area);

        // The file system API is synchronous — there is no asynchronous directory
        // enumeration — so the hop to a pool thread happens here, in Infrastructure, and
        // once for the whole walk. Doing it here rather than leaving it to each caller is
        // what makes the contract's asynchrony true rather than decorative: a member that
        // returned a completed Task after blocking for four seconds would satisfy the
        // signature and freeze every screen that awaited it.
        try
        {
            return await Task
                .Run(() => Measure(area, root, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The caller withdrew the question. Not a condition, and not something the user
            // should be told about.
            return OperationResult<long>.Cancelled();
        }
    }

    /// <summary>Where an area lives, resolved from the one contract that owns the layout.</summary>
    /// <remarks>
    /// Read through <see cref="IAppPaths"/> rather than composed here, so this type cannot
    /// become a second opinion about where anything is kept — which is the same reason
    /// <c>IArtifactCache</c> exists as one type rather than as a path built twice.
    /// </remarks>
    private string RootOf(DiskArea area) => area switch
    {
        DiskArea.InstalledPackages => _paths.PackagesDirectory,
        DiskArea.RetrievedArtifacts => _paths.DefaultDownloadDirectory,

        // Unreachable while the enum and this switch agree. Left as a throw rather than a
        // default of one of the two: silently measuring the wrong folder for a new area
        // would produce a number that is right about something nobody asked about.
        _ => throw new ArgumentOutOfRangeException(nameof(area), area, null),
    };

    private static OperationResult<long> Measure(
        DiskArea area,
        string root,
        CancellationToken cancellationToken)
    {
        var component = area.ToString();

        if (!Directory.Exists(root))
        {
            // A true zero: there is no folder, so nothing is stored. Marked all the same, so
            // that a caller can tell this zero from a measured one.
            return OperationResult<long>.SuccessWithProblems(
                0,
                Problem.Warning(ProblemCodes.DiskUsageAreaMissing, component, root));
        }

        long total = 0;
        var refused = 0;
        var examined = 0;
        var pending = new Stack<DirectoryInfo>();

        pending.Push(new DirectoryInfo(root));

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var current = pending.Pop();
            var isRoot = examined++ == 0;

            try
            {
                foreach (var file in current.EnumerateFiles())
                {
                    // Length comes from the enumeration's own record, so no second call to
                    // the file system is made and a file deleted while the walk runs cannot
                    // turn into an exception here.
                    total += file.Length;
                }

                foreach (var child in current.EnumerateDirectories())
                {
                    if (child.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        // Not descended into. Its target's bytes are not stored here, and
                        // a link that points at an ancestor would make this loop forever.
                        continue;
                    }

                    pending.Push(child);
                }
            }
            catch (Exception exception) when (
                exception is UnauthorizedAccessException or IOException)
            {
                if (isRoot)
                {
                    // Nothing was established. Reporting the zero accumulated so far would
                    // say "this area holds nothing", which is a claim, not an absence of
                    // one — and it is the specific lie this capability was built to stop.
                    return OperationResult<long>.Failure(
                        Problem.Warning(ProblemCodes.DiskUsageUnreadable, component, root));
                }

                // One directory beneath the root that this process may not read, or that
                // went away while the walk was running. Counted as a gap rather than as the
                // end of the measurement: the rest of the tree is still worth reporting, and
                // the caller is told the total is short.
                refused++;
            }
        }

        if (refused == 0)
        {
            return OperationResult<long>.Success(total);
        }

        return OperationResult<long>.SuccessWithProblems(
            total,
            Problem.Warning(
                ProblemCodes.DiskUsagePartiallyMeasured,
                component,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} directories under {1} could not be read",
                    refused,
                    root)));
    }
}
