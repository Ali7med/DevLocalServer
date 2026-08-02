using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Services;

namespace DevServer.Tests.Support;

/// <summary>
/// Navigation as a screen sees it: a record of where it asked to go.
/// </summary>
/// <remarks>
/// <para>
/// The real service resolves the destination from the container and announces it, which a
/// ViewModel test has neither the container nor the shell for. What a screen is answerable
/// for is narrower and is exactly what this records — that it asked for a destination, and
/// which one.
/// </para>
/// <para>
/// It resolves nothing, so <see cref="Current"/> stays null and <see cref="Navigated"/> is
/// never raised. A double that invented a view model to announce would be announcing an
/// instance no composition root built, and the first test to assert on it would be asserting
/// about this file rather than about the application.
/// </para>
/// </remarks>
internal sealed class FakeNavigationService : INavigationService
{
    private readonly List<Type> _destinations = [];

    /// <summary>Every destination that was navigated to, in order.</summary>
    public IReadOnlyList<Type> Destinations => _destinations;

    /// <inheritdoc />
    public ObservableObject? Current => null;

    /// <inheritdoc />
    public event EventHandler<ObservableObject>? Navigated;

    /// <inheritdoc />
    public void NavigateTo(Type viewModelType)
    {
        ArgumentNullException.ThrowIfNull(viewModelType);

        _destinations.Add(viewModelType);

        // Declared by the contract and never raised here, for the reason above. Referenced
        // so the compiler does not report an event nothing uses — the alternative is
        // suppressing the warning, which hides the next event that genuinely goes unraised.
        _ = Navigated;
    }
}
