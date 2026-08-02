using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Answers how many bytes one of this application's own storage areas is using.
/// </summary>
/// <remarks>
/// <para>
/// The gap this fills is a small one that nothing else could fill.
/// <see cref="IAppPaths"/> answers where the areas are, <see cref="IArtifactCache"/>
/// answers whether one artifact is present, and an installation record carries no size at
/// all — so "how much disk am I using" was a question the whole solution could name and
/// none of it could answer. The dashboard said so in as many words rather than showing a
/// figure nothing had measured, which was right as an interim and is not an answer.
/// </para>
/// <para>
/// <b>Why the contract takes an area rather than a path.</b> A member taking a directory
/// would be a general "measure any folder" facility, and its first caller in L5 would be
/// composing a path — which `14` §7.2 rule 2 forbids a ViewModel from doing, and which
/// would put a second copy of the layout beside <see cref="IAppPaths"/>. The set of areas
/// is closed and small; the realization resolves each one from the same paths contract
/// everything else uses, so there is exactly one answer to where each area lives.
/// </para>
/// <para>
/// <b>Why it is asynchronous and cancellable, and not optionally so.</b> Measuring means
/// walking a tree that holds entire installed runtimes; on a cold cache it is seconds, not
/// milliseconds. A synchronous member would be called from a screen and would freeze it —
/// `11` requires long operations to be cancellable and `14` §7.2 rules 7 and 8 forbid
/// blocking the user-interface thread, so the shape of this contract is the only shape
/// that lets a caller obey them.
/// </para>
/// <para>
/// An outward capability (`14` §6.13, §8.2 Category A): declared in L3 so any layer may
/// require it, realized in L1 because walking a directory is the operating system's
/// business and no other layer is allowed to touch a file.
/// </para>
/// </remarks>
public interface IDiskUsageReporter
{
    /// <summary>
    /// The number of bytes stored under one area, measured now.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A total that could not be established is reported, never returned as zero.</b>
    /// That is the whole reason this returns a result rather than a number: a folder the
    /// process may not read produces the same <c>0</c> as an empty one, and a dashboard
    /// showing "0 bytes" tells the user they are storing nothing at all — which is a
    /// stronger and more wrong claim than saying the figure is unavailable. So an area that
    /// could not be enumerated fails with
    /// <see cref="ProblemCodes.DiskUsageUnreadable"/> and carries no value.
    /// </para>
    /// <para>
    /// The same reasoning one level down, which is the case that actually occurs: part of a
    /// tree is readable and part of it is refused. The bytes that were counted are real and
    /// worth showing, and the total is an undercount — so that answers with a value
    /// <em>and</em> <see cref="ProblemCodes.DiskUsagePartiallyMeasured"/>, and the caller
    /// shows both. A success carrying no problems is therefore a complete measurement and
    /// nothing else is.
    /// </para>
    /// <para>
    /// An area whose directory does not exist yet is not a failure: nothing has been stored
    /// there, zero is the true answer, and it is reported with
    /// <see cref="ProblemCodes.DiskUsageAreaMissing"/> so that this zero is never confused
    /// with the measured kind.
    /// </para>
    /// <para>
    /// Cancellation returns a cancelled result rather than throwing. A user who navigated
    /// away mid-measurement has not encountered a condition worth reporting to them.
    /// </para>
    /// </remarks>
    Task<OperationResult<long>> MeasureAsync(
        DiskArea area,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// The storage areas this application creates and can be asked to account for.
/// </summary>
/// <remarks>
/// Closed, and closed on purpose. These are the two the user is shown and the two they can
/// act on — uninstalling a Package and clearing the download cache. Adding a third means
/// deciding that the dashboard should account for it, which is a decision, not a
/// convenience. This is not a branch on any tool's identity (`14` §5.6): an area is a
/// location this application owns, and no declaration names one.
/// </remarks>
public enum DiskArea
{
    /// <summary>Everything under the packages root — one versioned installation per subtree.</summary>
    InstalledPackages,

    /// <summary>Everything under the artifact cache root: what was downloaded and kept.</summary>
    RetrievedArtifacts,
}
