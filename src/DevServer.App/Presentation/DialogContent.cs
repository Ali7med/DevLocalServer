namespace DevServer.App.Presentation;

/// <summary>
/// What a dialog says and what its answers are called.
/// </summary>
/// <remarks>
/// <para>
/// Already localized and already free of internals when it reaches here: paths, command
/// lines and exception text belong in the log (`11`). This carries strings and nothing
/// else — no window, no brush, no button — so the thing that decides what to ask stays
/// separable from the thing that draws the asking.
/// </para>
/// <para>
/// A null <see cref="DeclineLabel"/> is the difference between a report and a question. A
/// report has one way out and every way out means the same thing; a question has two, and
/// the dialog refuses to treat closing it as the answer that acts.
/// </para>
/// </remarks>
/// <param name="Title">The heading, in a few words.</param>
/// <param name="Message">The sentence or two under it.</param>
/// <param name="ConfirmLabel">The word on the button that acts.</param>
/// <param name="DeclineLabel">The word on the button that does not, or null for a report.</param>
/// <param name="IsDestructive">
/// Whether the confirming button removes something the user has. Decides whether it is
/// drawn as the primary action or as the destructive one — outlined and in the danger
/// colour, so it is legible as destructive without being the loudest thing on screen.
/// </param>
/// <param name="AlternativeLabel">The word on a second button that acts in another way, or null for none.</param>
/// <param name="FurtherLabel">
/// The word on a third button that does what the confirming one does and more, or null for none. It is
/// the destructive one then.
/// </param>
/// <param name="OptionLabel">What the user can choose beside the answer, or null for nothing. It begins not chosen.</param>
public sealed record DialogContent(
    string Title,
    string Message,
    string ConfirmLabel,
    string? DeclineLabel,
    bool IsDestructive,
    string? AlternativeLabel = null,
    string? FurtherLabel = null,
    string? OptionLabel = null)
{
    /// <summary>
    /// What is behind "Show details": the technical side of what the message says, for whoever wants to read it. Never
    /// something the answer depends on. Empty for nothing.
    /// </summary>
    public string Details { get; init; } = string.Empty;

    public bool HasDetails => Details.Length > 0;
}

/// <summary>The answer, and whether what stood beside it was chosen with one that says yes.</summary>
public sealed record DialogReply(DialogAnswer Answer, bool IsOptionChosen = false);

/// <summary>What the user answered.</summary>
public enum DialogAnswer
{
    /// <summary>The dialog was closed, by the user or because DevServer closes. Nothing changes.</summary>
    None,

    /// <summary>The user chose the answer that changes nothing.</summary>
    Declined,

    Confirmed,

    Alternative,

    /// <summary>What the confirming answer does, and more.</summary>
    Further,
}
