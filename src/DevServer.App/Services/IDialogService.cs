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

    /// <summary>
    /// Asks the user to confirm an action, returning true only on an explicit yes.
    /// </summary>
    /// <remarks>
    /// Every path that is not an explicit yes — dismissing the dialog, closing it, or
    /// pressing escape — returns false. C23 requires approval to be explicit, so silence
    /// is a refusal and never a default.
    /// </remarks>
    bool Confirm(string title, string message);
}
