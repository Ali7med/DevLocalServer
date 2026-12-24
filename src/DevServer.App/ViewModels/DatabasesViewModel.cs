using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Configuration;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>The databases inside the installed servers, and their backups (CR-66).</summary>
public sealed partial class DatabasesViewModel : ObservableObject
{
    private readonly IDatabases _databases;
    private readonly IDatabaseBackups _backups;
    private readonly ISuppliedServiceControl _services;
    private readonly IApplicationSettingsService _settings;
    private readonly IDialogService _dialogs;
    private readonly IClock _clock;
    private readonly IFixes _fixes;
    private readonly ILogger<DatabasesViewModel> _log;

    public DatabasesViewModel(
        IDatabases databases,
        IDatabaseBackups backups,
        ISuppliedServiceControl services,
        IApplicationSettingsService settings,
        IDialogService dialogs,
        IClock clock,
        IFixes fixes,
        ILogger<DatabasesViewModel> log)
    {
        _databases = databases;
        _backups = backups;
        _services = services;
        _settings = settings;
        _dialogs = dialogs;
        _clock = clock;
        _fixes = fixes;
        _log = log;

        schedule = settings.Current.BackupSchedule;
        kept = settings.Current.BackupsKept;
        KeptChoices = [.. new[] { 3, 7, 14, 30 }.Append(kept).Distinct().Order()];
        folder = backups.Folder;
    }

    public ObservableCollection<DatabaseServerItem> Servers { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartServerCommand))]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    [NotifyCanExecuteChangedFor(nameof(BackUpCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteBackupCommand))]
    private bool isBusy;

    [ObservableProperty]
    private bool isEmpty;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    /// <summary>What is being done now, or empty.</summary>
    [ObservableProperty]
    private string activity = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDaily))]
    [NotifyPropertyChangedFor(nameof(IsWeekly))]
    [NotifyPropertyChangedFor(nameof(IsOff))]
    private BackupSchedule schedule;

    [ObservableProperty]
    private int kept;

    [ObservableProperty]
    private string folder;

    public IReadOnlyList<int> KeptChoices { get; }

    public bool IsDaily => Schedule == BackupSchedule.Daily;

    public bool IsWeekly => Schedule == BackupSchedule.Weekly;

    public bool IsOff => Schedule == BackupSchedule.Off;

    public bool IsIdle => !IsBusy;

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task LoadAsync()
    {
        IsBusy = true;
        StatusMessage = string.Empty;

        try
        {
            await ReadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "The databases could not be read");
            StatusMessage = Strings.Databases_LoadFailed;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ReadAsync()
    {
        var backups = await _backups.ListAsync().ConfigureAwait(true);
        var open = Servers.SelectMany(server => server.Databases).Where(item => item.IsOpen).Select(KeyOf).ToHashSet(StringComparer.Ordinal);
        var rows = new List<DatabaseServerItem>();
        var servers = await _databases.ServersAsync().ConfigureAwait(true);

        foreach (var server in servers)
        {
            var row = new DatabaseServerItem(server);
            IReadOnlyList<string> names = [];

            if (server.IsRunning)
            {
                var listed = await _databases.ListAsync(server).ConfigureAwait(true);
                names = listed.Value ?? [];
                row.Failure = listed.IsSuccess ? string.Empty : OperationText.Describe(listed, Strings.Databases_LoadFailed);
            }

            // A backup of a version that is gone is shown under one that is still there and can read it.
            var own = backups.Where(backup => HomeOf(backup, servers) == server).ToLookup(backup => backup.Database, StringComparer.OrdinalIgnoreCase);

            foreach (var name in names.Concat(own.Select(group => group.Key)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
            {
                var item = new DatabaseItem(
                    row, name, names.Contains(name, StringComparer.OrdinalIgnoreCase), [.. own[name]], _clock.UtcNow);
                item.IsOpen = open.Contains(KeyOf(item));
                row.Databases.Add(item);
            }

            row.Note = !server.IsRunning ? Strings.Databases_StartToSee
                : row.Databases.Count == 0 && row.Failure.Length == 0 ? Strings.Databases_None
                : string.Empty;

            rows.Add(row);
        }

        Servers.Clear();
        rows.ForEach(Servers.Add);
        IsEmpty = rows.Count == 0;
    }

    private static DatabaseServer? HomeOf(DatabaseBackup backup, IReadOnlyList<DatabaseServer> servers)
    {
        var same = servers.Where(server => server.PackageId == backup.PackageId).ToList();

        return same.FirstOrDefault(server => server.Version == backup.Version)
            ?? same.FirstOrDefault(server => server.IsRunning)
            ?? same.FirstOrDefault();
    }

    private static string KeyOf(DatabaseItem item) => $"{item.Server.Title} {item.Name}";

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task StartServerAsync(DatabaseServerItem? item)
    {
        if (item is null)
        {
            return;
        }

        OperationResult? result = null;

        await DoAsync(
            Strings.Format(nameof(Strings.Databases_Starting), item.Title),
            async () => result = await _services.StartAsync(item.Server.PackageId, item.Server.Version).ConfigureAwait(true)).ConfigureAwait(true);

        if (result is { IsSuccess: false } && Servers.FirstOrDefault(row => row.Title == item.Title) is { } row)
        {
            row.Failure = OperationText.Describe(result, Strings.Databases_StartFailed);
            row.Fix = await _fixes.ForAsync(result.Problems, new ProblemContext()).ConfigureAwait(true);
        }
    }

    // Whether there is a fix is not asked: without one the button is not shown, and a fix that is found while
    // or after something else was done would leave its button grey, because nothing asks again (CR-68).
    private bool CanFix(DatabaseServerItem? item) => IsIdle && item is not null;

    /// <summary>Does what the button beside a failure says, and then starts the server (CR-68).</summary>
    [RelayCommand(CanExecute = nameof(CanFix))]
    private async Task FixAsync(DatabaseServerItem? item)
    {
        if (item?.Fix is not { } fix)
        {
            return;
        }

        string? reason;
        IsBusy = true;
        item.Failure = string.Empty;
        Activity = fix.Doing;

        try
        {
            reason = await _fixes.ApplyAsync(fix, activity => Activity = activity).ConfigureAwait(true);
        }
        finally
        {
            Activity = string.Empty;
            IsBusy = false;
        }

        if (reason is null)
        {
            await StartServerAsync(item).ConfigureAwait(true);
        }
        else
        {
            item.Failure = reason;
        }
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task BackUpAsync(DatabaseItem? item) => item is null ? Task.CompletedTask : OnAsync(
        item,
        Strings.Format(nameof(Strings.Databases_BackingUp), item.Name),
        async () => await _backups.BackUpAsync(item.Server.Server, item.Name).ConfigureAwait(true),
        Strings.Databases_BackupDone,
        Strings.Databases_BackupFailed);

    [RelayCommand]
    private static void ToggleBackups(DatabaseItem? item)
    {
        if (item is not null)
        {
            item.IsOpen = !item.IsOpen;
        }
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task RestoreAsync(BackupItem? item)
    {
        if (item is null ||
            !_dialogs.Confirm(
                Strings.Databases_Restore_Title,
                Strings.Format(nameof(Strings.Databases_Restore_Message), item.Database.Name, item.TakenAt)))
        {
            return Task.CompletedTask;
        }

        return OnAsync(
            item.Database,
            Strings.Format(nameof(Strings.Databases_Restoring), item.Database.Name),
            () => RestoreAsync(item.Database.Server.Server, item.Backup),
            Strings.Format(nameof(Strings.Databases_RestoreDone), item.TakenAt),
            Strings.Databases_RestoreFailed);
    }

    private async Task<OperationResult> RestoreAsync(DatabaseServer server, DatabaseBackup backup)
    {
        if (!server.IsRunning)
        {
            var started = await _services.StartAsync(server.PackageId, server.Version).ConfigureAwait(true);

            if (!started.IsSuccess)
            {
                return started;
            }
        }

        return await _backups.RestoreAsync(server, backup).ConfigureAwait(true);
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task DeleteBackupAsync(BackupItem? item) =>
        item is null ||
        !_dialogs.Confirm(
            Strings.Databases_Delete_Title,
            Strings.Format(nameof(Strings.Databases_Delete_Message), item.Database.Name, item.TakenAt))
            ? Task.CompletedTask
            : OnAsync(item.Database, string.Empty, () => _backups.DeleteAsync(item.Backup), string.Empty, Strings.Databases_DeleteFailed);

    /// <summary>Does something about one database, reads again, and says on its row how it went.</summary>
    private async Task OnAsync(DatabaseItem item, string doing, Func<Task<OperationResult>> work, string done, string failed)
    {
        OperationResult? result = null;
        await DoAsync(doing, async () => result = await work().ConfigureAwait(true)).ConfigureAwait(true);

        // Whoever stopped it knows.
        if (result is { IsCancelled: true })
        {
            return;
        }

        var row = Servers.SelectMany(server => server.Databases).FirstOrDefault(candidate => KeyOf(candidate) == KeyOf(item));

        if (result is not { IsSuccess: true })
        {
            var reason = result is null ? failed : OperationText.Describe(result, failed);

            if (row is null)
            {
                StatusMessage = reason;
            }
            else
            {
                row.Failure = reason;
            }
        }
        else if (row is not null)
        {
            row.Notice = string.Join(' ', result.Problems.Select(ProblemText.Describe).Prepend(done));
        }
    }

    private async Task DoAsync(string doing, Func<Task> work)
    {
        IsBusy = true;
        StatusMessage = string.Empty;
        Activity = doing;

        try
        {
            await work().ConfigureAwait(true);
            await ReadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Work on a database did not complete");
            StatusMessage = Strings.Databases_LoadFailed;
        }
        finally
        {
            Activity = string.Empty;
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task SetScheduleAsync(BackupSchedule chosen) => ChangeAsync(current => current with { BackupSchedule = chosen });

    partial void OnKeptChanged(int value)
    {
        if (value != _settings.Current.BackupsKept)
        {
            _ = ChangeAsync(current => current with { BackupsKept = value });
        }
    }

    [RelayCommand]
    private async Task ChooseFolderAsync()
    {
        if (_dialogs.PickFolder(Strings.Databases_Folder_Title, Folder) is { } chosen)
        {
            await ChangeAsync(current => current with { BackupFolder = chosen }).ConfigureAwait(true);

            if (LoadCommand.CanExecute(null))
            {
                await LoadCommand.ExecuteAsync(null).ConfigureAwait(true);
            }
        }
    }

    [RelayCommand]
    private void OpenFolder()
    {
        if (!_dialogs.OpenFolder(Folder))
        {
            StatusMessage = Strings.Databases_FolderEmpty;
        }
    }

    private async Task ChangeAsync(Func<ApplicationSettings, ApplicationSettings> change)
    {
        var result = await _settings.UpdateAsync(change).ConfigureAwait(true);

        // What was really stored, whatever was asked for.
        Schedule = _settings.Current.BackupSchedule;
        Kept = _settings.Current.BackupsKept;
        Folder = _backups.Folder;
        StatusMessage = result.IsSuccess ? string.Empty : OperationText.Describe(result, Strings.Settings_SaveFailed);
    }
}
