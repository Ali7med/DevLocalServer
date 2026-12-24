using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.App.ViewModels;

/// <summary>
/// How a package operation is graded on screen.
/// </summary>
/// <remarks>
/// Three grades rather than two, because the reports this application produces draw a
/// distinction that "succeeded or failed" throws away. A removal that kept the user's data
/// directory succeeded at everything it was permitted to do and still left work on disk
/// (CR-14 rule 3); a repair can run every declared step and leave the finding exactly where
/// it was (`13` slice 2.13). Both are <see cref="Incomplete"/>. Showing either as a plain
/// success is the specific failure `07` exists to prevent: the user stops investigating.
/// </remarks>
public enum PackageOperationGrade
{
    /// <summary>The operation did all of what it set out to do, and nothing is outstanding.</summary>
    Completed = 0,

    /// <summary>
    /// The operation ran and something is left outstanding, kept back, or unverified.
    /// </summary>
    /// <remarks>
    /// Not a failure. Rule 13 requires a partial outcome to be reported as partial, and this
    /// is the grade that carries it — including the two cases where the underlying
    /// <see cref="OperationResult"/> says success and the report says the work is not
    /// finished.
    /// </remarks>
    Incomplete = 1,

    /// <summary>
    /// Nothing was done, and nothing on the machine was changed.
    /// </summary>
    /// <remarks>
    /// <b>Deliberately not called "failed".</b> The refusal every user of this build meets
    /// — an artifact with no published digest — is the trust chain working exactly as
    /// `14` §12.5 requires, and a screen that painted it as a fault would teach the user
    /// that this application is broken rather than that the content is unpublished. The
    /// wording and the styling both follow from that: an explanation, in the neutral voice
    /// the rest of the screen uses.
    /// </remarks>
    Refused = 2,
}

/// <summary>
/// What one package operation came to, in the words the user is shown.
/// </summary>
/// <remarks>
/// <para>
/// The presentation half of Rule 13 and of the four report types. Each of those reports
/// carries something beyond "did it work" — <see cref="RemovalReport.Retained"/> and
/// <see cref="RemovalReport.IsComplete"/>, <see cref="RepairReport.StillMissing"/> and
/// <see cref="RepairReport.IsVerified"/>, <see cref="UpdateReport.CarriedForward"/>,
/// <see cref="UpdateReport.Dropped"/> and <see cref="UpdateReport.PreviousVersionRetained"/>,
/// <see cref="InstallReport.FromCache"/> — and every one of them exists because a user needs
/// to be told something specific. A screen that showed only success or failure would throw
/// all of it away, which is why the mapping lives in a type of its own with a test per
/// distinction rather than inside a command body.
/// </para>
/// <para>
/// A presentation type rather than the reports bound directly (14-SOLUTION_ARCHITECTURE.md
/// §7.2 rule 6), and immutable: an operation produces exactly one of these and the screen
/// replaces the previous one wholesale, so nothing here ever has to announce that it
/// changed.
/// </para>
/// <para>
/// <b>Nothing here is a path or an exception.</b> Conditions are rendered through
/// <see cref="ProblemText"/>, which resolves the stable code and never touches
/// <see cref="Problem.Detail"/>. Retained paths are reported by <em>reason</em> rather than
/// by name, because a retained path is absolute and `11` forbids surfacing machine
/// internals; the paths a repair reports as still missing are relative to the versioned root
/// by contract, and those are named.
/// </para>
/// </remarks>
public sealed class PackageOperationOutcome
{
    private PackageOperationOutcome(
        PackageOperationGrade grade,
        string headline,
        IReadOnlyList<string> details)
    {
        Grade = grade;
        Headline = headline;
        Details = details;
    }

    /// <summary>How the operation is graded.</summary>
    public PackageOperationGrade Grade { get; }

    /// <summary>One sentence saying what happened, already localized.</summary>
    public string Headline { get; }

    /// <summary>
    /// The specifics, one sentence each, already localized. Empty when there are none.
    /// </summary>
    /// <remarks>
    /// Sentences rather than a single joined paragraph, so the view can list them and the
    /// user can read the one that concerns them. Every distinction the reports draw arrives
    /// here; the headline says whether to worry, these say what about.
    /// </remarks>
    public IReadOnlyList<string> Details { get; }

    /// <summary>Whether anything beyond the headline is worth reading.</summary>
    public bool HasDetails => Details.Count > 0;

    /// <summary>True when the operation finished with nothing outstanding.</summary>
    public bool IsCompleted => Grade == PackageOperationGrade.Completed;

    /// <summary>True when the operation ran and something is outstanding or unverified.</summary>
    public bool IsIncomplete => Grade == PackageOperationGrade.Incomplete;

    /// <summary>True when nothing was done and nothing was changed.</summary>
    public bool IsRefused => Grade == PackageOperationGrade.Refused;

    /// <summary>
    /// What an installation came to.
    /// </summary>
    /// <remarks>
    /// <see cref="InstallReport.FromCache"/> is reported because it explains an installation
    /// that finished suspiciously fast, and because a cache that is never hit is a cache
    /// that is not working. It is stated as a fact about where the file came from and never
    /// as a weaker guarantee: both paths verify (`14` §12.6).
    /// </remarks>
    /// <param name="projects">The Projects of a version that this one replaced.</param>
    public static PackageOperationOutcome Installed(InstallReport report, ProjectsMoved? projects = null)
    {
        ArgumentNullException.ThrowIfNull(report);

        if (!report.Result.IsSuccess)
        {
            return Stopped("Packages_Outcome_Install_Refused", report.Result);
        }

        var details = new List<string>();

        if (report.FromCache)
        {
            details.Add(Strings.Packages_Outcome_FromCache);
        }

        details.InsertRange(0, Describe(projects, string.Empty, report.Version));

        return new PackageOperationOutcome(
            projects is { Problems.Count: > 0 } ? PackageOperationGrade.Incomplete : PackageOperationGrade.Completed,
            Strings.Format("Packages_Outcome_Installed", report.Version),
            details);
    }

    /// <summary>
    /// What an update came to, including what it did to the user's settings.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CR-25 is the whole reason this is not two lines. A key the new version no longer
    /// declares cannot be carried, and writing it anyway would be worse than dropping it —
    /// the new version's templates substitute only what it declares, so an orphan value
    /// would sit in the file doing nothing while the setting appeared to be preserved. So
    /// both lists are named, and a value that was silently lost is impossible.
    /// </para>
    /// <para>
    /// <see cref="UpdateReport.PreviousVersionRetained"/> is stated every time, including
    /// when the update worked perfectly. It is the property that makes an update safe to
    /// attempt at all (`17` §4.4) — the old version is still there, with its own
    /// configuration — and a report that left it to be inferred would have the user assume
    /// the version they were running had gone.
    /// </para>
    /// </remarks>
    /// <param name="projects">What became of the Projects that used the old version (CR-75).</param>
    /// <param name="replaced">Whether the old version is gone, as with a Package that keeps one.</param>
    public static PackageOperationOutcome Updated(UpdateReport report, ProjectsMoved? projects = null, bool replaced = false)
    {
        ArgumentNullException.ThrowIfNull(report);

        if (!report.Result.IsSuccess)
        {
            return Stopped("Packages_Outcome_Update_Refused", report.Result);
        }

        var details = new List<string>(Describe(projects, report.FromVersion, report.ToVersion));

        if (!replaced)
        {
            // Said every time, because it stops a user believing they have lost the version they
            // were working with.
            details.Add(Strings.Format("Packages_Outcome_PreviousVersionRetained", report.PreviousVersionRetained));
        }

        if (report.CarriedForward.Count > 0)
        {
            details.Add(Strings.Format("Packages_Outcome_CarriedForward", Join(report.CarriedForward)));
        }

        if (report.Dropped.Count > 0)
        {
            details.Add(Strings.Format("Packages_Outcome_Dropped", Join(report.Dropped)));
        }

        if (report.PreviousConfigurationUnreadable)
        {
            details.Add(Strings.Packages_Outcome_PreviousConfigurationUnreadable);
        }

        if (report.FromCache)
        {
            details.Add(Strings.Packages_Outcome_FromCache);
        }

        // Graded on whether the settings survived, not only on whether the files arrived.
        // An update that dropped a value the user set, or that could not read what they had,
        // did part of what they asked for; saying "updated" and nothing else would be the
        // silent loss CR-25 exists to prevent.
        var lostSomething = report.Dropped.Count > 0 || report.PreviousConfigurationUnreadable || projects is { Problems.Count: > 0 };

        return new PackageOperationOutcome(
            lostSomething ? PackageOperationGrade.Incomplete : PackageOperationGrade.Completed,
            Strings.Format(replaced ? "Packages_Outcome_Updated_Replaced" : "Packages_Outcome_Updated", report.FromVersion, report.ToVersion),
            details);
    }

    /// <summary>
    /// What a removal came to, and what it kept.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="RemovalReport.IsComplete"/> is the grade, not
    /// <see cref="OperationResult.IsSuccess"/>. CR-14 rule 3 requires a removal that
    /// retained something to be reported as incomplete, and the two properties part company
    /// exactly there: retention is a <em>decision</em> rather than a failure — the operation
    /// succeeded at everything it was permitted to do — so the result stays successful and
    /// this says what that came to.
    /// </para>
    /// <para>
    /// Retained paths are reported by reason and counted, never named. A retained path is
    /// absolute (it is the data directory, or something outside the versioned root), and
    /// `11` forbids putting one in front of a user. The reason is what they act on anyway:
    /// "your data was kept" and "the record named somewhere outside its own folder, so it
    /// was left alone" send them to two entirely different places.
    /// </para>
    /// </remarks>
    public static PackageOperationOutcome Removed(RemovalReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        if (!report.Result.IsSuccess)
        {
            return Stopped("Packages_Outcome_Remove_Refused", report.Result);
        }

        var details = new List<string>();

        foreach (var group in report.Retained
            .GroupBy(retained => retained.Reason)
            .OrderBy(group => group.Key))
        {
            details.Add(Strings.Format(
                "Packages_Retained_" + group.Key,
                group.Count()));
        }

        foreach (var dependant in report.Dependants)
        {
            // Named because CR-14 rule 5 says a removal names what it breaks. The identifier
            // is what the approval named too, so the user meets one vocabulary rather than
            // two for the same Package.
            details.Add(Strings.Format("Packages_Outcome_Dependant", dependant.Value));
        }

        return report.IsComplete
            ? new PackageOperationOutcome(
                PackageOperationGrade.Completed,
                Strings.Format("Packages_Outcome_Removed", report.Version),
                details)
            : new PackageOperationOutcome(
                PackageOperationGrade.Incomplete,
                Strings.Format("Packages_Outcome_Removed_Retained", report.Version),
                details);
    }

    /// <summary>
    /// What a repair came to, and whether it worked.
    /// </summary>
    /// <remarks>
    /// <see cref="RepairReport.IsVerified"/> is the grade. `13` slice 2.13 requires repair
    /// to be verified afterwards precisely so that this distinction can be made, and a
    /// repair reported as success without it is the failure mode `07` exists to prevent:
    /// the user is told the problem is fixed, stops investigating, and meets it again later
    /// with one fewer reason to suspect this application. The paths are named because the
    /// contract states they are relative to the versioned root and never absolute.
    /// </remarks>
    /// <param name="report">What the repair came to.</param>
    /// <param name="restarted">The server after its restart, or null when it was not running.</param>
    public static PackageOperationOutcome Repaired(RepairReport report, ServiceReport? restarted = null)
    {
        ArgumentNullException.ThrowIfNull(report);

        if (!report.Result.IsSuccess)
        {
            return Stopped("Packages_Outcome_Repair_Refused", report.Result);
        }

        IReadOnlyList<string> down = restarted is { IsRunning: false }
            ? [Strings.Packages_Outcome_Repaired_NotRestarted, .. Describe(restarted.Problems)]
            : [];

        if (report.IsVerified)
        {
            return new PackageOperationOutcome(
                down.Count > 0 ? PackageOperationGrade.Incomplete : PackageOperationGrade.Completed,
                Strings.Format("Packages_Outcome_Repaired", report.Version),
                down);
        }

        return new PackageOperationOutcome(
            PackageOperationGrade.Incomplete,
            Strings.Format("Packages_Outcome_Repaired_Unverified", report.Version),
            [Strings.Format("Packages_Outcome_StillMissing", Join(report.StillMissing)), .. down]);
    }

    /// <summary>What applying settings came to (CR-59).</summary>
    /// <param name="restarted">The server after its restart, or null when it was not running.</param>
    /// <param name="stillUsing">Installations that still use the address this one had.</param>
    public static PackageOperationOutcome Configured(ServiceReport? restarted, IReadOnlyList<string> stillUsing)
    {
        ArgumentNullException.ThrowIfNull(stillUsing);

        IReadOnlyList<string> notes = stillUsing.Count > 0
            ? [Strings.Format("Packages_Outcome_Settings_StillUsing", Join(stillUsing))]
            : [];

        return restarted switch
        {
            null => new(PackageOperationGrade.Completed, Strings.Packages_Outcome_Settings_Saved, notes),
            { IsRunning: true } => new(PackageOperationGrade.Completed, Strings.Packages_Outcome_Settings_Restarted, notes),
            _ => new(
                PackageOperationGrade.Incomplete,
                Strings.Packages_Outcome_Settings_NotRestarted,
                [.. Describe(restarted.Problems), .. notes]),
        };
    }

    /// <summary>
    /// What discovery found already on the machine, without installing anything.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CR-17. Read-only by construction, so the grade is not about whether the machine
    /// changed — it never does. "Found" and "not found" are both complete answers; the
    /// grade turns to <see cref="PackageOperationGrade.Incomplete"/> only when something
    /// about confirming a candidate is outstanding (no declared probe, or a probe that
    /// failed to run), which is the one part of the answer discovery could not finish.
    /// </para>
    /// <para>
    /// Reported by version, never by path — the same restraint <see cref="Removed"/>
    /// already applies to a retained path, and for the same reason: a located candidate's
    /// path is absolute, and this is a formatted sentence, not the isolated run
    /// <c>InstallPath</c> is shown through.
    /// </para>
    /// </remarks>
    public static PackageOperationOutcome Discovered(DiscoveryOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        var details = new List<string>();

        foreach (var found in outcome.Found)
        {
            details.Add(found.Version is { } version
                ? Strings.Format("Packages_Outcome_Discovered_Found", version)
                : Strings.Get("Packages_Outcome_Discovered_FoundVersionUnknown"));
        }

        details.AddRange(Describe(outcome.Problems));

        return new PackageOperationOutcome(
            outcome.Problems.Count > 0 ? PackageOperationGrade.Incomplete : PackageOperationGrade.Completed,
            outcome.Found.Count > 0
                ? Strings.Format("Packages_Outcome_Discovered", outcome.Found.Count)
                : Strings.Get("Packages_Outcome_Discovered_NotFound"),
            details);
    }

    /// <summary>
    /// An operation that was stopped before it began, with the conditions that stopped it.
    /// </summary>
    /// <remarks>
    /// Used where planning refused — the request could not be composed at all, so nothing
    /// was approved, nothing was retrieved and nothing on the machine was touched. That is
    /// the whole point of the operation-planning codes (`14` §5.6): they say the operation
    /// never started, which is a materially different thing to tell a user than that it
    /// failed part-way.
    /// </remarks>
    public static PackageOperationOutcome Refused(string headlineKey, IReadOnlyList<Problem> problems)
    {
        ArgumentNullException.ThrowIfNull(problems);

        return new PackageOperationOutcome(
            PackageOperationGrade.Refused,
            Strings.Get(headlineKey),
            Describe(problems));
    }

    /// <summary>
    /// An operation this screen refused itself, with a reason it has already worded.
    /// </summary>
    /// <remarks>
    /// The case where nothing below the presentation boundary was asked, so there is no
    /// <see cref="Problem"/> to render: an update the module already reported has no
    /// verifiable version to move to, for instance. The reason is passed in already
    /// localized rather than as a code, because it is a value this screen resolved and
    /// re-resolving it here would be a second wording for one answer.
    /// </remarks>
    public static PackageOperationOutcome RefusedBecause(string headlineKey, string reason) =>
        new(PackageOperationGrade.Refused, Strings.Get(headlineKey), [reason]);

    /// <summary>
    /// Grades and describes a result that did not succeed.
    /// </summary>
    /// <remarks>
    /// The distinction that matters here is <see cref="OperationResult.IsPartial"/>. A
    /// refusal left the machine as it was; a partial outcome did not, and Rule 13 requires
    /// the user to be told which steps ran and which did not rather than left to find out.
    /// A cancelled result never arrives — the screen treats cancellation as no outcome at
    /// all, because the user already knows they stopped it.
    /// </remarks>
    private static PackageOperationOutcome Stopped(string refusedHeadlineKey, OperationResult result)
    {
        var details = Describe(result.Problems);

        if (!result.IsPartial)
        {
            return new PackageOperationOutcome(
                PackageOperationGrade.Refused,
                Strings.Get(refusedHeadlineKey),
                details);
        }

        var partial = new List<string>();

        if (result.CompletedSteps.Count > 0)
        {
            partial.Add(Strings.Format("Packages_Outcome_StepsCompleted", Join(result.CompletedSteps)));
        }

        if (result.IncompleteSteps.Count > 0)
        {
            partial.Add(Strings.Format("Packages_Outcome_StepsIncomplete", Join(result.IncompleteSteps)));
        }

        partial.AddRange(details);

        return new PackageOperationOutcome(
            PackageOperationGrade.Incomplete,
            Strings.Get("Packages_Outcome_Partial"),
            partial);
    }

    /// <summary>Renders reported conditions as distinct sentences, one per code.</summary>
    /// <remarks>
    /// Deduplicated by code for the reason the package list deduplicates: one condition met
    /// repeatedly is one thing to tell the user, and a panel repeating it reads as several
    /// separate failures.
    /// </remarks>
    private static IEnumerable<string> Describe(ProjectsMoved? projects, string from, string to)
    {
        if (projects is { Moved.Count: > 0 })
        {
            yield return Strings.Format("Packages_Outcome_Projects_Moved", Join(projects.Moved));
        }

        if (projects is { IsDefault: true })
        {
            yield return Strings.Packages_Outcome_Default_Moved;
        }

        if (projects is { Staying.Count: > 0 })
        {
            yield return Strings.Format(
                projects.Problems.Count == 0 ? "Packages_Outcome_Projects_Line" : "Packages_Outcome_Projects_Failed",
                from, to, Join(projects.Staying));

            foreach (var reason in Describe(projects.Problems))
            {
                yield return reason;
            }
        }
    }

    private static IReadOnlyList<string> Describe(IReadOnlyList<Problem> problems)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var described = new List<string>(problems.Count);

        foreach (var problem in problems)
        {
            if (seen.Add(problem.Code))
            {
                described.Add(ProblemText.Describe(problem));
            }
        }

        return described;
    }

    /// <summary>
    /// Joins machine-readable values into one readable run.
    /// </summary>
    /// <remarks>
    /// A plain comma and space rather than a localized list separator: every value joined
    /// here is a configuration key, a step label or a relative path, all of which stay
    /// culture-invariant (§7.2 rule 12). The view renders the result with the style that
    /// pins direction left to right.
    /// </remarks>
    private static string Join(IEnumerable<string> values) => string.Join(", ", values);
}
