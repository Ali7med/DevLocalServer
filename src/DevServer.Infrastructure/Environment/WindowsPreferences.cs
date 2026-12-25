using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using DevServer.Core.Abstractions;
using DevServer.Core.Configuration;
using Microsoft.Win32;

namespace DevServer.Infrastructure.Discovery;

/// <summary>Asks Windows itself, each time: the user can change both while DevServer is open.</summary>
internal sealed class WindowsPreferences : IWindowsPreferences
{
    private const string ThemeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    // The language of its windows, and not the one dates are written in: that one is a place and not a language.
    public AppLanguage Language => LanguageOf(GetUserDefaultUILanguage());

    public AppTheme Theme
    {
        get
        {
            try
            {
                return ThemeOf(Registry.GetValue(ThemeKey, "AppsUseLightTheme", null));
            }
            catch (Exception ex) when (ex is IOException or SecurityException or UnauthorizedAccessException)
            {
                return AppTheme.Dark;
            }
        }
    }

    /// <summary>The lower ten bits name the language, and the others the country.</summary>
    internal static AppLanguage LanguageOf(ushort identifier) =>
        (identifier & 0x3FF) == 0x01 ? AppLanguage.Arabic : AppLanguage.English;

    /// <summary>Windows is light until somebody has chosen something else, and writes nothing down before that.</summary>
    internal static AppTheme ThemeOf(object? appsUseLightTheme) => appsUseLightTheme is 0 ? AppTheme.Dark : AppTheme.Light;

    [DllImport("kernel32.dll")]
    private static extern ushort GetUserDefaultUILanguage();
}
