using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <summary>
/// Makes a copy of a Project ready on this computer: its files, its database, its settings, and what it does with
/// them once. For one with a file that describes it (CR-69) and for one without.
/// </summary>
internal sealed class ProjectRestoring(
    IProjectTools tools,
    IProjectBuilder builder,
    IProjectSettings settings,
    IDatabases databases,
    ISuppliedServiceControl services,
    IProjectConfigurationStore? configuration,
    IProjectFolder? folder)
{
    /// <summary>What there is to do in this folder, one way to each thing.</summary>
    public async Task<IReadOnlyList<Piece>> PiecesAsync(
        ProjectToolset toolset,
        IReadOnlyList<ProjectWork> pieces,
        CancellationToken cancellationToken)
    {
        if (folder is null)
        {
            return [.. pieces.Where(work => !work.IsOnlySaid).Select(work => new Piece(work, IsDone: false, CanRun: true))];
        }

        var chosen = new List<Piece>();

        // Several package managers may have left their lists. The first one whose program can be had is used.
        foreach (var ways in (await folder.LookAsync(toolset.Location, pieces, cancellationToken).ConfigureAwait(false))
            .Select((state, index) => (State: state, Index: index))
            .GroupBy(way => way.State.Work.Folder ?? $"{way.Index}"))
        {
            Piece? best = null;

            foreach (var (state, _) in ways)
            {
                var canRun = !state.Work.IsOnlySaid &&
                    (state.Work.Download is not null || await folder.HasProgramAsync(toolset, state.Work, cancellationToken).ConfigureAwait(false));
                var piece = new Piece(state.Work, state.IsDone, canRun);

                if (best is null || (!best.CanBeDone && piece.CanBeDone))
                {
                    best = piece;
                }
            }

            chosen.Add(best!);
        }

        return chosen;
    }

    /// <summary>
    /// The Packages whose programs are not here, and that something still to be done or the Project itself runs.
    /// </summary>
    public async Task<IReadOnlyList<PackageId>> MissingProgramsAsync(
        ProjectId project,
        ProjectTypeMarks? kind,
        IReadOnlyList<string> notMissed,
        CancellationToken cancellationToken)
    {
        if (folder is null || kind?.Restore is not { } restore ||
            (await tools.ForAsync(project, cancellationToken).ConfigureAwait(false)).Value is not { } toolset)
        {
            return [];
        }

        var missing = new List<PackageId>();

        foreach (var needed in restore.Runs)
        {
            if (!await folder.HasProgramAsync(toolset, new ProjectWork { Run = needed.Program, Anywhere = true }, cancellationToken).ConfigureAwait(false))
            {
                missing.Add(needed.By);
            }
        }

        missing.AddRange((await PiecesAsync(toolset, [.. restore.Files, .. restore.Finish], cancellationToken).ConfigureAwait(false))
            .Where(piece => piece is { IsDone: false, CanRun: false, Work: { Folder: { } given, By: not null, Instead: null } } && !notMissed.Contains(given))
            .Select(piece => piece.Work.By!.Value));

        return [.. missing.Distinct()];
    }

    /// <summary>Whether a command of the Project does the same as this work while it runs, and is on.</summary>
    public static bool IsStoodInFor(ProjectWork work, ProjectTypeMarks? kind, ProjectConfiguration? known) =>
        work.Instead is { } process &&
        (known?.Processes.FirstOrDefault(entry => entry.Id == process)?.IsOn
            ?? kind?.Processes.FirstOrDefault(entry => entry.Id == process)?.IsOn) == true;

    /// <summary>Whether its key is missing in a settings file that is there.</summary>
    public async Task<bool> LacksKeyAsync(string location, ProjectSettingsFile file, CancellationToken cancellationToken) =>
        file.Key is { } key &&
        string.IsNullOrWhiteSpace((await builder.ReadSettingsAsync(location, file, [key], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(key));

    /// <summary>The file its settings name as its database, when it is not there. Null otherwise.</summary>
    public async Task<string?> MissingFileDatabaseAsync(string location, ProjectSettingsFile file, CancellationToken cancellationToken) =>
        folder is not null && FileDatabaseOf(file, await SaidAsync(location, file, cancellationToken).ConfigureAwait(false)) is { } database &&
            !await folder.HasFileAsync(location, database, cancellationToken).ConfigureAwait(false)
                ? database
                : null;

    /// <summary>Everything the settings say about a database.</summary>
    public Task<IReadOnlyDictionary<string, string>> SaidAsync(string location, ProjectSettingsFile file, CancellationToken cancellationToken) =>
        builder.ReadSettingsAsync(
            location,
            file,
            [
                .. file.With.SelectMany(part => part.Values.Keys)
                    .Concat(file.FileDatabases.SelectMany(database => database.Values.Keys.Concat(database.Unless)))
                    .Distinct(),
            ],
            cancellationToken);

    public static string? FileDatabaseOf(ProjectSettingsFile file, IReadOnlyDictionary<string, string> said) =>
        file.FileDatabases.FirstOrDefault(database =>
            database.Values.All(value => said.GetValueOrDefault(value.Key) == value.Value) &&
            database.Unless.All(name => string.IsNullOrEmpty(said.GetValueOrDefault(name))))?.File;

    /// <summary>Why this must not go on, asked once it is among what is being done with Projects. Null when it may.</summary>
    public async Task<Problem?> RefusalAsync(IProjectActivity activity, Project project, IProjectJobHandle job, CancellationToken cancellationToken)
    {
        // Two of them would work in one folder. The oldest goes on, so of two that begin at the same moment one does.
        if (activity.Current.First(other => other.IsMaking && other.Project == project.Id).Id != job.Id)
        {
            return Problem.Error(ProblemCodes.ProjectBeingMade, project.Name);
        }

        // Making it was cut short, and nothing here would bring the rest. Prepared, it would pass for a whole one.
        return configuration is not null &&
            (await configuration.ReadAsync(project.Id, cancellationToken).ConfigureAwait(false)).Value is { IsUnfinished: true, IsPreparing: false }
                ? Problem.Error(ProblemCodes.ProjectUnfinished, project.Name)
                : null;
    }

    /// <summary>Takes back that it is being prepared. Of one that was removed meanwhile nothing is written again.</summary>
    public async Task EndAsync(IProjectOperations projects, ProjectId project)
    {
        if ((await projects.GetAsync(project, CancellationToken.None).ConfigureAwait(false)).IsSuccess)
        {
            await MarkAsync(project, isPreparing: false).ConfigureAwait(false);
        }
        else if (configuration is not null)
        {
            await configuration.RemoveAsync(project, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Writes down that it is being prepared, because DevServer can end before this is over (CR-88), or that it no
    /// longer is.
    /// </summary>
    public Task<OperationResult> MarkAsync(ProjectId project, bool isPreparing) =>
        ChangeAsync(project, known => known with { IsUnfinished = isPreparing, IsPreparing = isPreparing });

    private async Task<OperationResult> ChangeAsync(ProjectId project, Func<ProjectConfiguration, ProjectConfiguration> change)
    {
        if (configuration is null)
        {
            return OperationResult.Success();
        }

        // Not the caller's token: half of this would be worse than either.
        var read = await configuration.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);

        return read.Value is { } known
            ? await configuration.WriteAsync(change(known), CancellationToken.None).ConfigureAwait(false)
            : OperationResult.Failure([.. read.Problems]);
    }

    /// <returns>The database that was made, or an empty name when none was.</returns>
    public async Task<OperationResult<string>> RunAsync(
        Project project,
        ProjectTypeMarks? kind,
        RestorePlan plan,
        IProgress<BlueprintProgress>? progress,
        CancellationToken cancellationToken)
    {
        var restore = kind?.Restore;
        var found = await tools.ForAsync(project.Id, cancellationToken).ConfigureAwait(false);

        if (found.Value is not { } toolset)
        {
            return OperationResult<string>.Failure([.. found.Problems]);
        }

        // Asked before anything is written into it.
        var hasSettings = kind?.Settings is not { } file || await HasSettingsAsync(project.Location, file, plan, cancellationToken).ConfigureAwait(false);
        var files = await WorkAsync(
            toolset, await PiecesAsync(toolset, restore?.Files ?? [], cancellationToken).ConfigureAwait(false), BlueprintStage.Files, plan.Again, progress, cancellationToken).ConfigureAwait(false);

        if (!files.IsSuccess)
        {
            return Ended(files);
        }

        progress?.Report(new BlueprintProgress(BlueprintStage.Database));
        var kept = configuration is null ? null : (await configuration.ReadAsync(project.Id, cancellationToken).ConfigureAwait(false)).Value;
        var unfilled = kept?.UnfilledDatabase;
        var database = plan.WantsDatabase
            ? await DatabaseAsync(project, plan, unfilled, cancellationToken).ConfigureAwait(false)
            : OperationResult<Made>.Success(new Made(null, IsNew: false, IsMadeNow: false));

        if (database.Value is not { } own)
        {
            return Ended(database);
        }

        var isFilled = false;

        try
        {
            if (own is { IsMadeNow: true, Database: { } made })
            {
                await ChangeAsync(project.Id, known => known with { UnfilledDatabase = made.Name }).ConfigureAwait(false);
            }

            var filled = await FillAsync().ConfigureAwait(false);
            isFilled = filled.IsSuccess;

            return filled;
        }
        catch (OperationCanceledException)
        {
            return OperationResult<string>.Cancelled();
        }
        finally
        {
            // Its tables are made only in a database that is new, so one that did not get them does not stay. Where
            // it cannot be taken away it stays written down.
            if (isFilled ? own.IsNew : own.IsMadeNow && await TakeAwayAsync(own.Database!).ConfigureAwait(false))
            {
                await ChangeAsync(project.Id, known => known with { UnfilledDatabase = null }).ConfigureAwait(false);
            }
        }

        async Task<OperationResult<string>> FillAsync()
        {
            if (kind?.Settings is { } written && (!hasSettings ? plan.CanWriteSettings : !plan.LeavesSettings))
            {
                var result = await settings
                    .WriteAsync(project.Id, own.Database, hasSettings ? ProjectSettingsUse.Moved : ProjectSettingsUse.New, cancellationToken)
                    .ConfigureAwait(false);

                if (!result.IsSuccess)
                {
                    return Ended(result);
                }

                if (!hasSettings)
                {
                    await EnsureKeyLineAsync(written).ConfigureAwait(false);
                }
            }

            var hasFile = hasSettings || plan.CanWriteSettings;
            var needsKey = hasFile && (!hasSettings ||
                (kind?.Settings is { } keyed && await LacksKeyAsync(project.Location, keyed, cancellationToken).ConfigureAwait(false)));

            if (needsKey && hasSettings)
            {
                await EnsureKeyLineAsync(kind!.Settings!).ConfigureAwait(false);
            }

            var needsTables = own.IsNew || (hasFile && kind?.Settings is { } said &&
                await MissingFileDatabaseAsync(project.Location, said, cancellationToken).ConfigureAwait(false) is not null);
            var last = (restore?.Finish ?? []).Where(work => work.IsFor(own.Database?.Package) && !IsStoodInFor(work, kind, kept)).Where(work => work.When switch
            {
                WorkTime.NoKey => needsKey,
                WorkTime.NewDatabase => needsTables,
                _ => true,
            });
            var finished = await WorkAsync(
                toolset, await PiecesAsync(toolset, [.. last], cancellationToken).ConfigureAwait(false), BlueprintStage.Finishing, plan.Again, progress, cancellationToken).ConfigureAwait(false);

            if (!finished.IsSuccess)
            {
                return Ended(finished);
            }

            await NoteWhatIsElsewhereAsync().ConfigureAwait(false);

            return OperationResult<string>.Success(own.IsNew ? own.Database?.Name ?? string.Empty : string.Empty);
        }

        // What makes the key looks for the line to put it in.
        async Task EnsureKeyLineAsync(ProjectSettingsFile written)
        {
            if (written.Key is { } key &&
                !(await builder.ReadSettingsAsync(project.Location, written, [key], cancellationToken).ConfigureAwait(false)).ContainsKey(key))
            {
                await builder
                    .WriteSettingsAsync(project.Location, written, new Dictionary<string, string>(StringComparer.Ordinal) { [key] = string.Empty }, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        // Some keep their libraries in another folder than the usual one. It was made and is not there, so it is
        // somewhere else, and missing it for ever would be wrong.
        async Task NoteWhatIsElsewhereAsync()
        {
            if (folder is null)
            {
                return;
            }

            var elsewhere = (await PiecesAsync(toolset, [.. restore?.Files ?? [], .. restore?.Finish ?? []], cancellationToken).ConfigureAwait(false))
                .Where(piece => piece is { IsDone: false, CanRun: true, Work.Folder: not null })
                .Select(piece => piece.Work.Folder!)
                .ToList();

            if (elsewhere.Count > 0)
            {
                await ChangeAsync(project.Id, known => known with { NotMissed = [.. known.NotMissed.Union(elsewhere)] }).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Runs only what makes the tables of its database.</summary>
    public async Task<OperationResult> MakeTablesAsync(
        Project project, ProjectTypeMarks kind, IProgress<BlueprintProgress>? progress, CancellationToken cancellationToken)
    {
        var found = await tools.ForAsync(project.Id, cancellationToken).ConfigureAwait(false);

        if (found.Value is not { } toolset)
        {
            return OperationResult.Failure([.. found.Problems]);
        }

        IReadOnlyList<ProjectWork> making = [.. (kind.Restore?.Finish ?? []).Where(work => work.When == WorkTime.NewDatabase)];

        return await WorkAsync(
            toolset, await PiecesAsync(toolset, making, cancellationToken).ConfigureAwait(false), BlueprintStage.Finishing, again: false, progress, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OperationResult> WorkAsync(
        ProjectToolset toolset,
        IReadOnlyList<Piece> pieces,
        BlueprintStage stage,
        bool again,
        IProgress<BlueprintProgress>? progress,
        CancellationToken cancellationToken)
    {
        foreach (var piece in pieces.Where(piece => !piece.Work.IsOnlySaid && (!piece.IsDone || (again && piece.Work.Where is null))))
        {
            // One whose program the user has to bring is said, and does not keep the rest from being done.
            if (piece is { CanRun: false } && (piece.Work.Hint ?? piece.Work.Instead) is not null)
            {
                continue;
            }

            progress?.Report(new BlueprintProgress(stage));
            var result = await builder
                .WorkAsync(toolset, piece.Work, progress is null ? null : new Saying(stage, progress), cancellationToken)
                .ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                return result;
            }
        }

        return OperationResult.Success();
    }

    /// <summary>
    /// Whether its settings are the user's already. For one with a file that describes it they are only when they
    /// say something DevServer would write itself (CR-69).
    /// </summary>
    private async Task<bool> HasSettingsAsync(string location, ProjectSettingsFile file, RestorePlan plan, CancellationToken cancellationToken) =>
        plan.LeavesSettings && folder is not null
            ? await folder.HasContentAsync(location, file.File, cancellationToken).ConfigureAwait(false)
            : (await builder.ReadSettingsAsync(
                location,
                file,
                [.. file.Values.Keys.Concat(file.With.SelectMany(part => part.Values.Keys)).Concat(file.Secrets).Distinct()],
                cancellationToken).ConfigureAwait(false)).Count > 0;

    /// <summary>Its database, made when it is not there. One that is there is used as it is.</summary>
    private async Task<OperationResult<Made>> DatabaseAsync(Project project, RestorePlan plan, string? unfilled, CancellationToken cancellationToken)
    {
        foreach (var supplied in plan.Supplies)
        {
            if (await databases.ServerAsync(supplied.PackageId, supplied.Version, cancellationToken).ConfigureAwait(false) is not { } server)
            {
                continue;
            }

            if (!server.IsRunning)
            {
                var started = await services.StartAsync(supplied.PackageId, supplied.Version, cancellationToken).ConfigureAwait(false);

                if (!started.IsSuccess)
                {
                    return Ended(started);
                }
            }

            var there = await databases.ListAsync(server, cancellationToken).ConfigureAwait(false);

            if (there.Value is not { } names)
            {
                return Ended(there);
            }

            if ((plan.Database ?? unfilled) is { } name)
            {
                var own = new ProjectDatabase(supplied.PackageId, supplied.Version, name);

                if (names.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    return Done(own, isNew: string.Equals(name, unfilled, StringComparison.OrdinalIgnoreCase), isMadeNow: false);
                }

                cancellationToken.ThrowIfCancellationRequested();

                // Finished once it is begun, so that it is known to be there and is taken away again.
                var made = await databases.MakeAsync(server, name, CancellationToken.None).ConfigureAwait(false);

                return made.IsSuccess ? Done(own, isNew: true, isMadeNow: true) : Ended(made);
            }

            // One of its own. Another Project's is never shared.
            var created = await databases.CreateAsync(server, project.Name, cancellationToken).ConfigureAwait(false);

            return created.Value is { } fresh
                ? Done(new ProjectDatabase(supplied.PackageId, supplied.Version, fresh), isNew: true, isMadeNow: true)
                : Ended(created);
        }

        return OperationResult<Made>.Success(new Made(null, IsNew: false, IsMadeNow: false));

        static OperationResult<Made> Done(ProjectDatabase database, bool isNew, bool isMadeNow) =>
            OperationResult<Made>.Success(new Made(database, isNew, isMadeNow));

        static OperationResult<Made> Ended(OperationResult result) =>
            result.IsCancelled ? OperationResult<Made>.Cancelled() : OperationResult<Made>.Failure([.. result.Problems]);
    }

    private async Task<bool> TakeAwayAsync(ProjectDatabase database) =>
        await databases.ServerAsync(database.Package, database.Version, CancellationToken.None).ConfigureAwait(false) is { } server &&
        (await databases.RemoveAsync(server, database.Name, CancellationToken.None).ConfigureAwait(false)).IsSuccess;

    private static OperationResult<string> Ended(OperationResult result) => result.IsCancelled
        ? OperationResult<string>.Cancelled()
        : OperationResult<string>.Failure([.. result.Problems]);

    /// <param name="CanRun">Whether its program is here.</param>
    internal sealed record Piece(ProjectWork Work, bool IsDone, bool CanRun)
    {
        /// <summary>Whether it is possible at all: its program is here, or a Package brings it.</summary>
        public bool CanBeDone => CanRun || Work.By is not null;
    }

    /// <param name="IsNew">Whether it has nothing in it yet.</param>
    /// <param name="IsMadeNow">Whether it was not there before.</param>
    private sealed record Made(ProjectDatabase? Database, bool IsNew, bool IsMadeNow);

    private sealed class Saying(BlueprintStage stage, IProgress<BlueprintProgress> progress) : IProgress<string>
    {
        public void Report(string value) => progress.Report(new BlueprintProgress(stage, Detail: value));
    }
}

/// <summary>What is wanted for one Project.</summary>
internal sealed record RestorePlan
{
    /// <summary>What it runs on. The first that is a database server holds its database.</summary>
    public required IReadOnlyList<SuppliedPackage> Supplies { get; init; }

    public bool WantsDatabase { get; init; }

    /// <summary>The name of its database, or null for one of its own that is not there yet.</summary>
    public string? Database { get; init; }

    /// <summary>Whether a settings file that is there stays as it is.</summary>
    public bool LeavesSettings { get; init; }

    /// <summary>Whether there is something to make the settings file from.</summary>
    public bool CanWriteSettings { get; init; } = true;

    /// <summary>Whether to do again what looks done, where the kind always does it.</summary>
    public bool Again { get; init; }
}
