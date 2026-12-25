using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>Servers the user adds, and how the installed ones are signed in to (CR-109).</summary>
public sealed partial class DatabasesViewModel
{
    /// <summary>What is filled in about a server to add, or null.</summary>
    [ObservableProperty]
    private ConnectionForm? newConnection;

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task AddConnectionAsync()
    {
        var kinds = await _databases.KindsAsync().ConfigureAwait(true);
        StatusMessage = kinds.Count == 0 ? Strings.Databases_LoadFailed : string.Empty;
        NewConnection = kinds.Count == 0 ? null : new ConnectionForm(kinds, _connections.Current);
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task ChangeConnectionAsync(DatabaseServerItem? item)
    {
        if (item is not null)
        {
            item.Connecting = item.IsAdded
                ? new ConnectionForm(await _databases.KindsAsync().ConfigureAwait(true), _connections.Current, item)
                : new ConnectionForm(item);
        }
    }

    /// <summary>Installs what the chosen kind needs, where the user is, and leaves what is filled in.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task InstallKindAsync(ConnectionForm? form)
    {
        if (form is not { CanInstall: true, Kind.Kind: { } wanted })
        {
            return;
        }

        form.Failure = string.Empty;
        var refusal = await InstallAsync(wanted).ConfigureAwait(true);
        form.Renew(await _databases.KindsAsync().ConfigureAwait(true));
        form.Failure = refusal;

        // It can be a server of this computer as well, and belongs on the page.
        await RefreshAsync().ConfigureAwait(true);
    }

    /// <summary>Installs what a server on the page cannot be backed up without.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task InstallNeededAsync(DatabaseServerItem? item)
    {
        if (item is not { Needs: { } wanted })
        {
            return;
        }

        var refusal = await InstallAsync(wanted).ConfigureAwait(true);
        await RefreshAsync().ConfigureAwait(true);

        if (refusal.Length > 0 && Servers.FirstOrDefault(row => row.Title == item.Title) is { } now)
        {
            now.Failure = refusal;
        }
    }

    /// <returns>Why not, or empty when it is done or the user said no.</returns>
    private async Task<string> InstallAsync(DatabaseKind wanted)
    {
        var name = wanted.Programs.Length > 0 ? wanted.Programs : wanted.Name;
        IsBusy = true;
        Activity = Strings.Format(nameof(Strings.Fix_Install_Doing), name);

        try
        {
            var installed = await _installer.InstallAsync(
                [new WantedPackage(wanted.Needs ?? wanted.PackageId)],
                new Progress<InstallProgress>(progress =>
                {
                    // Reports arrive through a queue, and the last ones after the work is over.
                    if (IsBusy)
                    {
                        Activity = Fixes.Describe(progress);
                    }
                })).ConfigureAwait(true);

            return installed.IsSuccess || installed.IsCancelled ? string.Empty : OperationText.Describe(installed, Strings.Databases_Connection_InstallFailed);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "{Kind} could not be installed", name);
            return Strings.Databases_Connection_InstallFailed;
        }
        finally
        {
            Activity = string.Empty;
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ChooseSharedFolder(ConnectionForm? form)
    {
        if (form is not null && _dialogs.PickFolder(Strings.Databases_Connection_Folder, form.Folder) is { } chosen)
        {
            form.Folder = chosen;
        }
    }

    [RelayCommand]
    private void CloseConnection(ConnectionForm? form)
    {
        if (form == NewConnection)
        {
            NewConnection = null;
        }

        foreach (var server in Servers.Where(server => server.Connecting == form))
        {
            server.Connecting = null;
        }
    }

    /// <summary>Signs in first: a wrong password is best told while the user still has it in hand.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task SaveConnectionAsync(ConnectionForm? form)
    {
        if (form is not { IsComplete: true })
        {
            return;
        }

        // One that is stopped cannot be asked, and is not started for this.
        if (form is { IsAdded: false, Server.IsRunning: false })
        {
            await KeepAsync(form).ConfigureAwait(true);
            return;
        }

        IsBusy = true;
        form.Failure = string.Empty;
        Activity = Strings.Format(nameof(Strings.Databases_Connection_Trying), ProblemText.LeftToRight(form.Place));
        OperationResult tried;

        try
        {
            var connection = form.Connection();

            // Not on this thread: Windows looks for a computer that is not there for a long time.
            tried = connection.Folder.Length > 0 && !await Task.Run(() => _dialogs.FolderExists(connection.Folder)).ConfigureAwait(true)
                ? OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseFolderMissing, connection.Folder))
                : await _databases.TryAsync(connection, form.IsAdded ? null : form.Server).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "A connection could not be tried");
            tried = OperationResult.Failure();
        }
        finally
        {
            Activity = string.Empty;
            IsBusy = false;
        }

        if (tried.IsSuccess)
        {
            await KeepAsync(form).ConfigureAwait(true);
        }
        else
        {
            form.Failure = DatabaseText.Refused(tried, Strings.Databases_Connection_Failed);
        }
    }

    /// <summary>For a server that is switched off, or on a network this computer is not on now.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task SaveConnectionAnywayAsync(ConnectionForm? form) => form is { IsComplete: true } ? KeepAsync(form) : Task.CompletedTask;

    private async Task KeepAsync(ConnectionForm form)
    {
        var saved = await _connections.SaveAsync(form.Connection()).ConfigureAwait(true);

        if (!saved.IsSuccess)
        {
            form.Failure = OperationText.Describe(saved, Strings.Databases_Connection_SaveFailed);
            return;
        }

        CloseConnection(form);
        await RefreshAsync().ConfigureAwait(true);
    }

    /// <summary>An installed server is signed in to as after its installation again.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task ForgetConnectionAsync(ConnectionForm? form)
    {
        if (form is { CanForget: true, Server.Connection: { } connection })
        {
            var removed = await _connections.RemoveAsync(connection).ConfigureAwait(true);

            if (removed.IsSuccess)
            {
                CloseConnection(form);
                await RefreshAsync().ConfigureAwait(true);
            }
            else
            {
                form.Failure = OperationText.Describe(removed, Strings.Databases_Connection_SaveFailed);
            }
        }
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task RemoveConnectionAsync(DatabaseServerItem? item)
    {
        if (item is not { IsAdded: true, Server.Connection: { } connection } ||
            !_dialogs.Ask(new DialogContent(
                Strings.Format(nameof(Strings.Databases_Connection_Remove_Title), connection.Name),
                Strings.Databases_Connection_Remove_Message,
                Strings.Databases_Connection_Remove,
                Strings.Common_Cancel,
                IsDestructive: true)))
        {
            return;
        }

        var removed = await _connections.RemoveAsync(connection).ConfigureAwait(true);

        if (removed.IsSuccess)
        {
            await RefreshAsync().ConfigureAwait(true);
        }
        else
        {
            item.Failure = OperationText.Describe(removed, Strings.Databases_Connection_SaveFailed);
        }
    }
}
