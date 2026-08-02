using DevServer.Core.Results;

namespace DevServer.Core.Modules.ProjectManager.Workflow;

/// <summary>
/// Answers "what kind of Project is this" — and refuses, because nothing defines the answer.
/// </summary>
/// <remarks>
/// <para>
/// `04` requires the application to "identify supported project types using their standard
/// project structure whenever possible", and to let the user select the type manually when
/// identification cannot be completed. The second half is built and works. The first half
/// <b>cannot be built from any document in this repository</b>: nothing names a file, a
/// directory or a manifest that identifies any type, and nothing defines the set of types
/// either — `04` gives four examples in prose and stops.
/// </para>
/// <para>
/// <b>Why this is refused rather than guessed.</b> Choosing markers here means choosing what
/// counts as proof, and every plausible choice is wrong for some real repository: an
/// application whose front end brings a second toolchain's manifest, a repository holding
/// two projects, a directory of static files that is also something else's output. The
/// result would be a type nobody chose, recorded as if somebody had, with nothing on any
/// screen to show that a decision was made. That is precisely the defect `13` §5.3 rule 4
/// names — an assumption that was never argued, so nobody noticed it was a decision.
/// </para>
/// <para>
/// <b>And it would put the answer in the wrong layer.</b> Markers are tool knowledge, and
/// <c>DevServer.Core</c> is forbidden to hold any (Rule 3, and
/// <c>ArchitectureTests.Core_names_no_specific_development_tool</c> fails the build over
/// it). When identification is defined, it belongs beside the declarations in the Package
/// Definition layer, which is already the one place a technology's shape may live
/// (`14` §2.2, §5.6) — so that adding a type stays a data addition. What is missing is the
/// data and the decision, not the home for either.
/// </para>
/// <para>
/// <b>What it still does.</b> It resolves and examines the location, so that "that folder is
/// not there" is reported as itself rather than folded into the refusal. The distinction is
/// the whole value of the operation today: manual selection is the answer to "we could not
/// work it out" and is no answer at all to "there is nothing at that path".
/// </para>
/// </remarks>
internal static class ProjectTypeIdentifier
{
    /// <summary>Names this module in a <see cref="Problem"/>, per `07`.</summary>
    private const string Component = "ProjectManager";

    /// <summary>
    /// The identification of a directory that exists: none, and manual selection next.
    /// </summary>
    /// <remarks>
    /// <see cref="ProjectTypeIdentification.RequiresManualSelection"/> is true, which is
    /// `04`'s own sentence: identification could not be completed automatically, so the user
    /// shall be allowed to select the type. The problem carried alongside it says <em>why</em>
    /// in a stable code, so the presentation layer can say "this application cannot yet
    /// recognize project types" rather than "identification failed" — the second reads as a
    /// fault the user might fix by trying again.
    /// </remarks>
    public static ProjectTypeIdentification Unavailable(string fullPath) => new()
    {
        Location = fullPath,

        // Null, never a stand-in value. A caller cannot then pass this straight into a
        // registration request: the absence has to be handled to get past the compiler,
        // which is the difference between a fallback the user is offered and one that is
        // silently skipped.
        Type = null,
        RequiresManualSelection = true,
        Problems = [Problem.Warning(ProblemCodes.ProjectTypeIdentificationUnavailable, Component, fullPath)],
    };

    /// <summary>The identification of a location that could not be examined.</summary>
    /// <remarks>
    /// <see cref="ProjectTypeIdentification.RequiresManualSelection"/> is false here, and
    /// the difference matters: choosing a type by hand does not conjure a directory. A
    /// caller that offered the manual list anyway would let the user answer a question that
    /// was never the problem, and register a Project pointing at nothing.
    /// </remarks>
    public static ProjectTypeIdentification Unexaminable(string location, Problem problem) => new()
    {
        Location = location,
        Type = null,
        RequiresManualSelection = false,
        Problems = [problem],
    };
}
