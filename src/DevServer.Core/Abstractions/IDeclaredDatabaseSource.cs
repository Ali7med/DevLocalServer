using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>What a database Package says about working with the databases inside it (CR-65).</summary>
public interface IDeclaredDatabaseSource
{
    /// <summary>The programs of this installation, or null when the Package holds no databases.</summary>
    DeclaredDatabaseServer? Server(InstallationRecord record, IReadOnlyDictionary<string, string> configurationValues);
}

/// <summary>How to work with the databases of one installation.</summary>
public sealed record DeclaredDatabaseServer
{
    /// <summary>Stands in an argument where the name of the database goes.</summary>
    public const string DatabasePlaceholder = "{database}";

    /// <summary>The account the programs use. It has no password on a fresh installation.</summary>
    public required string User { get; init; }

    public required int Port { get; init; }

    /// <summary>The databases the server keeps for itself. Never listed, saved or removed.</summary>
    public required IReadOnlyList<string> Own { get; init; }

    /// <summary>Settings of the programs that only their environment can carry.</summary>
    public IReadOnlyDictionary<string, string> Environment { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Writes one name on each line.</summary>
    public required DatabaseCommand List { get; init; }

    public required DatabaseCommand Create { get; init; }

    /// <summary>Writes what a database was made with as <c>name=value</c> lines, or null when the Package does not say how.</summary>
    public DatabaseCommand? Describe { get; init; }

    /// <summary>
    /// Ways to make a database with what <see cref="Describe"/> wrote, where <c>{name}</c> stands for a
    /// value. The first whose values are all known is the one to use.
    /// </summary>
    public IReadOnlyList<DatabaseCommand> CreateAs { get; init; } = [];

    public required DatabaseCommand Remove { get; init; }

    /// <summary>Writes everything in one database as text.</summary>
    public required DatabaseCommand Save { get; init; }

    /// <summary>Reads what <see cref="Save"/> wrote.</summary>
    public required DatabaseCommand Load { get; init; }
}

/// <param name="Executable">The full path.</param>
/// <param name="Arguments">
/// Complete, apart from <see cref="DeclaredDatabaseServer.DatabasePlaceholder"/> and the values of
/// <see cref="DeclaredDatabaseServer.CreateAs"/>.
/// </param>
public sealed record DatabaseCommand(string Executable, IReadOnlyList<string> Arguments);
