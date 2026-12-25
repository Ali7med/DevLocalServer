using DevServer.Core.Configuration;

namespace DevServer.App.Services;

/// <summary>Applies the selected theme to the running application.</summary>
public interface IThemeService
{
    /// <summary>What is shown: light or dark, also when the choice was to follow Windows.</summary>
    AppTheme Current { get; }

    /// <summary>
    /// Swaps the active theme dictionary. Takes effect immediately: every themed value
    /// is referenced with <c>DynamicResource</c>.
    /// </summary>
    void Apply(AppTheme theme);

    /// <summary>
    /// Looks at Windows again, because something was changed there. Does nothing unless the choice was to follow it.
    /// </summary>
    void FollowWindows();
}
