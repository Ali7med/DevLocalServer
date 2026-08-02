using DevServer.Core.Configuration;

namespace DevServer.App.Services;

/// <summary>Applies the selected theme to the running application.</summary>
public interface IThemeService
{
    AppTheme Current { get; }

    /// <summary>
    /// Swaps the active theme dictionary. Takes effect immediately: every themed value
    /// is referenced with <c>DynamicResource</c>.
    /// </summary>
    void Apply(AppTheme theme);
}
