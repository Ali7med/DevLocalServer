using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;
using DevServer.Core.Configuration;

namespace DevServer.App.ViewModels;

/// <summary>
/// Lets the user change Application Configuration.
/// </summary>
/// <remarks>
/// <para>
/// Exercises the whole configuration path that Phase 1 delivers: validate, apply,
/// persist, and report when any of those fails (05-CONFIGURATION_SYSTEM.md).
/// </para>
/// <para>
/// The view model neither applies the theme nor switches the language itself. It records
/// the change; the composition root reacts to the settings service's change notification
/// and rebuilds what needs rebuilding. That keeps window lifetime out of a view model.
/// </para>
/// </remarks>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly IApplicationSettingsService _settings;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEnglishSelected))]
    [NotifyPropertyChangedFor(nameof(IsArabicSelected))]
    private AppLanguage language;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLightSelected))]
    [NotifyPropertyChangedFor(nameof(IsDarkSelected))]
    private AppTheme theme;

    /// <summary>Feedback on the last change. Empty when there is nothing to say.</summary>
    [ObservableProperty]
    private string statusMessage = string.Empty;

    [ObservableProperty]
    private bool isBusy;

    public SettingsViewModel(IApplicationSettingsService settings)
    {
        _settings = settings;

        Title = Strings.Settings_Title;
        Description = Strings.Settings_Description;

        language = settings.Current.Language;
        theme = settings.Current.Theme;
    }

    public string Title { get; }

    public string Description { get; }

    public bool IsEnglishSelected => Language == AppLanguage.English;

    public bool IsArabicSelected => Language == AppLanguage.Arabic;

    public bool IsLightSelected => Theme == AppTheme.Light;

    public bool IsDarkSelected => Theme == AppTheme.Dark;

    [RelayCommand]
    private async Task SetLanguageAsync(AppLanguage requested, CancellationToken cancellationToken)
    {
        if (requested == Language)
        {
            return;
        }

        await ApplyAsync(current => current with { Language = requested }, cancellationToken)
            .ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task SetThemeAsync(AppTheme requested, CancellationToken cancellationToken)
    {
        if (requested == Theme)
        {
            return;
        }

        await ApplyAsync(current => current with { Theme = requested }, cancellationToken)
            .ConfigureAwait(true);
    }

    private async Task ApplyAsync(
        Func<ApplicationSettings, ApplicationSettings> change,
        CancellationToken cancellationToken)
    {
        IsBusy = true;
        try
        {
            var result = await _settings.UpdateAsync(change, cancellationToken).ConfigureAwait(true);

            if (result.IsCancelled)
            {
                return;
            }

            // Reflect what was actually persisted, not what was requested — the two differ
            // whenever validation rejected the change or the file could not be written.
            Language = _settings.Current.Language;
            Theme = _settings.Current.Theme;

            if (result.IsSuccess)
            {
                StatusMessage = Strings.Settings_Saved;
                return;
            }

            StatusMessage = result.Problems.Count > 0
                ? ProblemText.Describe(result.Problems[0])
                : Strings.Settings_SaveFailed;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
