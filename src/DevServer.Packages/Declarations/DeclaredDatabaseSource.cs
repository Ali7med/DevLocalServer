using System.Globalization;
using System.IO;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Packages.Declarations;

/// <summary>The <c>databases</c> part of a declaration (`17` §3.12, CR-65).</summary>
public sealed record DatabasesDeclaration
{
    public required string User { get; init; }

    /// <summary>The Package that brings the programs whose place begins with <c>{programs}</c>, or null.</summary>
    public PackageId? Programs { get; init; }

    /// <summary>Whether a database is there as soon as something is written into it.</summary>
    public bool MakesItself { get; init; }

    /// <summary>The kind of file it saves a database to, or null for text.</summary>
    public DatabaseFormat? Format { get; init; }

    /// <summary>What is needed to sign in as somebody else, and elsewhere (CR-109).</summary>
    public DatabaseConnectDeclaration? Connect { get; init; }

    public IReadOnlyList<string> Own { get; init; } = [];

    public IReadOnlyDictionary<string, string> Environment { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    public required DatabaseProgram List { get; init; }

    public required DatabaseProgram Create { get; init; }

    public DatabaseProgram? Describe { get; init; }

    public IReadOnlyList<DatabaseProgram> CreateAs { get; init; } = [];

    public required DatabaseProgram Remove { get; init; }

    public required DatabaseProgram Save { get; init; }

    public required DatabaseProgram Load { get; init; }

    public DatabaseProgram? Content { get; init; }

    public DatabaseProgram? Ready { get; init; }

    public DatabaseImportDeclaration? Import { get; init; }

    /// <summary>How they are brought back out of damaged files (CR-108).</summary>
    public DatabaseRescueDeclaration? Rescue { get; init; }

    /// <summary>Those that work on one database, and so have to say where its name goes.</summary>
    internal IReadOnlyList<DatabaseProgram> OfOne =>
        [Create, Remove, Save, Load, .. CreateAs, .. new[] { Describe, Content, Import?.Program }.OfType<DatabaseProgram>()];
}

/// <summary>How the programs sign in with an account the user gave.</summary>
/// <param name="Port">Where such a server usually is, or zero where a connection cannot be added.</param>
/// <param name="Password">The setting of the environment they read the password from. On a command line every program could read it.</param>
/// <param name="Change">Arguments that others take the place of then.</param>
public sealed record DatabaseConnectDeclaration(int Port, string Password, IReadOnlyDictionary<string, IReadOnlyList<string>> Change)
{
    /// <summary>For a server somebody else installs: how its address is written, with <c>{host}</c> and <c>{port}</c>.</summary>
    public string? Address { get; init; }

    /// <summary>For such a one on this computer: the account that lets it into a folder, whichever it runs as.</summary>
    public string? Account { get; init; }

    /// <summary>For such a one: what brings the programs.</summary>
    public string? Programs { get; init; }

    /// <summary>Arguments that others take the place of when the user says that the way is encrypted, or null when nobody has to say so.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? Encrypted { get; init; }

    /// <summary>Arguments that others take the place of for an added server, whoever signs in.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? Elsewhere { get; init; }

    public IReadOnlyList<string> Changed(IReadOnlyList<string> arguments) => Changed(arguments, Change);

    public static IReadOnlyList<string> Changed(IReadOnlyList<string> arguments, IReadOnlyDictionary<string, IReadOnlyList<string>>? change) =>
        change is null ? arguments : [.. arguments.SelectMany(argument => change.TryGetValue(argument, out var others) ? others : [argument])];

    /// <summary>The environment with the password in it.</summary>
    public IReadOnlyDictionary<string, string> With(IReadOnlyDictionary<string, string> environment, string password) =>
        password.Length == 0 ? environment : new Dictionary<string, string>(environment, StringComparer.Ordinal) { [Password] = password };
}

/// <summary>How databases are brought back out of damaged files.</summary>
public sealed record DatabaseRescueDeclaration(
    IReadOnlyList<string> Signs,
    IReadOnlyList<string> OtherReasons,
    IReadOnlyList<string> Arguments,
    DatabaseProgram Make,
    IReadOnlyList<string> Own,
    DatabaseProgram Tables,
    string Without,
    IReadOnlyList<DatabaseRescueWay> Attempts)
{
    public DeclaredDatabaseRescue For(Func<DatabaseProgram, DatabaseCommand> resolve, Func<string, string> fill) => new()
    {
        Signs = Signs,
        OtherReasons = OtherReasons,
        Arguments = [.. Arguments.Select(fill)],
        Make = resolve(Make),
        Own = Own,
        Tables = resolve(Tables),
        Without = Without,
        Attempts =
        [
            .. Attempts.Select(way => new DatabaseRescueAttempt
            {
                Arguments = way.Arguments,
                Remove = way.Remove,
                Take = way.Take,
                Bring = way.Bring is { } bring ? resolve(bring) : null,
                TableFile = way.TableFile,
                LosesExtras = way.LosesExtras,
            }),
        ],
    };
}

/// <summary>One way to open them.</summary>
public sealed record DatabaseRescueWay(
    IReadOnlyList<string> Arguments, IReadOnlyList<string> Remove, IReadOnlyList<string> Take, DatabaseProgram? Bring, string TableFile, bool LosesExtras);

/// <summary>How a file that was made elsewhere is read into one database.</summary>
/// <param name="Syntax">Words out of <see cref="DatabaseTextSyntax"/>.</param>
public sealed record DatabaseImportDeclaration(DatabaseProgram Program, IReadOnlyList<string> Syntax)
{
    /// <summary>Patterns for statements that are not for one database.</summary>
    public IReadOnlyList<string> LeaveOut { get; init; } = [];

    /// <summary>Patterns for statements about accounts, their rights or the whole server.</summary>
    public IReadOnlyList<string> Accounts { get; init; } = [];

    /// <summary>Patterns for statements that end with their line.</summary>
    public IReadOnlyList<string> Lines { get; init; } = [];

    /// <summary>Patterns for statements that write into the database they name.</summary>
    public IReadOnlyList<string> Naming { get; init; } = [];

    /// <summary>Patterns for statements that lines of data follow.</summary>
    public IReadOnlyList<string> DataAfter { get; init; } = [];

    /// <summary>Patterns for statements of which one part is left out.</summary>
    public IReadOnlyList<string> Cut { get; init; } = [];

    /// <summary>Patterns for words that may stand nowhere.</summary>
    public IReadOnlyList<string> Refuse { get; init; } = [];

    /// <summary>Patterns for statements that are refused.</summary>
    public IReadOnlyList<string> RefuseStart { get; init; } = [];

    /// <summary>Lines the program is given before the file.</summary>
    public IReadOnlyList<string> Before { get; init; } = [];

    /// <summary>Lines the program is given after the file.</summary>
    public IReadOnlyList<string> After { get; init; } = [];

    /// <summary>How files begin that are not text.</summary>
    public IReadOnlyList<string> OtherFormats { get; init; } = [];

    /// <summary>Those that are tried on the start of a statement.</summary>
    internal IEnumerable<string> Starts => LeaveOut.Concat(Accounts).Concat(Lines).Concat(Naming).Concat(DataAfter).Concat(Cut).Concat(RefuseStart);

    /// <summary>What it says, for a program that can be run.</summary>
    public DeclaredDatabaseImport For(DatabaseCommand program) => new()
    {
        Program = program,
        Syntax = Syntax.Aggregate(DatabaseTextSyntax.None, (all, word) => all | SyntaxOf(word) ?? all),
        LeaveOut = LeaveOut,
        Accounts = Accounts,
        Lines = Lines,
        Naming = Naming,
        DataAfter = DataAfter,
        Cut = Cut,
        Refuse = Refuse,
        RefuseStart = RefuseStart,
        Before = Before,
        After = After,
        OtherFormats = OtherFormats,
    };

    /// <summary>What a word means, or null for one that means nothing.</summary>
    internal static DatabaseTextSyntax? SyntaxOf(string word) =>
        Enum.GetValues<DatabaseTextSyntax>().Where(value => value != DatabaseTextSyntax.None)
            .Select(value => (DatabaseTextSyntax?)value)
            .FirstOrDefault(value => string.Equals(value.ToString(), word, StringComparison.OrdinalIgnoreCase));
}

/// <param name="Executable">Relative to the installation.</param>
/// <param name="Arguments">
/// With <c>{host}</c>, <c>{port}</c>, <c>{user}</c> and <c>{database}</c>, and in <c>createAs</c> the names <c>describe</c> writes.
/// </param>
public sealed record DatabaseProgram(string Executable, IReadOnlyList<string> Arguments);

/// <summary>Turns the declared programs into ones that can be run.</summary>
public sealed class DeclaredDatabaseSource : IDeclaredDatabaseSource
{
    internal const string PortPlaceholder = "{port}";

    internal const string HostPlaceholder = "{host}";

    internal const string UserPlaceholder = "{user}";

    private readonly PackageCatalogProvider _provider;
    private readonly IServiceEndpointSource _endpoints;

    private readonly DeclaredOutsideServers? _outside;

    private readonly IDatabaseConnections? _connections;

    public DeclaredDatabaseSource(
        PackageCatalogProvider provider, IServiceEndpointSource endpoints, DeclaredOutsideServers? outside = null, IDatabaseConnections? connections = null)
    {
        _connections = connections;
        _outside = outside;
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(endpoints);

        _provider = provider;
        _endpoints = endpoints;
    }

    /// <inheritdoc />
    public DeclaredDatabaseServer? Server(
        InstallationRecord record,
        IReadOnlyDictionary<string, string> configurationValues)
    {
        ArgumentNullException.ThrowIfNull(record);

        var usual = Server(record, configurationValues, connection: null);
        var saved = usual is null ? null : _connections?.Current.FirstOrDefault(connection =>
            !connection.IsAdded && connection.PackageId == record.PackageId &&
            string.Equals(connection.Id, usual.Folder ?? record.Version, StringComparison.OrdinalIgnoreCase));

        return saved is null ? usual : Server(record, configurationValues, saved);
    }

    /// <inheritdoc />
    public DeclaredDatabaseServer? Elsewhere(DatabaseConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        // Where the programs are a Package of their own, no server has to be installed here to reach one somewhere else.
        return _provider.IsLoaded && _provider.Current.Find(connection.PackageId).Value is { Databases: { Programs: not null } databases } declaration
            ? Describe(declaration, databases, record: null, connection.Port, connection)
            : _outside?.Databases(connection);
    }

    /// <inheritdoc />
    public IReadOnlyList<DatabaseKind> Kinds() =>
    [
        .. (_provider.IsLoaded ? _provider.Current.Declarations : [])
            .Where(declaration => declaration.Databases?.Connect is not null)
            .OrderBy(declaration => declaration.Name, StringComparer.Ordinal)
            .Select(declaration => new DatabaseKind(
                declaration.Id, declaration.Name, declaration.Databases!.Connect!.Port, declaration.Databases.User)
            {
                Needs = declaration.Databases.Programs,
                Programs = declaration.Databases.Programs is { } programs ? _provider.Current.Find(programs).Value?.Name ?? programs.Value : string.Empty,
                OffersEncryption = declaration.Databases.Connect.Encrypted is not null,
            }),
        .. _outside?.Kinds() ?? [],
    ];

    /// <inheritdoc />
    public DeclaredDatabaseServer? Server(
        InstallationRecord record,
        IReadOnlyDictionary<string, string> configurationValues,
        DatabaseConnection? connection)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (record.Outside is not null)
        {
            return _outside?.Databases(record, connection);
        }

        if (!_provider.IsLoaded ||
            _provider.Current.Find(record.PackageId).Value is not { Databases: { } databases } declaration ||
            _endpoints.Endpoints(record.PackageId, configurationValues) is not [{ } endpoint, ..])
        {
            return null;
        }

        return Describe(declaration, databases, record, endpoint.Port, connection);
    }

    /// <param name="record">The installation with the programs, or null when they are all somewhere else.</param>
    private static DeclaredDatabaseServer Describe(
        PackageDeclaration declaration, DatabasesDeclaration databases, InstallationRecord? record, int usualPort, DatabaseConnection? connection)
    {
        var root = record?.InstallRoot ?? string.Empty;
        var isAdded = connection is { IsAdded: true };
        var number = isAdded ? connection!.Port : usualPort;
        var port = number.ToString(CultureInfo.InvariantCulture);
        var host = isAdded ? connection!.Host : DeclaredDatabaseServer.Here;
        var user = connection is { User.Length: > 0 } ? connection.User : databases.User;

        // Nothing is changed for whoever only said something else about the server, such as when it is saved.
        var signsIn = isAdded || (connection is not null && (user != databases.User || connection.Password.Length > 0));
        var connect = signsIn && user.Length > 0 ? databases.Connect : null;
        var encrypted = connection is { IsEncrypted: true } ? databases.Connect?.Encrypted : null;

        // Some servers cannot read what the next line of them wrote, and their folder ends with the line.
        string? FolderOf(InstallationRecord? installed) => installed?.DataDirectory is not { } folder ? null
            : declaration.Operations.Values.SelectMany(steps => steps)
                .SelectMany(step => step switch { DefineServiceStep service => service.Arguments, EnsureDirectoryStep made => [made.Path], _ => [] })
                .Any(argument => argument.Contains($"/{{{DeclaredValueSource.LinePlaceholder}}}", StringComparison.Ordinal))
                ? Path.Combine(folder, DeclaredValueSource.LineOf(declaration, installed.Version))
                : folder;

        DatabaseCommand Resolve(DatabaseProgram program) => new(
            IsPlaced(program.Executable) ? Path.Combine(root, program.Executable.Replace('/', Path.DirectorySeparatorChar)) : program.Executable,
            [.. DatabaseConnectDeclaration.Changed(connect?.Changed(program.Arguments) ?? program.Arguments, encrypted).Select(Fill)]);

        string Fill(string argument) => argument
            .Replace(PortPlaceholder, port, StringComparison.Ordinal)
            .Replace(HostPlaceholder, host, StringComparison.Ordinal)
            .Replace(UserPlaceholder, user, StringComparison.Ordinal)
            .Replace(DeclaredSiteSource.RootPrefix, root.Replace('\\', '/') + "/", StringComparison.Ordinal);

        return new DeclaredDatabaseServer
        {
            User = user,
            Host = host,
            Port = number,
            Programs = databases.Programs,
            MakesItself = databases.MakesItself,
            IsOpen = databases.User.Length == 0,
            Format = databases.Format,
            Folder = isAdded ? null : FolderOf(record),
            Own = databases.Own,
            Environment = connect?.With(databases.Environment, connection!.Password) ?? databases.Environment,
            List = Resolve(databases.List),
            Create = Resolve(databases.Create),
            Describe = databases.Describe is { } describe ? Resolve(describe) : null,
            CreateAs = [.. databases.CreateAs.Select(Resolve)],
            Remove = Resolve(databases.Remove),
            Save = Resolve(databases.Save),
            Load = Resolve(databases.Load),
            Content = databases.Content is { } content ? Resolve(content) : null,
            // It changes settings of the whole server, which is somebody's own.
            Ready = databases.Ready is { } ready && !isAdded ? Resolve(ready) : null,
            Import = databases.Import is { } import ? import.For(Resolve(import.Program)) : null,
            Rescue = isAdded ? null : databases.Rescue?.For(Resolve, Fill),
        };
    }

    /// <summary>Whether a program is inside the installation: neither this application itself nor of another Package.</summary>
    internal static bool IsPlaced(string executable) =>
        !executable.StartsWith(DeclaredDatabaseServer.OwnMark) && !executable.StartsWith(DeclaredDatabaseServer.ProgramsPlaceholder, StringComparison.Ordinal);
}
