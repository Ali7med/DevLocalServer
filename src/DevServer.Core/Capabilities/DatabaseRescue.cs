using System.Globalization;
using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Capabilities;

/// <inheritdoc />
public sealed class DatabaseRescue(
    IInstalledServices installed,
    IServiceOperations services,
    IDeclaredDatabaseSource declared,
    IDeclaredServiceSource declaredServices,
    IDatabases databases,
    IDatabaseCommands commands,
    IDatabaseBackups backups,
    IDatabaseBackupFiles backupFiles,
    IRescueFiles files,
    IFreePorts ports,
    ILogFiles logs,
    IPackageActivity activity,
    IRunningWork running,
    IJsonFileStore store,
    IAppPaths paths,
    IClock clock,
    ILogger<DatabaseRescue> log,
    IDatabaseConnections? connections = null) : IDatabaseRescue
{
    private const string PortValue = "port";
    private const int FirstPort = 42000;
    
    /// <summary>Two that look for a free port at the same moment find the same one, and one would read what is the other's.</summary>
    private const int PortSpread = 5000;

    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(1);

    private string MarksFile => Path.Combine(paths.DataDirectory, "unfinished-rescue.json");

    /// <inheritdoc />
    public async Task<bool> IsDamagedAsync(ServiceSubject service, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(service);

        var record = service.Installation;

        if (record.DataDirectory is not { } data || !files.Exists(data) || declared.Server(record, service.ConfigurationValues)?.Rescue is not { } rescue)
        {
            return false;
        }

        var said = (await logs.ReadAsync(logs.OfService(ServiceName.Derive(record.PackageId, record.Version)).Path, cancellationToken: cancellationToken)
            .ConfigureAwait(false))?.Lines ?? [];

        // Some keep their errors in a file of their own, where those of every start stand.
        if (LastWords.Began(said) is { } began)
        {
            var more = new List<string>();

            foreach (var file in (await logs.OfAsync(record, cancellationToken).ConfigureAwait(false)).Where(file => file.Kind == LogKind.Errors))
            {
                more.AddRange(LastWords.Since((await logs.ReadAsync(file.Path, cancellationToken: cancellationToken).ConfigureAwait(false))?.Lines ?? [], began));
            }

            said = [.. said, .. more];
        }

        return Says(said, rescue.Signs) && !Says(said, rescue.OtherReasons);
    }

    private static bool Says(IReadOnlyList<string> lines, IReadOnlyList<string> patterns) => patterns.Count > 0 &&
        new Regex(string.Join('|', patterns.Select(pattern => $"(?:{pattern})")), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Longest) is var any &&
        lines.Any(any.IsMatch);

    /// <inheritdoc />
    public async Task<OperationResult<DatabasesRescued>> RescueAsync(
        ServiceSubject service, IProgress<DatabaseRescueStage>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(service);

        var record = service.Installation;
        var title = $"{record.PackageId.Value} {record.Version}";

        if (record.DataDirectory is not { } data || !files.Exists(data) ||
            declared.Server(record, service.ConfigurationValues)?.Rescue is not { } rescue ||
            declaredServices.Service(record, service.ConfigurationValues) is not { } usual)
        {
            return Failed(Problem.Error(ProblemCodes.DatabaseRescueNothing, title));
        }

        // Two versions of one server can have the same files, and both must leave them alone.
        var sharing = (await installed.OfAsync(record.PackageId, cancellationToken).ConfigureAwait(false))
            .Where(entry => string.Equals(entry.Record.DataDirectory, data, StringComparison.OrdinalIgnoreCase)).ToArray();

        foreach (var other in sharing)
        {
            if ((await services.StatusAsync(other.Subject, cancellationToken).ConfigureAwait(false)).IsRunning)
            {
                return Failed(Problem.Error(ProblemCodes.DatabaseRescueInUse, other.Title));
            }
        }

        // The files twice, and what is saved of them.
        if (files.RoomFor(data) < files.SizeOf(data) * 3)
        {
            return Failed(Problem.Error(ProblemCodes.DatabaseRescueNoRoom, title));
        }

        var stamp = clock.UtcNow.LocalDateTime.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture);
        var place = $"{data} rescue {stamp}";
        var aside = $"{data} damaged {stamp}";

        using var work = running.Begin(RunningWorkKind.RestoreDatabase, title, cancellationToken: cancellationToken);
        var holds = sharing.Select(entry => activity.Hold(ServiceName.Derive(entry.Record.PackageId, entry.Record.Version))).ToList();

        try
        {
            progress?.Report(DatabaseRescueStage.Copying);
            var fresh = Path.Combine(place, "new");
            Directory.CreateDirectory(place);
            var made = await files.RunAsync(With(rescue.Make, DeclaredDatabaseRescue.DataPlaceholder, fresh), work.Token).ConfigureAwait(false);

            if (!made.IsSuccess)
            {
                return made.IsCancelled ? OperationResult<DatabasesRescued>.Cancelled() : OperationResult<DatabasesRescued>.Failure([.. made.Problems]);
            }

            progress?.Report(DatabaseRescueStage.Reading);
            var reading = new Reading(service, rescue, usual, data, place, fresh);
            await ReadAllAsync(reading, work.Token).ConfigureAwait(false);

            if (work.Token.IsCancellationRequested)
            {
                return OperationResult<DatabasesRescued>.Cancelled();
            }

            if (reading.Saved.Count == 0 && reading.Expected.Count > 0)
            {
                log.LogError("Nothing could be read out of the damaged files of {Server}", title);
                return Failed(Problem.Error(ProblemCodes.DatabaseRescueNothing, title));
            }

            // From here on the files are exchanged, and it is finished or undone.
            if (!work.Commit())
            {
                return OperationResult<DatabasesRescued>.Cancelled();
            }

            progress?.Report(DatabaseRescueStage.Filling);
            return await FillAsync(reading, aside, title, () => { holds.ForEach(hold => hold.Dispose()); holds.Clear(); }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return OperationResult<DatabasesRescued>.Cancelled();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogError(ex, "The databases of {Server} could not be rescued", title);
            return Failed(Problem.Error(ProblemCodes.DatabaseRescueUndone, title, ex.Message));
        }
        finally
        {
            holds.ForEach(hold => hold.Dispose());
            files.Delete(place);
        }
    }

    /// <summary>One try after the other, until every database was read whole.</summary>
    private async Task ReadAllAsync(Reading reading, CancellationToken cancellationToken)
    {
        foreach (var (name, folder) in files.DatabasesIn(reading.Data, reading.Rescue.Own))
        {
            reading.Expected[name] = folder;
        }

        foreach (var (number, attempt) in reading.Rescue.Attempts.Index())
        {
            var missing = reading.Expected.Keys.Where(name => !reading.Saved.TryGetValue(name, out var saved) || saved.LostTables.Count > 0).ToList();

            if (missing.Count == 0 && reading.Expected.Count > 0)
            {
                return;
            }

            cancellationToken.ThrowIfCancellationRequested();

            var copy = Path.Combine(reading.Place, "copy");
            await files.CopyAsync(attempt.Bring is null ? reading.Data : reading.Fresh, copy, cancellationToken).ConfigureAwait(false);
            files.Exchange(copy, attempt.Remove, attempt.Take, reading.Fresh);

            await using var bench = new Bench(this, reading, number, copy);

            if (!await bench.StartAsync(cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            log.LogInformation("The damaged files of {Package} open with {Arguments}", reading.Service.Installation.PackageId.Value, string.Join(' ', attempt.Arguments));

            foreach (var name in missing)
            {
                var read = attempt.Bring is null
                    ? await bench.ReadAsync(name, cancellationToken).ConfigureAwait(false)
                    : await bench.BringAsync(name, reading.Expected[name], cancellationToken).ConfigureAwait(false);

                // The one with the fewest tables lost, and of two alike the gentler one.
                if (read is not null && (!reading.Saved.TryGetValue(name, out var before) || read.LostTables.Count < before.LostTables.Count))
                {
                    reading.Saved[name] = read;
                }
            }
        }
    }

    private async Task<OperationResult<DatabasesRescued>> FillAsync(Reading reading, string aside, string title, Action release)
    {
        var record = reading.Service.Installation;
        var mark = new Mark(reading.Data, aside, record.PackageId.Value, record.Version);
        var kept = new List<Saved>();

        // Before anything is moved: whatever happens next, they are on the page with the other backups.
        foreach (var saved in reading.Saved.Values)
        {
            var file = backupFiles.PathFor(backups.Folder, record.PackageId, record.Version, saved.Database, clock.UtcNow, BackupReason.Rescued);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.Move(saved.File, file);
            kept.Add(saved with { File = file });
        }

        var marked = await store.WriteAsync(MarksFile, new List<Mark> { mark }, CancellationToken.None).ConfigureAwait(false);

        if (!marked.IsSuccess)
        {
            return OperationResult<DatabasesRescued>.Failure([.. marked.Problems]);
        }

        files.Move(reading.Data, aside);
        var problems = new List<Problem>();

        try
        {
            files.Move(reading.Fresh, reading.Data);
            release();

            var started = await services
                .StartAsync(new ServiceStartRequest { Subject = reading.Service, RequestedBy = ServiceRequester.Person }, CancellationToken.None)
                .ConfigureAwait(false);
            problems.AddRange(started.Problems.Where(problem => problem.Severity >= ProblemSeverity.Error));

            if (started.IsRunning && await databases.ServerAsync(record.PackageId, record.Version, CancellationToken.None).ConfigureAwait(false) is { } found &&
                declared.Server(record, reading.Service.ConfigurationValues, connection: null) is { } usual)
            {
                // The accounts are not brought back, and with them the password the user gave this application.
                var server = found with { Declared = usual, Connection = null };

                // New files can come with an example in them, and it can be called the same.
                var examples = (await databases.ListAsync(server, CancellationToken.None).ConfigureAwait(false)).Value ?? [];

                foreach (var saved in kept)
                {
                    if (examples.Contains(saved.Database, StringComparer.OrdinalIgnoreCase))
                    {
                        await databases.RemoveAsync(server, saved.Database, CancellationToken.None).ConfigureAwait(false);
                    }

                    var made = await databases.MakeLikeAsync(server, saved.Database, saved.File, CancellationToken.None).ConfigureAwait(false);
                    var loaded = made.IsSuccess
                        ? await databases.LoadAsync(server, saved.Database, saved.File, CancellationToken.None).ConfigureAwait(false)
                        : made;
                    problems.AddRange(loaded.Problems.Where(problem => problem.Severity >= ProblemSeverity.Error));
                }

                if (problems.Count == 0)
                {
                    await store.WriteAsync(MarksFile, new List<Mark>(), CancellationToken.None).ConfigureAwait(false);

                    if (found.Connection is { } connection && connections is not null)
                    {
                        // Whether it is saved by itself stays as the user said.
                        await connections.SaveAsync(connection with { User = usual.User, Password = string.Empty }, CancellationToken.None).ConfigureAwait(false);
                    }

                    var result = new DatabasesRescued(
                        [.. kept.Where(saved => saved.LostTables.Count == 0).Select(saved => saved.Database)],
                        [.. kept.Where(saved => saved.LostTables.Count > 0).Select(saved => new RescuedPart(saved.Database, saved.LostTables))],
                        [.. reading.Expected.Keys.Where(name => !reading.Saved.ContainsKey(name))],
                        aside)
                    {
                        WithoutExtras = kept.Any(saved => saved.LosesExtras),
                    };

                    log.LogInformation(
                        "The databases of {Server} were rescued: {Whole} whole, {Parts} in part, {Lost} not. The damaged files are in {Folder}",
                        title, result.Whole.Count, result.Parts.Count, result.Lost.Count, aside);

                    return OperationResult<DatabasesRescued>.Success(result);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogError(ex, "The new files of {Server} could not be filled", title);
        }

        await PutBackAsync(mark, reading.Service).ConfigureAwait(false);
        return OperationResult<DatabasesRescued>.Failure([Problem.Error(ProblemCodes.DatabaseRescueUndone, title), .. problems]);
    }

    /// <inheritdoc />
    public async Task UndoUnfinishedAsync(CancellationToken cancellationToken = default)
    {
        if ((await store.ReadAsync<List<Mark>>(MarksFile, cancellationToken).ConfigureAwait(false)).Value is not [var mark, ..] || !PackageId.TryCreate(mark.Package, out var package))
        {
            return;
        }

        log.LogWarning("A rescue of the databases of {Package} {Version} did not end. The damaged files are put back", mark.Package, mark.Version);
        var service = (await installed.OfAsync(package.Value, cancellationToken).ConfigureAwait(false)).FirstOrDefault(entry => entry.Record.Version == mark.Version);
        await PutBackAsync(mark, service?.Subject).ConfigureAwait(false);
    }

    private async Task PutBackAsync(Mark mark, ServiceSubject? service)
    {
        if (service is not null && (await services.StatusAsync(service, CancellationToken.None).ConfigureAwait(false)).IsRunning)
        {
            await services.StopAsync(service, CancellationToken.None).ConfigureAwait(false);
        }

        try
        {
            if (files.Exists(mark.Aside))
            {
                // What is at their place are the new ones, which hold nothing that is not among the backups.
                files.Delete(mark.Data);
                files.Move(mark.Aside, mark.Data);
            }

            await store.WriteAsync(MarksFile, new List<Mark>(), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The mark stays, and the next start tries again.
            log.LogError(ex, "The damaged files in {Aside} could not be put back", mark.Aside);
        }
    }

    private static DatabaseCommand With(DatabaseCommand command, string placeholder, string value) =>
        command with { Arguments = [.. command.Arguments.Select(argument => argument.Replace(placeholder, value, StringComparison.Ordinal))] };

    private static OperationResult<DatabasesRescued> Failed(Problem problem) => OperationResult<DatabasesRescued>.Failure(problem);

    /// <summary>Written down before the files are exchanged, and gone when it is over.</summary>
    internal sealed record Mark(string Data, string Aside, string Package, string Version);

    private sealed record Saved(string Database, string File, IReadOnlyList<string> LostTables, bool LosesExtras);

    private sealed record Reading(ServiceSubject Service, DeclaredDatabaseRescue Rescue, DeclaredService Usual, string Data, string Place, string Fresh)
    {
        /// <summary>The name of each database, and of its folder.</summary>
        public Dictionary<string, string> Expected { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, Saved> Saved { get; } = new(StringComparer.OrdinalIgnoreCase);

        public int Files { get; set; }
    }

    /// <summary>The server on a copy, for as long as one try takes.</summary>
    private sealed class Bench(DatabaseRescue rescue, Reading reading, int number, string copy) : IAsyncDisposable
    {
        private readonly DatabaseRescueAttempt _attempt = reading.Rescue.Attempts[number];
        private IRescueServer? _server;
        private DatabaseServer? _asked;

        public async Task<bool> StartAsync(CancellationToken cancellationToken)
        {
            if (_server is not null)
            {
                await _server.DisposeAsync().ConfigureAwait(false);
            }

            var record = reading.Service.Installation;
            var port = await rescue.Ports.NextAsync(FirstPort + Random.Shared.Next(PortSpread), cancellationToken: cancellationToken).ConfigureAwait(false);
            var values = new Dictionary<string, string>(reading.Service.ConfigurationValues, StringComparer.Ordinal)
            {
                [PortValue] = port.ToString(CultureInfo.InvariantCulture),
            };

            // The copy has the accounts it had, and new files have the one of an installation (CR-109).
            if ((_attempt.Bring is null ? rescue.Declared.Server(record, values) : rescue.Declared.Server(record, values, connection: null)) is not { } known)
            {
                return false;
            }

            _asked = new DatabaseServer { PackageId = record.PackageId, Version = record.Version, Name = record.PackageId.Value, IsRunning = true, Declared = known };
            _server = await rescue.Files.StartAsync(
                new DatabaseCommand(
                    reading.Usual.Executable,
                    [
                        .. reading.Usual.Arguments,
                        .. known.Rescue!.Arguments.Concat(_attempt.Arguments).Select(argument => argument.Replace(DeclaredDatabaseRescue.DataPlaceholder, copy, StringComparison.Ordinal)),
                    ]),
                reading.Usual.Environment, port, cancellationToken).ConfigureAwait(false);

            return _server is not null;
        }

        /// <summary>One database, and without the tables that cannot be read when there are such. Null when there is nothing of it.</summary>
        public async Task<Saved?> ReadAsync(string database, CancellationToken cancellationToken)
        {
            if (!await IsUpAsync(cancellationToken).ConfigureAwait(false) ||
                (await rescue.Known.ListAsync(_asked!, cancellationToken).ConfigureAwait(false)).Value?.Contains(database, StringComparer.OrdinalIgnoreCase) != true)
            {
                return null;
            }

            if (await SaveAsync(database, _asked!.Declared.Save, cancellationToken).ConfigureAwait(false) is { } whole)
            {
                return new Saved(database, whole, [], _attempt.LosesExtras);
            }

            // One table can end the whole server. So each is asked for alone, and the server is started again after it.
            if (!await IsUpAsync(cancellationToken).ConfigureAwait(false) || await TablesAsync(database, cancellationToken).ConfigureAwait(false) is not { Count: > 0 } tables)
            {
                return null;
            }

            var lost = new List<string>();

            foreach (var table in tables)
            {
                if (!await IsUpAsync(cancellationToken).ConfigureAwait(false))
                {
                    return null;
                }

                var alone = _asked!.Declared.Save with { Arguments = [.. _asked.Declared.Save.Arguments, table] };

                if (await SaveAsync(database, alone, cancellationToken).ConfigureAwait(false) is null)
                {
                    lost.Add(table);
                }
            }

            return lost.Count == tables.Count || !await IsUpAsync(cancellationToken).ConfigureAwait(false) ||
                await SaveAsync(database, Without(_asked!.Declared.Save, lost), cancellationToken).ConfigureAwait(false) is not { } part
                ? null
                : new Saved(database, part, lost, _attempt.LosesExtras);
        }

        /// <summary>One database on new files, whose tables are brought in one by one.</summary>
        public async Task<Saved?> BringAsync(string database, string folder, CancellationToken cancellationToken)
        {
            if (!await IsUpAsync(cancellationToken).ConfigureAwait(false) ||
                (await rescue.Known.ListAsync(_asked!, cancellationToken).ConfigureAwait(false)).Value is not { } there ||
                (!there.Contains(database, StringComparer.OrdinalIgnoreCase) &&
                    !(await rescue.Known.MakeAsync(_asked!, database, cancellationToken).ConfigureAwait(false)).IsSuccess))
            {
                return null;
            }

            var from = Path.Combine(reading.Data, folder);
            var tables = rescue.Files.TablesIn(from, _attempt.TableFile);
            rescue.Files.CopyFiles(from, Path.Combine(copy, folder));

            var lost = new List<string>();

            foreach (var table in tables)
            {
                if (!await IsUpAsync(cancellationToken).ConfigureAwait(false))
                {
                    return null;
                }

                // Of the server as it is now: after it ended it has another port.
                var command = _asked!.Declared.Rescue!.Attempts[number].Bring!;
                var bring = DatabaseRescue.With(DatabaseRescue.With(command, DeclaredDatabaseServer.DatabasePlaceholder, database), DeclaredDatabaseRescue.TablePlaceholder, table);

                if (!await AskAsync(bring, cancellationToken).ConfigureAwait(false))
                {
                    lost.Add(table);
                }
            }

            return (tables.Count > 0 && lost.Count == tables.Count) || !await IsUpAsync(cancellationToken).ConfigureAwait(false) ||
                await SaveAsync(database, Without(_asked!.Declared.Save, lost), cancellationToken).ConfigureAwait(false) is not { } saved
                ? null
                : new Saved(database, saved, lost, _attempt.LosesExtras);
        }

        private DatabaseCommand Without(DatabaseCommand save, List<string> lost) => save with
        {
            Arguments =
            [
                .. save.Arguments.SkipLast(1),
                .. lost.Select(table => reading.Rescue.Without.Replace(DeclaredDatabaseRescue.TablePlaceholder, table, StringComparison.Ordinal)),
                save.Arguments[^1],
            ],
        };

        private async Task<bool> IsUpAsync(CancellationToken cancellationToken) =>
            _server is { IsRunning: true } || await StartAsync(cancellationToken).ConfigureAwait(false);

        private async Task<IReadOnlyList<string>> TablesAsync(string database, CancellationToken cancellationToken) =>
            (await rescue.Commands.RunAsync(
                new DatabaseCommandRequest(
                    DatabaseRescue.With(_asked!.Declared.Rescue!.Tables, DeclaredDatabaseServer.DatabasePlaceholder, database), _asked.Declared.Environment),
                cancellationToken).ConfigureAwait(false)).Value?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];

        /// <summary>As long as it takes: a table can be large, and a question that is answered at once has a limit.</summary>
        private async Task<bool> AskAsync(DatabaseCommand command, CancellationToken cancellationToken) =>
            (await rescue.Commands.SaveAsync(
                new DatabaseCommandRequest(command, _asked!.Declared.Environment), NextFile(), cancellationToken: cancellationToken).ConfigureAwait(false)).IsSuccess;

        private async Task<string?> SaveAsync(string database, DatabaseCommand save, CancellationToken cancellationToken)
        {
            var file = NextFile();
            var saved = await rescue.Known
                .SaveAsync(_asked! with { Declared = _asked.Declared with { Save = save } }, database, file, cancellationToken).ConfigureAwait(false);

            return saved.IsSuccess ? file : null;
        }

        private string NextFile() => Path.Combine(reading.Place, "saved", string.Create(CultureInfo.InvariantCulture, $"{reading.Files++}.sql.gz"));

        public ValueTask DisposeAsync() => _server?.DisposeAsync() ?? ValueTask.CompletedTask;
    }

    // What the server on the copy is worked with.
    private IRescueFiles Files => files;

    private IFreePorts Ports => ports;

    private IDeclaredDatabaseSource Declared => declared;

    private IDatabases Known => databases;

    private IDatabaseCommands Commands => commands;
}
