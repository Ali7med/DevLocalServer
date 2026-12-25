using DevServer.App.Resources;
using DevServer.Core.Abstractions;

namespace DevServer.App.Presentation;

/// <summary>Says which server did not start or ended by itself, and why in its own words.</summary>
internal static class FailureText
{
    /// <remarks>
    /// What a server says is English in both languages. Marked on each side, as in <see cref="ProblemText"/>, or its
    /// brackets, numbers and full stop would change places inside an Arabic sentence.
    /// </remarks>
    /// <param name="hasRun">Whether it ran and then ended by itself. What it wrote last need not be the reason then, and is not called one.</param>
    public static string Describe(ServiceFailure failure, bool hasRun = false)
    {
        ArgumentNullException.ThrowIfNull(failure);

        return failure.Said is { Length: > 0 } said
            ? Strings.Format(hasRun ? nameof(Strings.Services_Ended) : nameof(Strings.Services_DidNotStart), ProblemText.LeftToRight(failure.Name), ProblemText.LeftToRight(said))
            : Strings.Format(hasRun ? nameof(Strings.Services_Ended_Silent) : nameof(Strings.Services_DidNotStart_Silent), ProblemText.LeftToRight(failure.Name));
    }
}
