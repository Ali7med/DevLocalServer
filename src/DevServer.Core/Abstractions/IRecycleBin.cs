namespace DevServer.Core.Abstractions;

/// <summary>Takes a folder away in a way the user can undo.</summary>
public interface IRecycleBin
{
    /// <summary>Moves the folder and everything in it. It never deletes anything for good instead.</summary>
    Task<RecycleOutcome> MoveAsync(string folder, CancellationToken cancellationToken = default);
}

public enum RecycleOutcome
{
    /// <summary>It is in the Recycle Bin and no longer where it was.</summary>
    Moved = 0,

    /// <summary>The Recycle Bin does not take it: there is none, as on a network drive, or it is too large. It is still there.</summary>
    Impossible = 1,

    /// <summary>It is still there, most often because a program uses it.</summary>
    Failed = 2,
}
