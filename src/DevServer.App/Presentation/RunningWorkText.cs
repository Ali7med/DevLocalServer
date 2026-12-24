using DevServer.App.Resources;
using DevServer.Core.Abstractions;

namespace DevServer.App.Presentation;

/// <summary>Says what DevServer is doing now.</summary>
internal static class RunningWorkText
{
    /// <summary>One of them, such as "Restoring the database shop".</summary>
    public static string Describe(RunningWorkItem work) => Strings.Format("Running_" + work.Kind, work.Name);

    /// <summary>All of them, one on each line.</summary>
    public static string List(IEnumerable<RunningWorkItem> running) => string.Join(Environment.NewLine, running.Select(Describe));

    /// <summary>What the user has to know before deciding.</summary>
    public static string Question(IReadOnlyList<RunningWorkItem> running) => Strings.Format(
        running.All(work => work.CanStop) ? nameof(Strings.Leaving_Question) : nameof(Strings.Leaving_Question_CannotStop),
        List(running));

    /// <summary>What the window says until it closes.</summary>
    public static string Waiting(IReadOnlyList<RunningWorkItem> running, bool stopping) => Strings.Format(
        running.Count == 0 ? nameof(Strings.Leaving_Closing)
            : !stopping ? nameof(Strings.Leaving_Waiting)
            : running.Any(work => work.CanStop) ? nameof(Strings.Leaving_Stopping)
            : nameof(Strings.Leaving_Waiting_CannotStop),
        string.Join(Strings.Leaving_And, running.Select(Describe)));
}
