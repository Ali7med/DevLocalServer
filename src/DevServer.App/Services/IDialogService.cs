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
    /// Asks a question whose buttons say what they do: blue for what brings something, and red only for what takes
    /// something away. It can have a second way to act, one that does more, and something to choose beside the answer.
    /// </summary>
    /// <remarks>
    /// Whatever is not an explicit yes (closing the dialog, or pressing escape) is a refusal and never a default: C23
    /// requires approval to be explicit.
    /// </remarks>
    DialogReply Choose(DialogContent question);

    /// <summary>The same with one way to say yes. True only for that one.</summary>
    bool Ask(DialogContent question) => Choose(question).Answer == DialogAnswer.Confirmed;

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

    /// <summary>Asks for a file that is there, or null when none was chosen.</summary>
    /// <param name="filter">Names and patterns, as Windows wants them: <c>Text|*.txt</c>.</param>
    string? PickFile(string title, string filter);

    /// <summary>
    /// Asks where to write a file, or null when that was not chosen. Windows asks before one that is there is replaced.
    /// </summary>
    string? PickNewFile(string title, string filter, string suggestedName, string extension);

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
