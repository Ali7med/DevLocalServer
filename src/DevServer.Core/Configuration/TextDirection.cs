namespace DevServer.Core.Configuration;

/// <summary>
/// The direction text and layout run in for a language.
/// </summary>
/// <remarks>
/// This exists so that the presentation contract for localization can report direction
/// without naming a user-interface type. WPF has its own <c>FlowDirection</c>, and
/// returning it from a contract a ViewModel consumes would hand a framework type across
/// the L5 boundary — the violation 14-SOLUTION_ARCHITECTURE.md §5.3 and C48 forbid, and
/// the one the layer conformance checks caught. The view maps this to the framework value
/// at the point where a framework already exists.
/// </remarks>
public enum TextDirection
{
    /// <summary>Left to right — English and most Latin-script languages.</summary>
    LeftToRight = 0,

    /// <summary>Right to left — Arabic.</summary>
    RightToLeft = 1,
}
