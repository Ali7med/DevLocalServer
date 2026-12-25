using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DevServer.App.Services;

/// <summary>
/// Resolves a view model from the container and announces it as the active one.
/// </summary>
/// <remarks>
/// This is the one place outside the composition root that touches the container, and it
/// does so behind a contract whose input is a type the caller already declared. It is not
/// the service-locator pattern: no type uses it to fetch its own dependencies.
/// </remarks>
internal sealed class NavigationService : INavigationService
{
    private readonly IServiceProvider _services;
    private readonly ILogger<NavigationService> _log;

    /// <summary>The tabs that were opened, as they were left.</summary>
    private readonly Dictionary<Type, ObservableObject> _tabs = [];

    public NavigationService(IServiceProvider services, ILogger<NavigationService> log)
    {
        _services = services;
        _log = log;
    }

    public ObservableObject? Current { get; private set; }

    public event EventHandler<ObservableObject>? Navigated;

    public void NavigateTo(Type viewModelType)
    {
        ArgumentNullException.ThrowIfNull(viewModelType);

        // A missing registration is a defect in the composition root, not a runtime
        // condition, so this is allowed to throw rather than degrade quietly.
        if (!_tabs.TryGetValue(viewModelType, out var viewModel))
        {
            viewModel = (ObservableObject)_services.GetRequiredService(viewModelType);

            if (viewModel is ITabPage)
            {
                _tabs[viewModelType] = viewModel;
            }
        }

        Current = viewModel;
        _log.LogDebug("Navigated to {ViewModel}", viewModelType.Name);

        Navigated?.Invoke(this, viewModel);
    }

    public void Forget() => _tabs.Clear();
}
