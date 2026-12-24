using DevServer.App.Presentation;

namespace DevServer.App.Services;

/// <summary>
/// Shows messages to the user.
/// </summary>
/// <remarks>
/// <para>
/// Exists so that view models never reference a window or a message box
/// (14-SOLUTION_ARCHITECTURE.md §7.1). That matters beyond tidiness: a confirmation
/// called directly from a view model makes the confirmed action the one action that
/// cannot be verified without a UI — and from Phase 5 those are the destructive ones,
/// which 07-DIAGNOSTICS_AND_REPAIR.md requires the user to approve explicitly.
/// </para>
/// <para>
/// Messages passed here are already localized and already free of internals: paths,
/// command lines and exception text belong in the log
/// (11-NON_FUNCTIONAL_REQUIREMENTS.md).
/// </para>
/// </remarks>
public interface IDialogService
{
    void ShowError(string title, string message);

    /// <summary>Tells the user something that did not go wrong.</summary>
    void ShowMessage(string title, string message);

    /// <summary>
    /// Asks the user to confirm an action, returning true only on an explicit yes.
    /// </summary>
    /// <remarks>
    /// Every path that is not an explicit yes — dismissing the dialog, closing it, or
    /// pressing escape — returns false. C23 requires approval to be explicit, so silence
    /// is a refusal and never a default.
    /// </remarks>
    bool Confirm(string title, string message);

    /// <summary>Asks a question that has up to three answers, each in its own words.</summary>
    /// <param name="alternativeLabel">The second way to act, or null when there is only one.</param>
    /// <param name="declineLabel">The answer that changes nothing.</param>
    DialogAnswer Choose(string title, string message, string confirmLabel, string? alternativeLabel, string declineLabel);

    /// <summary>
    /// Asks one question with two ways to say yes. The further one does more than the other, and is drawn
    /// as the one that takes something away.
    /// </summary>
    /// <remarks>As with <see cref="Confirm"/>, silence is a refusal.</remarks>
    DialogAnswer Choose(string title, string message, string confirmLabel, string furtherLabel);

    /// <summary>The same, with buttons that say what each of them does.</summary>
    bool Confirm(string title, string message, string accept, string decline) => Confirm(title, message);

    /// <summary>
    /// Asks the user to choose a folder, returning its path or <see langword="null"/> if
    /// they closed the dialog without choosing one.
    /// </summary>
    /// <remarks>
    /// The one piece of external input `04` requires and nothing in this application reads
    /// on its own — a Project's location. Presentation-only: the chosen path is validated by
    /// the Project Manager's own inspector, never by this service.
    /// </remarks>
    string? PickFolder(string title, string? initialDirectory = null);

    /// <summary>Opens a web page in the user's own browser.</summary>
    void OpenPage(Uri page);

    /// <summary>Shows a folder in File Explorer. False when there is no such folder.</summary>
    bool OpenFolder(string path);

    bool FolderExists(string path);

    /// <summary>Opens a settings file in a text editor. False when there is no such file.</summary>
    bool OpenTextFile(string path);

    /// <summary>Puts text on the clipboard. False when another program is holding it.</summary>
    bool Copy(string text);
}
