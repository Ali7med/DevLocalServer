using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;

namespace DevServer.App.ViewModels;

/// <summary>What is downloaded now, how fast, and what was downloaded before (CR-85).</summary>
public sealed partial class DownloadsViewModel(IDownloads downloads, IPackageIndexSource packages, IDialogService dialogs, KeptDownloadsViewModel? kept = null) : ObservableObject, ITabPage
{
    private Dictionary<string, string> _names = [];
    private SynchronizationContext? _screen;

    /// <summary>The files that stayed behind. Null for a test that is not about them.</summary>
    public KeptDownloadsViewModel? Kept { get; } = kept;

    public ObservableCollection<CurrentDownloadItem> Current { get; } = [];

    public ObservableCollection<EarlierDownloadItem> Earlier { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsQuiet))]
    private bool isDownloading;

    /// <summary>Whether nothing is being downloaded, once that is known.</summary>
    public bool IsQuiet => !IsDownloading;

    /// <summary>All of them together, when there is more than one to add up.</summary>
    [ObservableProperty]
    private string summary = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearCommand))]
    private bool hasEarlier;

    [ObservableProperty]
    private string earlierText = string.Empty;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    /// <summary>While the page is on the screen. Everything goes on, and is counted, without it.</summary>
    public async Task AttachAsync()
    {
        _screen = SynchronizationContext.Current;
        downloads.Changed += OnChanged;
        _names = ((await packages.ReadAsync().ConfigureAwait(true)).Value ?? [])
            .ToDictionary(package => package.PackageId.Value, package => package.Name, StringComparer.Ordinal);
        Look();
        await ReadEarlierAsync().ConfigureAwait(true);
        await ReadKeptAsync().ConfigureAwait(true);
    }

    private Task ReadKeptAsync() => Kept?.ReadAsync(name => _names.GetValueOrDefault(name, name)) ?? Task.CompletedTask;

    public void Detach() => downloads.Changed -= OnChanged;

    /// <summary>Asks how far each one is. The page does this every second while it is shown.</summary>
    public void Look()
    {
        var states = downloads.Current;

        for (var index = Current.Count - 1; index >= 0; index--)
        {
            if (states.All(state => state.Id != Current[index].Id))
            {
                Current.RemoveAt(index);
            }
        }

        foreach (var state in states)
        {
            if (Current.FirstOrDefault(item => item.Id == state.Id) is { } known)
            {
                known.Show(state);
            }
            else
            {
                Current.Add(new CurrentDownloadItem(state, NameOf(state.Subject)));
            }
        }

        IsDownloading = Current.Count > 0;
        Summary = Current.Count > 1
            ? Strings.Format(nameof(Strings.Downloads_Together), Current.Count, RateChart.PerSecond(states.Sum(state => state.Rate)))
            : string.Empty;
    }

    [RelayCommand]
    private void Stop(CurrentDownloadItem? item)
    {
        if (item is not null)
        {
            downloads.Stop(item.Id);
        }
    }

    /// <summary>Pauses one, or lets it go on when it is paused.</summary>
    [RelayCommand]
    private void Pause(CurrentDownloadItem? item)
    {
        if (item is { IsPaused: true })
        {
            downloads.Resume(item.Id);
        }
        else if (item is not null)
        {
            downloads.Pause(item.Id);
        }

        Look();
    }

    [RelayCommand]
    private static void Toggle(EarlierDownloadItem? item)
    {
        if (item is not null)
        {
            item.IsOpen = !item.IsOpen;
        }
    }

    [RelayCommand]
    private void Copy(string? address)
    {
        if (!string.IsNullOrEmpty(address))
        {
            StatusMessage = dialogs.Copy(address) ? string.Empty : Strings.Dumps_CopyFailed;
        }
    }

    [RelayCommand(CanExecute = nameof(HasEarlier))]
    private async Task ClearAsync()
    {
        if (!dialogs.Ask(new DialogContent(
            Strings.Downloads_Clear, Strings.Downloads_Clear_Confirm, Strings.Downloads_Clear_Do, Strings.Common_Cancel, IsDestructive: true)))
        {
            return;
        }

        var result = await downloads.ForgetAsync().ConfigureAwait(true);
        StatusMessage = result.IsSuccess ? string.Empty : OperationText.Describe(result, Strings.Problem_DownloadHistoryUnavailable);
        await ReadEarlierAsync().ConfigureAwait(true);
    }

    private async Task ReadEarlierAsync()
    {
        var result = await downloads.EarlierAsync().ConfigureAwait(true);

        if (result.Value is not { } records)
        {
            EarlierText = OperationText.Describe(result, Strings.Problem_DownloadHistoryUnavailable);
            return;
        }

        // A row that is open stays open when another download ends.
        var open = Earlier.Where(item => item.IsOpen).Select(item => item.Id).ToHashSet();
        Earlier.Clear();

        foreach (var record in records)
        {
            Earlier.Add(new EarlierDownloadItem(record, NameOf(record.Subject)) { IsOpen = open.Contains(record.Id) });
        }

        HasEarlier = Earlier.Count > 0;
        EarlierText = HasEarlier ? string.Empty : Strings.Downloads_NoneEarlier;
    }

    private string NameOf(DownloadSubject subject) => _names.GetValueOrDefault(subject.Name, subject.Name);

    private void OnChanged(object? sender, EventArgs e)
    {
        if (_screen is { } screen)
        {
            screen.Post(async _ => await RefreshAsync().ConfigureAwait(true), null);
        }
        else
        {
            _ = RefreshAsync();
        }
    }

    private async Task RefreshAsync()
    {
        Look();
        await ReadEarlierAsync().ConfigureAwait(true);

        // A download that ended has left a file.
        await ReadKeptAsync().ConfigureAwait(true);
    }
}
