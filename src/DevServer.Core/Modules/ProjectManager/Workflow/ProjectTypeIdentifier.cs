using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Core.Modules.ProjectManager.Workflow;

/// <summary>The three answers to "what kind of Project is this" (`04`, CR-26).</summary>
/// <remarks>
/// The kinds and their marks are shipped data (<see cref="IProjectTypeSource"/>), because Rule 3
/// keeps tool knowledge out of the Core. An answer is only ever a suggestion: the user sees it
/// before registering and may type another.
/// </remarks>
internal static class ProjectTypeIdentifier
{
    /// <summary>Names this module in a <see cref="Problem"/>, per `07`.</summary>
    private const string Component = "ProjectManager";

    /// <summary>A directory with the marks of a known kind.</summary>
    public static ProjectTypeIdentification Recognised(string fullPath, ProjectTypeMarks type) => new()
    {
        Location = fullPath,
        Type = type.Type,
        TypeName = type.Name,
        RequiresManualSelection = false,
    };

    /// <summary>A directory that exists and fits no known kind. The user chooses (`04`).</summary>
    public static ProjectTypeIdentification Unavailable(string fullPath, params Problem[] problems) => new()
    {
        Location = fullPath,

        // Null, never a stand-in value. A caller cannot then pass this straight into a
        // registration request: the absence has to be handled to get past the compiler,
        // which is the difference between a fallback the user is offered and one that is
        // silently skipped.
        Type = null,
        RequiresManualSelection = true,
        Problems = [Problem.Warning(ProblemCodes.ProjectTypeIdentificationUnavailable, Component, fullPath), .. problems],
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
