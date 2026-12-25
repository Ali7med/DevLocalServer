using System.Text.RegularExpressions;
using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>What a database Package says about working with the databases inside it (CR-65).</summary>
public interface IDeclaredDatabaseSource
{
    /// <summary>
    /// The programs of this installation, or null when the Package holds no databases. They sign in as the user said
    /// (CR-109), or as after an installation.
    /// </summary>
    DeclaredDatabaseServer? Server(InstallationRecord record, IReadOnlyDictionary<string, string> configurationValues);

    /// <summary>
    /// The same, signing in as this connection says and no other, or as after an installation when it is null. For an
    /// added connection the server is the one it names, and the programs are those of the installation.
    /// </summary>
    DeclaredDatabaseServer? Server(
        InstallationRecord record, IReadOnlyDictionary<string, string> configurationValues, DatabaseConnection? connection);

    /// <summary>
    /// The programs for an added server whose kind needs nothing of an installed server, or null for every other kind and
    /// when there are no such programs.
    /// </summary>
    DeclaredDatabaseServer? Elsewhere(DatabaseConnection connection);

    /// <summary>Every kind of server a connection can be added for. Whether a Package is installed is not known here.</summary>
    IReadOnlyList<DatabaseKind> Kinds();
}

/// <summary>How to work with the databases of one installation.</summary>
public sealed record DeclaredDatabaseServer
{
    /// <summary>Stands in an argument where the name of the database goes.</summary>
    public const string DatabasePlaceholder = "{database}";

    /// <summary>
    /// Stands in an argument of <see cref="Save"/> and <see cref="Load"/> where the path of a file goes, for a server that
    /// writes and reads it itself. Without it the program writes to its output and reads its input.
    /// </summary>
    public const string FilePlaceholder = "{file}";

    /// <summary>Stands at the start of a program that comes with <see cref="Programs"/>.</summary>
    public const string ProgramsPlaceholder = "{programs}/";

    /// <summary>
    /// Begins the name of a program that this application is itself, for a server without a client of its own. It begins
    /// a setting of <see cref="Environment"/> too that is for this application and not for a program.
    /// </summary>
    public const char OwnMark = '@';

    /// <summary>The setting with the password for a program that reads it from a file.</summary>
    public const string SecretSetting = "@secret";

    /// <summary>Stands in an argument where the path of that file goes.</summary>
    public const string SecretPlaceholder = "{secret}";

    /// <summary>The Package that brings some of the programs, or null when they are all the server's own.</summary>
    public PackageId? Programs { get; init; }

    /// <summary>Whether it asks nobody who they are after an installation, and so a user is only given where there is one.</summary>
    public bool IsOpen { get; init; }

    /// <summary>
    /// Whether a database is there as soon as something is written into it. <see cref="Create"/> is then only for finding
    /// out whether an account may do that.
    /// </summary>
    public bool MakesItself { get; init; }

    /// <summary>The same with the programs of that Package at their place.</summary>
    public DeclaredDatabaseServer WithPrograms(string folder)
    {
        return this with { Save = Placed(Save), Load = Placed(Load) };

        DatabaseCommand Placed(DatabaseCommand command) => command.Executable.StartsWith(ProgramsPlaceholder, StringComparison.Ordinal)
            ? command with { Executable = Path.Combine(folder, command.Executable[ProgramsPlaceholder.Length..].Replace('/', Path.DirectorySeparatorChar)) }
            : command;
    }

    /// <summary>The account the programs use. It has no password on a fresh installation.</summary>
    public required string User { get; init; }

    public required int Port { get; init; }

    /// <summary>The computer it is on. Another one than this only for a connection the user added (CR-109).</summary>
    public string Host { get; init; } = Here;

    /// <summary>This computer.</summary>
    public const string Here = "127.0.0.1";

    /// <summary>What a program connects to, for a server that is not reached at a port of this computer (CR-107).</summary>
    public string? Address { get; init; }

    /// <summary>The account of Windows the server runs as, when that is not the user's.</summary>
    public string? Account { get; init; }

    /// <summary>The folder both can open, for a server on another computer that writes its files itself (CR-109).</summary>
    public string? Exchange { get; init; }

    /// <summary>The kind of file it saves a database to, or null for text.</summary>
    public DatabaseFormat? Format { get; init; }

    /// <summary>The databases the server keeps for itself. Never listed, saved or removed.</summary>
    public required IReadOnlyList<string> Own { get; init; }

    /// <summary>Settings of the programs that only their environment can carry.</summary>
    public IReadOnlyDictionary<string, string> Environment { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Writes one name on each line.</summary>
    public required DatabaseCommand List { get; init; }

    /// <summary>
    /// Where it keeps the databases. Another installed version that keeps them in the same place has the same ones.
    /// </summary>
    public string? Folder { get; init; }

    public required DatabaseCommand Create { get; init; }

    /// <summary>Writes what a database was made with as <c>name=value</c> lines, or null when the Package does not say how.</summary>
    public DatabaseCommand? Describe { get; init; }

    /// <summary>
    /// Ways to make a database with what <see cref="Describe"/> wrote, where <c>{name}</c> stands for a
    /// value. The first whose values are all known is the one to use.
    /// </summary>
    public IReadOnlyList<DatabaseCommand> CreateAs { get; init; } = [];

    public required DatabaseCommand Remove { get; init; }

    /// <summary>
    /// Makes the server ready for <see cref="Load"/> and for a file from elsewhere, or null when it needs nothing.
    /// </summary>
    public DatabaseCommand? Ready { get; init; }

    /// <summary>Writes everything in one database as text.</summary>
    public required DatabaseCommand Save { get; init; }

    /// <summary>Reads what <see cref="Save"/> wrote.</summary>
    public required DatabaseCommand Load { get; init; }

    /// <summary>Writes the name of everything in a database, one on each line, or null when the Package does not say how.</summary>
    public DatabaseCommand? Content { get; init; }

    /// <summary>How a file that was made elsewhere is read, or null when the Package does not say how.</summary>
    public DeclaredDatabaseImport? Import { get; init; }

    /// <summary>How its databases are brought back when its files are damaged, or null when the Package does not say how (CR-108).</summary>
    public DeclaredDatabaseRescue? Rescue { get; init; }
}

/// <summary>
/// How a file made by another server, or by another person, is read into one database. Unlike a backup it can name
/// databases of its own, and can hold commands for the program that reads it.
/// </summary>
public sealed record DeclaredDatabaseImport
{
    /// <summary>The group of a pattern that holds the name of a database.</summary>
    public const string DatabaseGroup = "database";

    /// <summary>The group of a pattern that holds what is cut out of a statement.</summary>
    public const string CutGroup = "cut";

    /// <summary>Stands in <see cref="Before"/> and <see cref="After"/> for the same word, which nobody can guess.</summary>
    public const string RandomPlaceholder = "{random}";

    /// <summary>
    /// How every pattern here is read. Its time grows with the length of the statement and no faster, whatever a stranger
    /// wrote into the file.
    /// </summary>
    public const RegexOptions PatternOptions =
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline | RegexOptions.NonBacktracking;

    public required DatabaseCommand Program { get; init; }

    /// <summary>What has to be known of the language to see where a statement ends.</summary>
    public DatabaseTextSyntax Syntax { get; init; }

    /// <summary>
    /// Statements that are not for one database, such as one that makes a database or goes to another. They are left out,
    /// and <see cref="DatabaseGroup"/> says which database they name.
    /// </summary>
    public IReadOnlyList<string> LeaveOut { get; init; } = [];

    /// <summary>
    /// Statements about accounts, their rights or the whole server. They are left out as well, and the user is told.
    /// </summary>
    public IReadOnlyList<string> Accounts { get; init; } = [];

    /// <summary>Statements that end with their line, whatever else ends one. They are left out like the others.</summary>
    public IReadOnlyList<string> Lines { get; init; } = [];

    /// <summary>Statements that write into the database they name themselves, wherever the rest goes.</summary>
    public IReadOnlyList<string> Naming { get; init; } = [];

    /// <summary>Statements after which come lines of data, up to one with <c>\.</c> alone.</summary>
    public IReadOnlyList<string> DataAfter { get; init; } = [];

    /// <summary>
    /// How a statement begins of which one part is left out, named by <see cref="CutGroup"/>: an account that is not
    /// known here. Tried on the statement as it is in the file, with its comments.
    /// </summary>
    public IReadOnlyList<string> Cut { get; init; } = [];

    /// <summary>
    /// What may stand nowhere in a statement, because it reaches out of the database. Tried on all of its words, without
    /// what is in quotes.
    /// </summary>
    public IReadOnlyList<string> Refuse { get; init; } = [];

    /// <summary>How a statement begins that is refused, tried like the others on its start with what is in quotes.</summary>
    public IReadOnlyList<string> RefuseStart { get; init; } = [];

    /// <summary>Lines that the program is given before the file, so that nothing in it is a command for the program.</summary>
    public IReadOnlyList<string> Before { get; init; } = [];

    /// <summary>Lines that the program is given after the file.</summary>
    public IReadOnlyList<string> After { get; init; } = [];

    /// <summary>How the server's own formats begin, which are not text and are read by another program.</summary>
    public IReadOnlyList<string> OtherFormats { get; init; } = [];
}

/// <summary>What differs between the languages of the servers in how text, names and comments are written.</summary>
[Flags]
public enum DatabaseTextSyntax
{
    None = 0,

    /// <summary>In quoted text a backslash takes the next character along.</summary>
    Backslash = 1,

    /// <summary>It does so only in text that begins with an E before its quote.</summary>
    EscapeText = 2,

    /// <summary>
    /// A comment also begins with <c>#</c>, <c>--</c> begins one only before a space, and only a line feed ends it.
    /// </summary>
    Hash = 4,

    /// <summary>What is between <c>/*!</c> and <c>*/</c> is a statement and no comment.</summary>
    Conditional = 8,

    /// <summary>A line with DELIMITER changes what ends a statement.</summary>
    Delimiter = 16,

    /// <summary>Text can stand between two marks such as <c>$$</c> and <c>$body$</c>.</summary>
    Dollar = 32,

    /// <summary>A comment can hold another one.</summary>
    Nested = 64,
}

/// <summary>How databases are brought back out of damaged files.</summary>
public sealed record DeclaredDatabaseRescue
{
    /// <summary>Stands in an argument where the folder with the files goes.</summary>
    public const string DataPlaceholder = "{data}";

    /// <summary>Stands in an argument where the name of a table goes.</summary>
    public const string TablePlaceholder = "{table}";

    /// <summary>What a server says whose files are damaged.</summary>
    public required IReadOnlyList<string> Signs { get; init; }

    /// <summary>What it says when the reason is another one, whatever else it says.</summary>
    public IReadOnlyList<string> OtherReasons { get; init; } = [];

    /// <summary>What the server is started with besides its usual arguments, on a copy and at a port of its own.</summary>
    public required IReadOnlyList<string> Arguments { get; init; }

    /// <summary>Makes a new and empty set of files.</summary>
    public required DatabaseCommand Make { get; init; }

    /// <summary>Folders in the data folder that are no databases.</summary>
    public required IReadOnlyList<string> Own { get; init; }

    /// <summary>Writes the names of the tables of a database, one on each line.</summary>
    public required DatabaseCommand Tables { get; init; }

    /// <summary>The argument that leaves one table out when a database is saved.</summary>
    public required string Without { get; init; }

    /// <summary>What is tried, the gentlest first.</summary>
    public required IReadOnlyList<DatabaseRescueAttempt> Attempts { get; init; }
}

/// <summary>One way to open damaged files.</summary>
public sealed record DatabaseRescueAttempt
{
    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>What is removed from the copy first.</summary>
    public IReadOnlyList<string> Remove { get; init; } = [];

    /// <summary>What is taken from a new set of files instead.</summary>
    public IReadOnlyList<string> Take { get; init; } = [];

    /// <summary>
    /// Brings one table in, for a server that is started on new files and given those of the tables. Null for an attempt
    /// that opens the copy.
    /// </summary>
    public DatabaseCommand? Bring { get; init; }

    /// <summary>How the name of the file ends that every table has.</summary>
    public string TableFile { get; init; } = string.Empty;

    /// <summary>Whether procedures and accounts are not there in it.</summary>
    public bool LosesExtras { get; init; }
}

/// <summary>A kind of file that only the server itself reads and writes.</summary>
/// <param name="Extension">How its name ends, without the dot.</param>
/// <param name="Begins">How the file itself can begin.</param>
public sealed record DatabaseFormat(string Extension, IReadOnlyList<string> Begins);

/// <param name="Executable">The full path.</param>
/// <param name="Arguments">
/// Complete, apart from <see cref="DeclaredDatabaseServer.DatabasePlaceholder"/> and the values of
/// <see cref="DeclaredDatabaseServer.CreateAs"/>.
/// </param>
public sealed record DatabaseCommand(string Executable, IReadOnlyList<string> Arguments);
