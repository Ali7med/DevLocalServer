using System.Windows;
using DevServer.Core.Abstractions;
using DevServer.Core.Configuration;
using Microsoft.Extensions.Logging;

namespace DevServer.App.Services;

/// <summary>
/// Applies the selected theme by replacing the active theme dictionary.
/// </summary>
/// <remarks>
/// Light and Dark declare identical keys, so the swap is safe at any moment and every
/// <c>DynamicResource</c> reference re-resolves against the new dictionary.
/// </remarks>
internal sealed class ThemeService : IThemeService
{
    private const string ThemePathMarker = "/Themes/";

    private readonly ILogger<ThemeService> _log;

    private readonly IWindowsPreferences _windows;
    private bool _followsWindows;

    public ThemeService(IWindowsPreferences windows, ILogger<ThemeService> log)
    {
        _windows = windows;
        _log = log;
    }

    public AppTheme Current { get; private set; } = AppTheme.Dark;

    public void Apply(AppTheme theme)
    {
        _followsWindows = theme == AppTheme.Windows;
        Show(_followsWindows ? _windows.Theme : theme);
    }

    public void FollowWindows()
    {
        // Windows says that something changed for a hundred reasons, and this is seldom one of them.
        if (_followsWindows && _windows.Theme is var theme && theme != Current)
        {
            Show(theme);
        }
    }

    private void Show(AppTheme theme)
    {
        var application = Application.Current;
        if (application is null)
        {
            // No application object: nothing to theme. Happens only outside a running app.
            return;
        }

        var dictionaries = application.Resources.MergedDictionaries;

        var existing = dictionaries.FirstOrDefault(
            d => d.Source?.OriginalString.Contains(ThemePathMarker, StringComparison.OrdinalIgnoreCase) == true);

        // Asked for at every change of any setting, and some change whenever a project is used. Everything on the
        // screen would look for its colours again.
        if (existing?.Source.OriginalString.EndsWith($"{ThemePathMarker}{theme}.xaml", StringComparison.OrdinalIgnoreCase) == true)
        {
            Current = theme;
            return;
        }

        var replacement = new ResourceDictionary
        {
            // With the name of the assembly, because a test of the screens is not started from this one.
            Source = new Uri($"/DevServer;component/Resources/Themes/{theme}.xaml", UriKind.Relative),
        };

        // Add before removing, so no frame is rendered with the theme keys absent.
        dictionaries.Add(replacement);

        if (existing is not null)
        {
            dictionaries.Remove(existing);
        }

        Current = theme;

        // The caption bar is drawn by the desktop window manager, not from these
        // dictionaries, so swapping them leaves it behind. Every window already open is
        // brought across here; a window opened afterwards asks for itself, because this
        // has no way to know about one that does not exist yet.
        foreach (Window window in application.Windows)
        {
            WindowTitleBar.Apply(window, theme);
        }

        _log.LogInformation("Theme set to {Theme}", theme);
    }
}
