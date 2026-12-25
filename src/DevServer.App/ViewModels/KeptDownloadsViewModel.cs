using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Modules.VersionManager;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>
/// The files that were downloaded and kept: where they are, how big they are, and which of them nothing that is
/// installed came from (CR-106).
/// </summary>
public sealed partial class KeptDownloadsViewModel(
    IArtifactCache cache,
    IVersionManager versions,
    IDownloads downloads,
    IPackageActivity activity,
    IKeptDiskUsage usage,
    IAppPaths paths,
    IDialogService dialogs,
    ILogger<KeptDownloadsViewModel> log) : ObservableObject
{
    public ObservableCollection<KeptDownloadItem> Files { get; } = [];

    /// <summary>Where they are.</summary>
    public string Folder => paths.DefaultDownloadDirectory;

    /// <summary>How much they are together, and how much of it is not used.</summary>
    [ObservableProperty]
    private string summary = string.Empty;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteAllCommand))]
    private bool hasFiles;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteUnusedCommand))]
    private bool hasUnused;

    /// <summary>What the button for the unused ones says, with what it frees.</summary>
    [ObservableProperty]
    private string unusedText = Strings.Kept_DeleteUnused_None;

    /// <summary>Looks at the folder. <paramref name="nameOf"/> turns the identity of a Package into its name.</summary>
    public async Task ReadAsync(Func<string, string> nameOf)
    {
        ArgumentNullException.ThrowIfNull(nameOf);

        try
        {
            _nameOf = nameOf;
            var kept = await cache.ListAsync().ConfigureAwait(true);
            var installed = (await versions.AllInstalledAsync().ConfigureAwait(true))
                .Select(record => (record.PackageId.Value, record.Version)).ToHashSet();

            Files.Clear();

            foreach (var entry in kept)
            {
                Files.Add(new KeptDownloadItem(entry, nameOf(entry.Package), installed.Contains((entry.Package, entry.Version))));
            }

            var unused = Files.Where(file => !file.IsUsed).Sum(file => file.Kept.SizeInBytes);
            HasFiles = Files.Count > 0;
            HasUnused = unused > 0;
            Summary = HasFiles
                ? Strings.Format(nameof(Strings.Kept_Summary), SizeText.Of(Files.Sum(file => file.Kept.SizeInBytes)))
                : Strings.Kept_None;
            UnusedText = HasUnused ? Strings.Format(nameof(Strings.Kept_DeleteUnused), SizeText.Of(unused)) : Strings.Kept_DeleteUnused_None;
        }
        catch (Exception exception)
        {
            log.LogError(exception, "The kept downloads could not be listed");
            StatusMessage = Strings.Kept_Unreadable;
        }
    }

    private Func<string, string> _nameOf = name => name;

    /// <summary>Deletes what no installed version came from.</summary>
    [RelayCommand(CanExecute = nameof(HasUnused))]
    private Task DeleteUnusedAsync() => DeleteAsync([.. Files.Where(file => !file.IsUsed)], Strings.Kept_DeleteUnused_Message);

    [RelayCommand(CanExecute = nameof(HasFiles))]
    private Task DeleteAllAsync() => DeleteAsync([.. Files], Strings.Storage_FreeUp_Message);

    [RelayCommand]
    private Task DeleteOneAsync(KeptDownloadItem? file) =>
        file is null ? Task.CompletedTask : DeleteAsync([file], file.IsUsed ? Strings.Storage_FreeUp_Message : Strings.Kept_DeleteUnused_Message);

    [RelayCommand]
    private void OpenFolder()
    {
        if (!dialogs.OpenFolder(Folder))
        {
            StatusMessage = Strings.Format(nameof(Strings.Common_FolderMissing), Folder);
        }
    }

    private async Task DeleteAsync(IReadOnlyList<KeptDownloadItem> files, string message)
    {
        StatusMessage = string.Empty;

        // An installation reads from there, and a download writes to it.
        if (IsBusy())
        {
            return;
        }

        if (!dialogs.Ask(new DialogContent(
            files is [var only] ? Strings.Format(nameof(Strings.Kept_DeleteOne_Title), only.Title) : Strings.Storage_FreeUp_Title,
            string.Format(Strings.Display, message, SizeText.Of(files.Sum(file => file.Kept.SizeInBytes))),
            Strings.Storage_FreeUp_Confirm,
            Strings.Common_Cancel,
            IsDestructive: true)) || IsBusy())
        {
            return;
        }

        try
        {
            var freed = await cache.RemoveAsync([.. files.Select(file => file.Kept)]).ConfigureAwait(true);
            StatusMessage = Strings.Format(nameof(Strings.Storage_FreeUp_Done), SizeText.Of(freed));
        }
        catch (Exception exception)
        {
            log.LogError(exception, "The kept downloads could not be deleted");
            StatusMessage = Strings.Storage_FreeUp_Failed;
        }

        usage.Forget();
        await ReadAsync(_nameOf).ConfigureAwait(true);
    }

    private bool IsBusy()
    {
        if (downloads.Current.Count == 0 && activity.Current.Count == 0)
        {
            return false;
        }

        StatusMessage = Strings.Storage_FreeUp_Busy;
        return true;
    }
}

/// <summary>The files of one version.</summary>
/// <param name="IsUsed">Whether this version is installed, so that a repair would read them.</param>
public sealed record KeptDownloadItem(KeptDownload Kept, string Name, bool IsUsed)
{
    public string Version => Kept.Version;

    public string Title => $"{Name} {Kept.Version}";

    public string Size => SizeText.Of(Kept.SizeInBytes);

    public string State => IsUsed ? Strings.Kept_Used : Strings.Kept_Unused;
}
