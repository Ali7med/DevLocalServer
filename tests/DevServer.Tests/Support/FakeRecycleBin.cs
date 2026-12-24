using DevServer.Core.Abstractions;

namespace DevServer.Tests.Support;

/// <summary>
/// Stands in for the Recycle Bin, so that no test puts anything into the owner's. As Windows does, it
/// takes nothing that holds a read-only file.
/// </summary>
internal sealed class FakeRecycleBin : IRecycleBin
{
    public RecycleOutcome Outcome { get; set; } = RecycleOutcome.Moved;

    public List<string> Asked { get; } = [];

    /// <summary>What happens at the moment the folder is gone.</summary>
    public Action OnMoved { get; set; } = () => { };

    public Task<RecycleOutcome> MoveAsync(string folder, CancellationToken cancellationToken = default)
    {
        Asked.Add(folder);

        if (Outcome == RecycleOutcome.Moved)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (UnauthorizedAccessException)
            {
                return Task.FromResult(RecycleOutcome.Failed);
            }

            OnMoved();
        }

        return Task.FromResult(Outcome);
    }
}
