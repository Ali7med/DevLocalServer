using System.Globalization;
using DevServer.App.Resources;
using DevServer.Core.Configuration;
using Microsoft.Extensions.Logging;

namespace DevServer.App.Services;

/// <summary>
/// Applies the selected language to the running application.
/// </summary>
/// <remarks>
/// <para>
/// Arabic is applied as <c>ar-IQ</c> rather than a neutral <c>ar</c> or <c>ar-SA</c>:
/// <c>ar-SA</c> defaults to the Umm al-Qura calendar, which would render every date in a
/// completely different calendar system. A tool for managing local development
/// environments runs on Gregorian dates, so the culture is chosen to match.
/// </para>
/// <para>
/// Only the <em>display</em> culture is set here. Everything written to disk — settings,
/// the operational store, logs — is written with the invariant culture, so a file saved
/// in Arabic parses correctly in English and vice versa.
/// </para>
/// </remarks>
internal sealed class LocalizationService : ILocalizationService
{
    private const string EnglishCultureName = "en-US";
    private const string ArabicCultureName = "ar-IQ";

    private readonly ILogger<LocalizationService> _log;

    public LocalizationService(ILogger<LocalizationService> log)
    {
        _log = log;
        CurrentCulture = CultureInfo.GetCultureInfo(EnglishCultureName);
    }

    public CultureInfo CurrentCulture { get; private set; }

    public TextDirection TextDirection =>
        CurrentCulture.TextInfo.IsRightToLeft ? TextDirection.RightToLeft : TextDirection.LeftToRight;

    public void Apply(AppLanguage language)
    {
        var name = language switch
        {
            AppLanguage.Arabic => ArabicCultureName,
            AppLanguage.English => EnglishCultureName,
            _ => EnglishCultureName,
        };

        CultureInfo culture;
        try
        {
            culture = CultureInfo.GetCultureInfo(name);
        }
        catch (CultureNotFoundException ex)
        {
            // A culture missing from the operating system must not stop the application.
            _log.LogWarning(ex, "Culture {Culture} is unavailable; falling back to {Fallback}", name, EnglishCultureName);
            culture = CultureInfo.GetCultureInfo(EnglishCultureName);
        }

        CurrentCulture = culture;

        // The string table, told outright. This is the one that actually decides what the
        // user reads: the three thread settings below are ambient, and ambient is exactly
        // the property a window built partly during startup and partly from a later click
        // cannot rely on — that mixture is what put an Arabic rail beside an English page.
        // Strings.Display is a single value for the whole application, so it cannot differ
        // between two parts of one window however they were reached.
        Strings.Display = culture;

        // Applies to threads created from now on, including background work.
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;

        // ...and to the thread already running, which the defaults above do not affect.
        Thread.CurrentThread.CurrentCulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;

        _log.LogInformation(
            "Display language set to {Culture} ({TextDirection})",
            culture.Name,
            TextDirection);
    }
}
