using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Configuration;
using DevServer.Core.Results;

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
    private readonly ILocalHttps _https;
    private readonly ISiteNames _names;
    private readonly IDialogService _dialogs;

    /// <summary>Whether browsers here trust local sites over HTTPS (CR-55).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HttpsState))]
    [NotifyPropertyChangedFor(nameof(HttpsAction))]
    private bool isHttpsOn;

    [ObservableProperty]
    private string httpsMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEnglishSelected))]
    [NotifyPropertyChangedFor(nameof(IsArabicSelected))]
    private AppLanguage language;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLightSelected))]
    [NotifyPropertyChangedFor(nameof(IsDarkSelected))]
    [NotifyPropertyChangedFor(nameof(IsWindowsThemeSelected))]
    private AppTheme theme;

    /// <summary>Feedback on the last change. Empty when there is nothing to say.</summary>
    [ObservableProperty]
    private string statusMessage = string.Empty;

    [ObservableProperty]
    private bool isBusy;

    public SettingsViewModel(
        IApplicationSettingsService settings,
        ILocalHttps https,
        ISiteNames names,
        IDialogService dialogs,
        IAppPaths paths,
        StorageViewModel? storage = null,
        ProjectEditor? editor = null,
        IStartWithWindows? startup = null)
    {
        _startup = startup;
        startsWithWindows = startup?.IsOn == true;
        _editor = editor;
        keepsInTray = settings.Current.KeepInTray;
        LookingForEditors = LookForEditorsAsync();
        Storage = storage;
        _settings = settings;
        _https = https;
        isHttpsOn = https.IsOn;
        _names = names;
        areNamesOn = names.IsOn;
        checksSites = settings.Current.ChecksSites;
        _dialogs = dialogs;

        // Beside the declarations, wherever the application was installed.
        var program = Path.Combine(Path.GetDirectoryName(paths.InstallationContentDirectory)!, "Mcp", "DevServer.Mcp.exe");
        AiCommand = $"claude mcp add --scope user devserver -- \"{program}\"";
        AiSettings =
            $$"""
            {
              "mcpServers": {
                "devserver": { "command": {{JsonSerializer.Serialize(program, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })}} }
              }
            }
            """;

        Title = Strings.Settings_Title;
        Description = Strings.Settings_Description;

        language = settings.Current.Language;
        theme = settings.Current.Theme;
        showsAdvanced = settings.Current.ShowAdvanced == true;
    }

    /// <summary>Folders, sizes and the state of the application itself. Null for a test that is not about them.</summary>
    public StorageViewModel? Storage { get; }

    /// <summary>Whether Tools also has the environments and the full list of services.</summary>
    [ObservableProperty]
    private bool showsAdvanced;

    partial void OnShowsAdvancedChanged(bool value)
    {
        if (value != (_settings.Current.ShowAdvanced == true))
        {
            Applying = ApplyAsync(current => current with { ShowAdvanced = value }, CancellationToken.None);
        }
    }

    /// <summary>This DevServer and a newer one. The window's own, which gives it when it opens the page.</summary>
    [ObservableProperty]
    private UpdateViewModel? update;

    private readonly IStartWithWindows? _startup;

    /// <summary>Whether Windows opens DevServer at sign-in. Windows holds the answer.</summary>
    [ObservableProperty]
    private bool startsWithWindows;

    [ObservableProperty]
    private string startupMessage = string.Empty;

    partial void OnStartsWithWindowsChanged(bool value)
    {
        if (_startup is not { } startup || value == startup.IsOn)
        {
            return;
        }

        var result = startup.Set(value);
        StartupMessage = result.IsSuccess ? string.Empty : OperationText.Describe(result, Strings.Settings_SaveFailed);
        StartsWithWindows = startup.IsOn;
    }

    /// <summary>Whether closing the window leaves DevServer behind its icon.</summary>
    [ObservableProperty]
    private bool keepsInTray;

    partial void OnChecksSitesChanged(bool value)
    {
        if (value != _settings.Current.ChecksSites)
        {
            Applying = ApplyAsync(current => current with { ChecksSites = value }, CancellationToken.None);
        }
    }

    partial void OnKeepsInTrayChanged(bool value)
    {
        if (value != _settings.Current.KeepInTray)
        {
            Applying = ApplyAsync(current => current with { KeepInTray = value }, CancellationToken.None);
        }
    }

    private readonly ProjectEditor? _editor;

    /// <summary>The programs a project can be opened in here.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEditorChoice))]
    private IReadOnlyList<Editor> editors = [];

    /// <summary>With one there is nothing to choose.</summary>
    public bool HasEditorChoice => Editors.Count > 1;

    [ObservableProperty]
    private Editor? chosenEditor;

    /// <summary>The look for them, while it goes on.</summary>
    internal Task LookingForEditors { get; private set; } = Task.CompletedTask;

    partial void OnChosenEditorChanged(Editor? value)
    {
        if (value is not null && value != _editor?.Current)
        {
            Applying = ApplyAsync(current => current with { Editor = value.Id }, CancellationToken.None);
        }
    }

    private async Task LookForEditorsAsync()
    {
        if (_editor is not { } editor)
        {
            return;
        }

        try
        {
            await editor.LookAsync().ConfigureAwait(true);
            Editors = editor.Found;
            ChosenEditor = editor.Current;
        }
        catch (Exception)
        {
            // Then there is nothing to choose from here, and the first one that is found later is used.
            Editors = [];
        }
    }

    /// <summary>The writing of a switch, which nobody waits for on the screen.</summary>
    internal Task Applying { get; private set; } = Task.CompletedTask;

    /// <summary>One command that tells Claude Code about the program for AI tools, for every project of this user (CR-74).</summary>
    public string AiCommand { get; }

    /// <summary>The same in the form the other tools keep in a file.</summary>
    public string AiSettings { get; }

    [ObservableProperty]
    private string aiMessage = string.Empty;

    [RelayCommand]
    private void CopyForAi(string? text)
    {
        if (text is { Length: > 0 })
        {
            AiMessage = _dialogs.Copy(text) ? Strings.Settings_Ai_Copied : Strings.Dumps_CopyFailed;
        }
    }

    public string HttpsState => IsHttpsOn ? Strings.Settings_Https_On : Strings.Settings_Https_Off;

    public string HttpsAction => IsHttpsOn ? Strings.Settings_Https_TurnOff : Strings.Settings_Https_TurnOn;

    /// <summary>
    /// Turns local HTTPS on or off. Windows asks before either, and that question is the consent:
    /// a second one from here would only teach the user to click through both.
    /// </summary>
    [RelayCommand]
    private async Task ToggleHttpsAsync()
    {
        IsBusy = true;
        HttpsMessage = Strings.Settings_Https_Waiting;

        try
        {
            var turningOn = !IsHttpsOn;
            var result = turningOn
                ? await _https.TurnOnAsync().ConfigureAwait(true)
                : await _https.TurnOffAsync().ConfigureAwait(true);

            IsHttpsOn = _https.IsOn;

            HttpsMessage = result.IsCancelled ? Strings.Settings_Https_Refused
                : !result.IsSuccess ? OperationText.Describe(result, Strings.Settings_SaveFailed)
                : turningOn ? Strings.Settings_Https_TurnedOn
                : Strings.Settings_Https_TurnedOff;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NamesState))]
    [NotifyPropertyChangedFor(nameof(NamesAction))]
    private bool areNamesOn;

    [ObservableProperty]
    private string namesMessage = string.Empty;

    public string NamesState => AreNamesOn ? Strings.Settings_Https_On : Strings.Settings_Https_Off;

    public string NamesAction => AreNamesOn ? Strings.Settings_Names_TurnOff : Strings.Settings_Names_TurnOn;

    /// <summary>Gives the Projects their <c>.test</c> addresses, or takes them back (CR-70).</summary>
    [RelayCommand]
    private async Task ToggleNamesAsync()
    {
        IsBusy = true;
        NamesMessage = Strings.Settings_Https_Waiting;

        try
        {
            var turningOn = !AreNamesOn;
            var result = turningOn
                ? await _names.TurnOnAsync().ConfigureAwait(true)
                : await _names.TurnOffAsync().ConfigureAwait(true);

            AreNamesOn = _names.IsOn;

            NamesMessage = result.Problems.Any(problem => problem.Code == ProblemCodes.ElevationDeclined) ? Strings.Settings_Https_Refused
                : !result.IsSuccess ? OperationText.Describe(result, Strings.Settings_SaveFailed)
                : turningOn ? Strings.Settings_Names_TurnedOn
                : Strings.Settings_Names_TurnedOff;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Whether the first page of a Project is asked for after it was started.</summary>
    [ObservableProperty]
    private bool checksSites;

    public string Title { get; }

    public string Description { get; }

    public bool IsEnglishSelected => Language == AppLanguage.English;

    public bool IsArabicSelected => Language == AppLanguage.Arabic;

    public bool IsLightSelected => Theme == AppTheme.Light;

    public bool IsDarkSelected => Theme == AppTheme.Dark;

    public bool IsWindowsThemeSelected => Theme == AppTheme.Windows;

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
            ShowsAdvanced = _settings.Current.ShowAdvanced == true;
            KeepsInTray = _settings.Current.KeepInTray;
            ChecksSites = _settings.Current.ChecksSites;
            ChosenEditor = _editor?.Current;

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
