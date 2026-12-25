using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Packages.Declarations;

/// <summary>Reads the shipped list of Project kinds (CR-26).</summary>
public sealed class DeclaredProjectTypes : IProjectTypeSource
{
    private const string Origin = "ProjectTypes.json";

    /// <summary>Two hours. Longer than any step takes, and still an end.</summary>
    private const int LongestMinutes = 120;

    private static readonly IReadOnlyDictionary<string, string> NoValues =
        new Dictionary<string, string>(StringComparer.Ordinal);

    private readonly IDeclarationSource _content;

    public DeclaredProjectTypes(IDeclarationSource content)
    {
        ArgumentNullException.ThrowIfNull(content);

        _content = content;
    }

    /// <inheritdoc />
    public async Task<OperationResult<IReadOnlyList<ProjectTypeMarks>>> ReadAsync(CancellationToken cancellationToken = default)
    {
        var content = await _content.ReadProjectTypesAsync(cancellationToken).ConfigureAwait(false);

        return content is null
            ? Refused("missing")
            : Parse(content);
    }

    public static OperationResult<IReadOnlyList<ProjectTypeMarks>> Parse(string content)
    {
        TypesDocument? document;

        try
        {
            document = JsonSerializer.Deserialize<TypesDocument>(content, JsonSerializerOptions.Web);
        }
        catch (JsonException ex)
        {
            return Refused(ex.Message);
        }

        var types = new List<ProjectTypeMarks>();

        foreach (var entry in document?.Types ?? [])
        {
            IReadOnlyList<string> all = entry.All ?? [];
            IReadOnlyList<string> any = entry.Any ?? [];
            var files = all.Concat(any).Concat(entry.Requires is { } required ? [required.File] : []);

            // An entry with no condition would fit every folder and hide everything after it.
            if (!ProjectType.TryCreate(entry.Id, out var type) ||
                string.IsNullOrWhiteSpace(entry.Name) ||
                (all.Count == 0 && any.Count == 0 && entry.Requires is null) ||
                entry.Requires is { Package: null or "" } ||
                !files.All(IsInsideTheProject) ||
                !TryReadPackages(entry.Needs, out var needs) ||
                !TryReadPackages(entry.Uses, out var uses) ||
                !TryReadSettings(entry.Settings, out var settings) ||
                !TryReadRecipe(entry.Create, out var recipe) ||
                !TryReadRestore(entry.Restore, out var restore) ||
                !TryReadLogs(entry.Logs, settings, out var logs) ||
                !TryReadProcesses(entry.Processes, out var processes) ||

                // One that nobody can turn on would leave what it stands for unsaid for ever.
                (restore ?? recipe?.Restore) is { } brought && brought.Files.Concat(brought.Finish)
                    .Any(work => work.Instead is { } instead && processes.All(process => process.Id != instead)))
            {
                return Refused(entry.Id ?? "?");
            }

            types.Add(new ProjectTypeMarks
            {
                Type = type.Value,
                Name = entry.Name,
                All = all,
                Any = any,
                Requires = entry.Requires,
                Needs = needs,
                Uses = uses,
                Settings = settings,
                Create = recipe,
                Restore = restore,
                Logs = logs,
                Processes = processes,
                IsApp = entry.App,
                Environment = entry.Environment ?? NoValues,
            });
        }

        return types.Count > 0
            ? OperationResult<IReadOnlyList<ProjectTypeMarks>>.Success(types)
            : Refused("empty");
    }

    private static bool TryReadSettings(SettingsEntry? entry, out ProjectSettingsFile? settings)
    {
        settings = null;

        if (entry is null)
        {
            return true;
        }

        var with = new List<PackageSettings>();

        foreach (var part in entry.With ?? [])
        {
            if (!TryReadPackages(part.Packages is null ? [] : [part.Packages], out var packages) || packages.Count == 0)
            {
                return false;
            }

            PackageId? runtime = null;

            if (part.Module is { } module && (string.IsNullOrEmpty(module.Name) || !PackageId.TryCreate(module.Package, out runtime)))
            {
                return false;
            }

            with.Add(new PackageSettings(packages[0], part.Values ?? NoValues)
            {
                Same = part.Same ?? NoValues,
                UsualPort = part.UsualPort,
                Module = runtime is { } needed ? new NeededModule(needed, part.Module!.Name!) : null,
            });
        }

        var databases = (entry.FileDatabases ?? [])
            .Select(database => new ProjectFileDatabase(database.Values ?? NoValues, database.Unless ?? [], database.File ?? string.Empty))
            .ToList();

        if (!IsInsideTheProject(entry.File) ||

            // One without a condition would be taken for every Project's.
            databases.Any(database => database.Values.Count == 0 || !IsInsideTheProject(database.File)) ||
            (entry.From is not null && !IsInsideTheProject(entry.From)) ||
            !Enum.TryParse<ProjectSettingsFormat>(entry.Format, ignoreCase: true, out var format))
        {
            return false;
        }

        settings = new ProjectSettingsFile
        {
            File = entry.File!,
            From = entry.From,
            Format = format,
            Values = entry.Values ?? NoValues,
            Moved = entry.Moved ?? NoValues,
            Secrets = entry.Secrets ?? [],
            Without = entry.Without ?? NoValues,
            Key = entry.Key,
            FileDatabases = databases,
            With = with,
        };

        return true;
    }

    private static bool TryReadProcesses(IReadOnlyList<ProcessEntry>? entries, out IReadOnlyList<ProjectProcessMark> processes)
    {
        var read = new List<ProjectProcessMark>();
        processes = read;

        foreach (var entry in entries ?? [])
        {
            // The identifier becomes part of a file's name.
            if (string.IsNullOrEmpty(entry.Id) || !entry.Id.All(letter => char.IsAsciiLetterLower(letter) || letter == '-') ||
                string.IsNullOrWhiteSpace(entry.Command) ||
                (entry.When is { } when && !IsInsideTheProject(when.File)))
            {
                return false;
            }

            read.Add(new ProjectProcessMark(entry.Id, entry.Command, entry.On, entry.When));
        }

        return true;
    }

    private static bool TryReadRecipe(CreateEntry? entry, out ProjectRecipe? recipe)
    {
        recipe = null;

        if (entry is null)
        {
            return true;
        }

        if (!TryReadPackages(entry.Needs, out var needs) ||
            !TryReadWork(entry.Fetch, out var fetch) || fetch.Count == 0 ||

            // Its database is made after its files, so nothing before that can depend on one.
            fetch.Any(work => work.With is not null) ||
            !TryReadWork(entry.Finish, out var finish) ||
            !TryReadRestore(entry.Restore, out var restore))
        {
            return false;
        }

        recipe = new ProjectRecipe
        {
            Needs = needs,
            Fetch = fetch,
            Finish = finish,
            Restore = restore,
        };
        return true;
    }

    private static bool TryReadRestore(RestoreEntry? entry, out ProjectRestore? restore)
    {
        restore = null;

        if (entry is null)
        {
            return true;
        }

        var runs = new List<NeededProgram>();

        foreach (var needed in entry.Runs ?? [])
        {
            if (!IsProgram(needed.Program) || !PackageId.TryCreate(needed.By, out var by))
            {
                return false;
            }

            runs.Add(new NeededProgram(needed.Program!, by.Value));
        }

        if (!TryReadWork(entry.Files, out var files, mayOnlySay: true) || !TryReadWork(entry.Finish, out var last))
        {
            return false;
        }

        restore = new ProjectRestore(files, last) { Runs = runs };
        return true;
    }

    /// <summary>A name in a folder of the Project. Only the name may hold a star.</summary>
    private static bool TryReadLogs(IReadOnlyList<LogEntry>? entries, ProjectSettingsFile? settings, out IReadOnlyList<ProjectLogMark> logs)
    {
        logs = [.. (entries ?? []).Select(entry => new ProjectLogMark(entry.File ?? string.Empty, entry.Needs ?? [], entry.Off ?? []))];

        return logs.All(log => IsInsideTheProject(log.File) && !log.File.EndsWith('/') &&
            !log.File[..(log.File.LastIndexOf('/') + 1)].Contains('*') &&

            // What has to be on is written in the settings file, and only one kind of file has switches.
            (log.Needs.Count == 0 || settings is { Format: ProjectSettingsFormat.Defines }));
    }

    private static bool IsProgram(string? name) => name is { Length: > 0 } && name.All(char.IsAsciiLetterOrDigit);

    private static bool TryReadWork(IReadOnlyList<WorkEntry>? entries, out IReadOnlyList<ProjectWork> pieces, bool mayOnlySay = false)
    {
        var read = new List<ProjectWork>();
        pieces = read;

        foreach (var entry in entries ?? [])
        {
            if (!TryReadWork(entry, mayOnlySay, out var work))
            {
                return false;
            }

            read.Add(work!);
        }

        return true;
    }

    /// <summary>
    /// One or the other: a program known by its plain name, or an archive over HTTPS. Neither only where it may
    /// say no more than what has to be there.
    /// </summary>
    private static bool TryReadWork(WorkEntry? entry, bool mayOnlySay, out ProjectWork? work)
    {
        work = null;
        PackageId? by = null;

        if (entry is null || (entry.Run is not null && entry.Download is not null) || entry.Strip < 0 ||
            (entry.Run is null && entry.Download is null && (!mayOnlySay || entry.Gives is not { Count: > 0 })) ||
            (entry.Run is not null && !IsProgram(entry.Run)) ||
            entry.Gives?.All(IsInsideTheProject) == false ||
            (entry.Where is { } place && (place.Any?.All(IsInsideTheProject) == false || (place.File is not null && !IsInsideTheProject(place.File)))) ||
            entry.Places?.All(where => !string.IsNullOrEmpty(where.Folder) && IsInsideTheProject(where.Relative)) == false ||
            (entry.By is not null && !PackageId.TryCreate(entry.By, out by)) ||
            !TryReadTime(entry.When, out var when) ||
            !TryReadPackages(entry.With is { Count: > 0 } named ? [named] : [], out var with) ||
            entry.Minutes is < 0 or > LongestMinutes ||
            (entry.Makes is { } makes && (entry.Run is null || makes.IndexOfAny(['/', '\\']) >= 0 || !IsInsideTheProject(makes))) ||
            !IsSecure(entry.Download, out var download) || !IsSecure(entry.Checksum, out var checksum))
        {
            return false;
        }

        work = new ProjectWork
        {
            Run = entry.Run,
            Arguments = entry.Arguments ?? [],
            Download = download,
            Checksum = checksum,
            Strip = entry.Strip,
            When = when,
            Makes = entry.Makes,
            With = entry.With is null ? null : with.SelectMany(group => group).ToArray(),
            Patience = entry.Minutes > 0 ? TimeSpan.FromMinutes(entry.Minutes) : null,
            Where = entry.Where is { } known
                ? new ProjectWorkPlace { Any = known.Any ?? [], File = known.File, Lists = known.Lists ?? [], Named = known.Named }
                : null,
            Gives = entry.Gives ?? [],
            By = by,
            Anywhere = entry.Anywhere,
            Places = [.. (entry.Places ?? []).Select(where => new UsualPlace(where.Folder!, where.Relative!))],
            Hint = entry.Hint,
            Instead = entry.Instead,
        };

        return true;
    }

    private static bool TryReadTime(string? text, out WorkTime when)
    {
        when = WorkTime.Always;
        return text is null || Enum.TryParse(text, ignoreCase: true, out when);
    }

    private static bool IsSecure(string? address, out Uri? uri)
    {
        uri = null;
        return address is null || (Uri.TryCreate(address, UriKind.Absolute, out uri) && uri.Scheme == Uri.UriSchemeHttps);
    }

    private static bool TryReadPackages(
        IReadOnlyList<IReadOnlyList<string>>? declared,
        out IReadOnlyList<IReadOnlyList<PackageId>> groups)
    {
        var read = new List<IReadOnlyList<PackageId>>();
        groups = read;

        foreach (var group in declared ?? [])
        {
            var packages = new List<PackageId>();

            foreach (var name in group)
            {
                if (!PackageId.TryCreate(name, out var package))
                {
                    return false;
                }

                packages.Add(package.Value);
            }

            // A need nothing can meet would leave every such Project waiting for it.
            if (packages.Count == 0)
            {
                return false;
            }

            read.Add(packages);
        }

        return true;
    }

    private static bool IsInsideTheProject(string? file) =>
        !string.IsNullOrWhiteSpace(file) && file[0] is not ('/' or '\\') && !file.Contains(':', StringComparison.Ordinal) &&
        !file.Split('/', '\\').Contains("..", StringComparer.Ordinal);

    private static OperationResult<IReadOnlyList<ProjectTypeMarks>> Refused(string detail) =>
        OperationResult<IReadOnlyList<ProjectTypeMarks>>.Failure(
            Problem.Error(ProblemCodes.ProjectTypesUnreadable, Origin, detail));

    private sealed record TypesDocument(IReadOnlyList<TypeEntry>? Types);

    private sealed record TypeEntry(
        string? Id,
        string? Name,
        IReadOnlyList<string>? All,
        IReadOnlyList<string>? Any,
        RequiredPackage? Requires,
        IReadOnlyList<IReadOnlyList<string>>? Needs,
        IReadOnlyList<IReadOnlyList<string>>? Uses,
        SettingsEntry? Settings,
        CreateEntry? Create,
        RestoreEntry? Restore,
        IReadOnlyList<LogEntry>? Logs,
        IReadOnlyList<ProcessEntry>? Processes,
        IReadOnlyDictionary<string, string>? Environment,
        bool App);

    private sealed record ProcessEntry(string? Id, string? Command, bool On, ProjectProcessCondition? When);

    private sealed record SettingsEntry(
        string? File,
        string? From,
        string? Format,
        IReadOnlyDictionary<string, string>? Values,
        IReadOnlyDictionary<string, string>? Moved,
        IReadOnlyList<string>? Secrets,
        IReadOnlyDictionary<string, string>? Without,
        string? Key,
        IReadOnlyList<FileDatabaseEntry>? FileDatabases,
        IReadOnlyList<PackageSettingsEntry>? With);

    private sealed record FileDatabaseEntry(IReadOnlyDictionary<string, string>? Values, IReadOnlyList<string>? Unless, string? File);

    private sealed record PackageSettingsEntry(
        IReadOnlyList<string>? Packages,
        IReadOnlyDictionary<string, string>? Values,
        IReadOnlyDictionary<string, string>? Same,
        int? UsualPort,
        ModuleDocument? Module);

    private sealed record ModuleDocument(string? Package, string? Name);

    private sealed record LogEntry(string? File, IReadOnlyList<string>? Needs, IReadOnlyList<string>? Off);

    private sealed record CreateEntry(
        IReadOnlyList<IReadOnlyList<string>>? Needs,
        IReadOnlyList<WorkEntry>? Fetch,
        IReadOnlyList<WorkEntry>? Finish,
        RestoreEntry? Restore);

    private sealed record RestoreEntry(IReadOnlyList<RunsEntry>? Runs, IReadOnlyList<WorkEntry>? Files, IReadOnlyList<WorkEntry>? Finish);

    private sealed record RunsEntry(string? Program, string? By);

    private sealed record PlaceEntry(string? File, IReadOnlyList<string>? Any, IReadOnlyList<string>? Lists, string? Named);

    private sealed record FolderEntry(string? Folder, string? Relative);

    private sealed record WorkEntry(
        string? Run,
        IReadOnlyList<string>? Arguments,
        string? Download,
        string? Checksum,
        int Strip,
        string? When,
        string? Makes,
        IReadOnlyList<string>? With,
        int Minutes,
        PlaceEntry? Where,
        IReadOnlyList<string>? Gives,
        string? By,
        bool Anywhere,
        IReadOnlyList<FolderEntry>? Places,
        string? Hint,
        string? Instead);
}
