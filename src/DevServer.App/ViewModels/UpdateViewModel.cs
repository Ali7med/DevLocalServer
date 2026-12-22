using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;

namespace DevServer.App.ViewModels;

/// <summary>
/// The update button in the navigation rail: hidden until a newer release exists, and one click
/// from there to the new version (CR-52).
/// </summary>
public sealed partial class UpdateViewModel : ObservableObject, IDisposable
{
    /// <summary>Often enough to be noticed the same day, rarely enough to stay unnoticed by GitHub.</summary>
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

    private readonly IApplicationUpdater _updater;
    private readonly IDialogService _dialogs;
    private readonly CancellationTokenSource _closing = new();

    private ApplicationUpdate? _update;
    private bool _disposed;

    [ObservableProperty]
    private bool isAvailable;

    /// <summary>What the button says: the version on offer, or how far its download is.</summary>
    [ObservableProperty]
    private string label = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    private bool isInstalling;

    public UpdateViewModel(IApplicationUpdater updater, IDialogService dialogs)
    {
        _updater = updater;
        _dialogs = dialogs;
    }

    /// <summary>Checks now and then every few hours, until this is disposed.</summary>
    public async Task WatchAsync()
    {
        try
        {
            var closing = _closing.Token;

            while (!closing.IsCancellationRequested)
            {
                await CheckAsync().ConfigureAwait(true);
                await Task.Delay(CheckInterval, closing).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
            // The window this belongs to is gone.
        }
    }

    /// <summary>Asks once. A check that fails leaves the button as it was.</summary>
    public async Task CheckAsync()
    {
        if (IsInstalling || _disposed)
        {
            return;
        }

        var found = await _updater.CheckAsync(_closing.Token).ConfigureAwait(true);

        if (!found.IsSuccess)
        {
            return;
        }

        _update = found.Value;
        IsAvailable = _update is not null;
        Label = _update is null ? string.Empty : Offer(_update);
    }

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private async Task InstallAsync()
    {
        if (_update is not { } update)
        {
            return;
        }

        if (!update.CanInstall)
        {
            _dialogs.OpenPage(update.Page);
            return;
        }

        if (!_dialogs.Confirm(
            Strings.Format(nameof(Strings.Update_Confirm_Title), update.Version),
            Strings.Update_Confirm_Message))
        {
            return;
        }

        IsInstalling = true;
        Label = Strings.Format(nameof(Strings.Update_Downloading), 0);

        // Reports arrive through the window's queue, so the last one can come after the answer.
        var downloading = true;

        var progress = new Progress<double>(share =>
        {
            if (downloading)
            {
                Label = Strings.Format(nameof(Strings.Update_Downloading), (int)(share * 100));
            }
        });

        var result = await _updater.InstallAsync(update, progress, _closing.Token).ConfigureAwait(true);
        downloading = false;

        if (result.IsSuccess)
        {
            // The installer is running and closes this application itself, so the button stays
            // busy: a second click here would start a second installer.
            Label = Strings.Update_Installing;
            return;
        }

        IsInstalling = false;
        Label = Offer(update);

        if (!result.IsCancelled)
        {
            _dialogs.ShowError(Strings.Update_Failed_Title, ProblemText.Describe(result.Problems[0]));
        }
    }

    private bool CanInstall() => !IsInstalling;

    private static string Offer(ApplicationUpdate update) =>
        Strings.Format(nameof(Strings.Update_Available), update.Version);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _closing.Cancel();
        _closing.Dispose();
    }
}
