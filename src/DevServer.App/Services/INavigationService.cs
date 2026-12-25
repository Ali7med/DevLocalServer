using CommunityToolkit.Mvvm.ComponentModel;

namespace DevServer.App.Services;

/// <summary>
/// Switches the shell's active view model.
/// </summary>
/// <remarks>
/// <para>
/// The service raises <see cref="Navigated"/> rather than holding the shell view model,
/// so there is no cycle between the two: the shell depends on the service, and the
/// service depends on nothing but the container
/// (14-SOLUTION_ARCHITECTURE.md §9.4 rule 5).
/// </para>
/// <para>
/// View models are never given a window. Which view renders a view model is decided
/// declaratively by the shell, which is what keeps window structure an implementation
/// decision as 08-APPLICATION_WORKFLOW.md intends.
/// </para>
/// </remarks>
public interface INavigationService
{
    ObservableObject? Current { get; }

    event EventHandler<ObservableObject>? Navigated;

    /// <summary>Opens a page. One that is a tab is opened as it was left (<see cref="ITabPage"/>).</summary>
    void NavigateTo(Type viewModelType);

    /// <summary>Lets go of the tabs that were left, because the language they were made in is another one now.</summary>
    void Forget()
    {
    }
}
