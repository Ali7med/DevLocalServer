using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>Making, importing, opening, exporting and deleting databases, and the work that outlives its page.</summary>
public sealed partial class DatabasesViewModel
{
    private const string PlainText = "sql";

    private bool _isLeft;

    // ----- the page and the work --------------------------------------------------------------

    /// <summary>What the page read when it came on the screen, or null before. Not the command: that waits while there is work.</summary>
    internal Task? Reading { get; private set; }

    /// <summary>The page is on the screen.</summary>
    public Task ShownAsync() => Reading = ShowAsync();

    private async Task ShowAsync()
    {
        _isLeft = false;
        _jobs.Changed += OnJobsChanged;
        Job = _jobs.Current;

        // Also while something is being done: whoever comes back wants to see it, and the list with it.
        await RefreshAsync().ConfigureAwait(true);
        ShowLast();
    }

    /// <summary>The page was left. What it began goes on, and the next page says how it ended.</summary>
    public void Left()
    {
        _isLeft = true;
        _jobs.Changed -= OnJobsChanged;
    }

    private async void OnJobsChanged(object? sender, EventArgs e)
    {
        Job = _jobs.Current;

        // Busy means that this page asked for it, and says how it ended itself.
        if (Job is null && !IsBusy)
        {
            await RefreshAsync().ConfigureAwait(true);
            ShowLast();
        }
    }

    [RelayCommand]
    private void StopJob() => Job?.Stop();

    /// <summary>Does something about one database, reads again, and says beside it how it went.</summary>
    private async Task OnAsync(DatabaseJob job, Func<DatabaseJob, Task<OperationResult>> work, string done, string failed)
    {
        IsBusy = true;
        StatusMessage = string.Empty;
        Job = job;

        try
        {
            await _jobs.RunAsync(job, work, done, failed).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Work on the database {Database} did not complete", job.Database);
        }
        finally
        {
            Job = _jobs.Current;
            IsBusy = false;
        }

        if (!_isLeft)
        {
            await RefreshAsync().ConfigureAwait(true);
            ShowLast();
        }
    }

    private async Task RefreshAsync()
    {
        IsBusy = true;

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

    /// <summary>Says how the last work ended: on the row of the database, or of its server when the database is not there.</summary>
    private void ShowLast()
    {
        // Whoever stopped it knows.
        if (_jobs.TakeLast() is not { Result: not { IsCancelled: true } } last)
        {
            return;
        }

        var server = Servers.FirstOrDefault(row => row.Title == last.Server);
        var row = server?.Databases.FirstOrDefault(item => string.Equals(item.Name, last.Database, StringComparison.OrdinalIgnoreCase));

        if (last.Result is { IsSuccess: true })
        {
            var notice = string.Join(' ', last.Result.Problems.Select(ProblemText.Describe).Prepend(last.Done));

            if (row is not null)
            {
                row.Notice = notice;
            }

            return;
        }

        var reason = last.Result is null ? last.Failed : DatabaseText.Describe(last.Result, last.Failed);

        if (row is not null)
        {
            row.Failure = reason;
        }
        else if (server is not null)
        {
            server.Failure = reason;
        }
        else
        {
            StatusMessage = reason;
        }
    }

    // ----- a new database, and a file ---------------------------------------------------------

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private static void NewDatabase(DatabaseServerItem? item)
    {
        if (item is { CanCreate: true })
        {
            item.Form = new DatabaseForm(item, file: null);
        }
    }

    /// <summary>Asks for the file first: it is what the user has in hand, and it suggests the name.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void ImportFile(DatabaseServerItem? item)
    {
        if (item is { CanImport: true } && PickImport(item.Server) is { } file)
        {
            item.Form = new DatabaseForm(item, file);
        }
    }

    [RelayCommand]
    private void ChooseOtherFile(DatabaseForm? form)
    {
        if (form is not null && PickImport(form.Server) is { } file)
        {
            form.File = file;
        }
    }

    [RelayCommand]
    private void CloseForm(DatabaseForm? form)
    {
        foreach (var server in Servers.Where(server => server.Form == form))
        {
            server.Form = null;
        }
    }

    private string? PickImport(DatabaseServer server) => _dialogs.PickFile(
        Strings.Databases_Import_Title,
        server.Declared.Format is { } format ? FilterOf(format, nameof(Strings.Databases_Import_OwnFilter)) : Strings.Databases_Import_Filter);

    private static string FilterOf(DatabaseFormat format, string name) => Strings.Format(name, format.Extension);

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task SubmitAsync(DatabaseForm? form)
    {
        if (form is not { IsComplete: true } || Servers.FirstOrDefault(server => server.Form == form) is not { } server)
        {
            return;
        }

        if (!form.IsImport)
        {
            await OnAsync(
                new DatabaseJob(server.Title, form.Name, Strings.Format(nameof(Strings.Databases_Creating), form.Name)),
                async _ => Closing(form, await _databases.MakeAsync(form.Server, form.Name).ConfigureAwait(true)),
                Strings.Databases_Created,
                Strings.Databases_CreateFailed).ConfigureAwait(true);
        }
        else if (form.Target.Name is { } there)
        {
            await ImportIntoAsync(server, there, form.File, form).ConfigureAwait(true);
        }
        else
        {
            await ImportAsync(server, new DatabaseImport(form.File, form.Name, DatabaseImportMode.New), form).ConfigureAwait(true);
        }
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task ImportIntoAsync(DatabaseItem? item) =>
        item is not null && PickImport(item.Server.Server) is { } file ? ImportIntoAsync(item.Server, item.Name, file, form: null) : Task.CompletedTask;

    /// <summary>Into a database that is there. What is in it is only touched after the user said how.</summary>
    private async Task ImportIntoAsync(DatabaseServerItem server, string database, string file, DatabaseForm? form)
    {
        IsBusy = true;
        OperationResult<bool> empty;

        try
        {
            empty = await _databases.IsEmptyAsync(server.Server, database).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
        }

        if (!empty.IsSuccess)
        {
            server.Failure = empty.Problems.Count > 0 ? ProblemText.Describe(empty.Problems[0]) : Strings.Databases_LoadFailed;
            return;
        }

        DatabaseImportMode? mode = empty.Value
            ? DatabaseImportMode.Add
            : _dialogs.Choose(new DialogContent(
                Strings.Format(nameof(Strings.Databases_Import_Ask_Title), database),
                Strings.Format(nameof(Strings.Databases_Import_Ask_Message), database) + server.Careful,
                Strings.Databases_Import_Replace,
                Strings.Common_Cancel,
                IsDestructive: false,
                AlternativeLabel: server.Server.Declared.Format is null ? Strings.Databases_Import_Add : null)).Answer switch
            {
                DialogAnswer.Confirmed => DatabaseImportMode.Replace,
                DialogAnswer.Alternative => DatabaseImportMode.Add,
                _ => null,
            };

        if (mode is { } chosen)
        {
            await ImportAsync(server, new DatabaseImport(file, database, chosen), form).ConfigureAwait(true);
        }
    }

    private Task ImportAsync(DatabaseServerItem server, DatabaseImport import, DatabaseForm? form) => OnAsync(
        new DatabaseJob(
            server.Title, import.Database, Strings.Format(nameof(Strings.Databases_Import_Importing), import.Database, SizeText.Of(0), "…"), canStop: true),
        async job => Closing(
            form,
            await _backups.ImportAsync(server.Server, import, new Progress<DatabaseImportProgress>(job.Show), job.Token).ConfigureAwait(true)),
        Strings.Databases_ImportDone,
        Strings.Databases_ImportFailed);

    /// <summary>A form is over once it was done. After a failure it is still there with what was filled in.</summary>
    private OperationResult Closing(DatabaseForm? form, OperationResult result)
    {
        if (result.IsSuccess)
        {
            CloseForm(form);
        }

        return result;
    }

    // ----- one database -----------------------------------------------------------------------

    /// <summary>Opens a database in a page that manages it, as Services opens its server.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task OpenDatabaseAsync(DatabaseOpening? opening)
    {
        if (opening is null)
        {
            return;
        }

        var (item, tool) = opening;
        var server = item.Server.Server;
        IsBusy = true;
        item.Failure = string.Empty;
        Activity = Strings.Format(nameof(Strings.Databases_Opening), tool.Name);

        try
        {
            var subject = (await _installed.OfAsync(server.PackageId).ConfigureAwait(true))
                .FirstOrDefault(entry => entry.Record.Version == server.Version)?.Subject;
            var opened = subject is null ? null : await _tools.OpenAsync(tool.PackageId, subject, item.Name).ConfigureAwait(true);

            if (opened?.Value is { } page)
            {
                _dialogs.OpenPage(page);
            }
            else
            {
                item.Failure = opened is { Problems: [var problem, ..] } ? ProblemText.Describe(problem) : Strings.Databases_OpenFailed;
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "{Tool} could not be opened on {Database}", tool.Name, item.Name);
            item.Failure = Strings.Databases_OpenFailed;
        }
        finally
        {
            Activity = string.Empty;
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task ExportAsync(DatabaseItem? item)
    {
        var format = item?.Server.Server.Declared.Format;

        if (item is null ||
            _dialogs.PickNewFile(
                Strings.Format(nameof(Strings.Databases_Export_Title), item.Name),
                format is null ? Strings.Databases_Export_Filter : FilterOf(format, nameof(Strings.Databases_Export_OwnFilter)),
                format is null ? $"{item.Name}.sql.gz" : $"{item.Name}.{format.Extension}",
                format?.Extension ?? PlainText) is not { } file)
        {
            return Task.CompletedTask;
        }

        return OnAsync(
            new DatabaseJob(item.Server.Title, item.Name, Strings.Format(nameof(Strings.Databases_Exporting), item.Name), canStop: true),
            job => _backups.ExportAsync(item.Server.Server, item.Name, file, job.Token),
            Strings.Format(nameof(Strings.Databases_ExportDone), ProblemText.LeftToRight(file)),
            Strings.Databases_ExportFailed);
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task DeleteDatabaseAsync(DatabaseItem? item)
    {
        if (item is null)
        {
            return;
        }

        var message = Strings.Format(nameof(Strings.Databases_Drop_Message), item.Name, item.Server.Title);
        IsBusy = true;

        try
        {
            // The projects here use the servers of this computer.
            var users = item.Server.IsAdded ? [] : await _projects.UsersAsync(item.Server.Server, item.Name).ConfigureAwait(true);

            if (users.Count > 0)
            {
                message += Environment.NewLine + Environment.NewLine +
                    Strings.Format(nameof(Strings.Databases_Drop_Used), string.Join(", ", users.Select(project => project.Name)));
            }
        }
        catch (Exception ex)
        {
            // Without knowing who uses it, this is not asked: the question would leave out the one thing it is for.
            _log.LogError(ex, "The projects that use {Database} could not be read", item.Name);
            item.Failure = Strings.Databases_DropFailed;
            return;
        }
        finally
        {
            IsBusy = false;
        }

        if (_dialogs.Ask(new DialogContent(
            Strings.Format(nameof(Strings.Databases_Drop_Title), item.Name),
            message + item.Server.Careful,
            Strings.Databases_Drop_Confirm,
            Strings.Common_Cancel,
            IsDestructive: true)))
        {
            await OnAsync(
                new DatabaseJob(item.Server.Title, item.Name, Strings.Format(nameof(Strings.Databases_Dropping), item.Name)),
                async _ => await _backups.DeleteDatabaseAsync(item.Server.Server, item.Name).ConfigureAwait(true),
                Strings.Databases_Dropped,
                Strings.Databases_DropFailed).ConfigureAwait(true);
        }
    }
}
