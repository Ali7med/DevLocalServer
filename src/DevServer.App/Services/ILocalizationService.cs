using System.Globalization;
using DevServer.Core.Configuration;

namespace DevServer.App.Services;

/// <summary>
/// Applies the selected language to the running application.
/// </summary>
/// <remarks>
/// Localization is a presentation concern: the domain and application layers report
/// stable codes, and wording is chosen here (14-SOLUTION_ARCHITECTURE.md §17.3 rule 5).
/// </remarks>
public interface ILocalizationService
{
    CultureInfo CurrentCulture { get; }

    /// <summary>
    /// The direction the shell must lay out in for the current language.
    /// </summary>
    /// <remarks>
    /// Deliberately not WPF's <c>FlowDirection</c>: this contract is consumed from the
    /// ViewModel layer, which may hold no user-interface type (§5.3, C48). The view
    /// translates this to the framework value.
    /// </remarks>
    TextDirection TextDirection { get; }

    /// <summary>
    /// Sets the thread cultures used for resource lookup and for formatting.
    /// </summary>
    /// <remarks>
    /// Must be called before any window is created, and again whenever the language
    /// changes and the shell is rebuilt.
    /// </remarks>
    void Apply(AppLanguage language);
}
