using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>Which other tools projects can be brought from, and how each keeps them (CR-67).</summary>
public interface IOtherToolSource
{
    Task<IReadOnlyList<OtherTool>> ReadAsync(CancellationToken cancellationToken = default);
}

/// <summary>What is known about another tool before looking at this computer.</summary>
public sealed record OtherTool
{
    public required string Name { get; init; }

    /// <summary>Where it is usually installed.</summary>
    public required IReadOnlyList<string> Places { get; init; }

    /// <summary>What has to be in a folder for it to be this tool.</summary>
    public required IReadOnlyList<string> Marks { get; init; }

    /// <summary>The folder with one folder for each site.</summary>
    public required string Sites { get; init; }

    /// <summary>Folders in there that belong to the tool itself.</summary>
    public IReadOnlyList<string> Skip { get; init; } = [];

    public IReadOnlyList<OtherToolDatabases> Databases { get; init; } = [];
}

/// <summary>How another tool keeps its databases. Paths may hold a <c>*</c> for a folder named after a version.</summary>
public sealed record OtherToolDatabases
{
    /// <summary>The folder with the server's programs.</summary>
    public required string Programs { get; init; }

    /// <summary>Its settings file, seen from <see cref="Programs"/>. It says where the data is.</summary>
    public required string Settings { get; init; }

    /// <summary>Where the data is inside the tool's folder, when that is always the same place.</summary>
    public string? Data { get; init; }

    /// <summary>What the server, the program that saves and the one that asks can be called.</summary>
    public required IReadOnlyList<string> Server { get; init; }

    public required IReadOnlyList<string> Dump { get; init; }

    public required IReadOnlyList<string> Client { get; init; }

    /// <summary>Databases that belong to the server or the tool.</summary>
    public IReadOnlyList<string> Own { get; init; } = [];

    /// <summary>The Packages that can take them over, the best first.</summary>
    public required IReadOnlyList<PackageId> Into { get; init; }

    /// <summary>The question that answers what a database was made with, as <c>name=value</c> lines.</summary>
    public string? Describe { get; init; }

    /// <summary>Questions for the names of a database's scheduled events. The first that is answered counts.</summary>
    public IReadOnlyList<string> Events { get; init; } = [];
}

/// <summary>Reads what another tool has. It never writes to it.</summary>
public interface IOtherToolReader
{
    /// <summary>Every known tool that is on this computer.</summary>
    Task<IReadOnlyList<FoundTool>> FindAsync(IReadOnlyList<OtherTool> tools, CancellationToken cancellationToken = default);

    /// <summary>The tool in this folder, or null when it is none of them.</summary>
    Task<FoundTool?> LookAsync(string folder, IReadOnlyList<OtherTool> tools, CancellationToken cancellationToken = default);

    /// <summary>
    /// Copies the server's data and starts the tool's own server on the copy, so that its databases
    /// can be read with nothing of the original opened for writing.
    /// </summary>
    Task<OperationResult<IOtherToolServer>> OpenAsync(FoundDatabases databases, CancellationToken cancellationToken = default);
}

/// <summary>A running copy of another tool's database server. Disposing it ends it and deletes the copy.</summary>
public interface IOtherToolServer : IAsyncDisposable
{
    /// <summary>Holds the copy, and goes with it. A place for files that are needed only meanwhile.</summary>
    string Folder { get; }

    /// <summary>Writes one database to a file, with what the database itself was made with.</summary>
    Task<OperationResult> SaveAsync(string database, string file, CancellationToken cancellationToken = default);

    /// <summary>
    /// The scheduled events of a database, which <see cref="SaveAsync"/> does not bring along, or null
    /// when the server does not say.
    /// </summary>
    Task<IReadOnlyList<string>?> EventsAsync(string database, CancellationToken cancellationToken = default);
}

/// <summary>Another tool, found on this computer.</summary>
public sealed record FoundTool
{
    public required string Name { get; init; }

    public required string Folder { get; init; }

    /// <summary>The full path of each site.</summary>
    public required IReadOnlyList<string> Sites { get; init; }

    public required IReadOnlyList<FoundDatabases> Databases { get; init; }
}

/// <summary>One database server of another tool, and what is in it.</summary>
public sealed record FoundDatabases
{
    public required string Server { get; init; }

    public required string Dump { get; init; }

    public required string Client { get; init; }

    public required string Data { get; init; }

    /// <summary>A setting the data was made with and cannot be opened without.</summary>
    public string? LowerCaseNames { get; init; }

    public required IReadOnlyList<string> Names { get; init; }

    public required IReadOnlyList<PackageId> Into { get; init; }

    /// <summary>See <see cref="OtherToolDatabases.Describe"/>.</summary>
    public string? Describe { get; init; }

    /// <summary>See <see cref="OtherToolDatabases.Events"/>.</summary>
    public IReadOnlyList<string> Events { get; init; } = [];
}
