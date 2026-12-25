using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>What a rescue does with files and programs (CR-108).</summary>
public interface IRescueFiles
{
    bool Exists(string folder);

    long SizeOf(string folder);

    /// <summary>The room on the disk a folder is on.</summary>
    long RoomFor(string folder);

    /// <summary>Copies a whole folder. What was at the target is gone afterwards.</summary>
    Task CopyAsync(string from, string to, CancellationToken cancellationToken);

    /// <summary>Gives a folder another name on the same disk.</summary>
    void Move(string from, string to);

    void Delete(string folder);

    /// <summary>The databases whose files are in a data folder, by the name of the folder each has.</summary>
    IReadOnlyDictionary<string, string> DatabasesIn(string data, IReadOnlyList<string> own);

    /// <summary>Removes what fits a pattern, and puts what is named there in from another data folder.</summary>
    void Exchange(string data, IReadOnlyList<string> remove, IReadOnlyList<string> take, string from);

    /// <summary>The tables that have files in the folder of a database.</summary>
    IReadOnlyList<string> TablesIn(string folder, string ending);

    /// <summary>Copies the files in one folder into another that is there.</summary>
    void CopyFiles(string from, string to);

    /// <summary>Runs a program to its end.</summary>
    Task<OperationResult> RunAsync(DatabaseCommand command, CancellationToken cancellationToken);

    /// <summary>Starts a server that ends with this application, or returns null when it does not come up.</summary>
    Task<IRescueServer?> StartAsync(
        DatabaseCommand command, IReadOnlyDictionary<string, string> environment, int port, CancellationToken cancellationToken);
}

/// <summary>A server that is only read from. It is ended when this is disposed.</summary>
public interface IRescueServer : IAsyncDisposable
{
    bool IsRunning { get; }
}
