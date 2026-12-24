using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

internal sealed class FakeProjectImporter : IProjectImporter
{
    public List<ImportSource> Found { get; } = [];

    /// <summary>What a chosen folder turns out to be.</summary>
    public ImportSource? Chosen { get; set; }

    public OperationResult<ImportReport> Result { get; set; } = OperationResult<ImportReport>.Success(new ImportReport());

    public ImportRequest? Asked { get; private set; }

    /// <summary>Goes on for as long as the test wants, instead of answering at once.</summary>
    public Task<OperationResult<ImportReport>>? Importing { get; set; }

    public Task<IReadOnlyList<ImportSource>> FindAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ImportSource>>([.. Found]);

    public Task<ImportSource?> LookAsync(string folder, CancellationToken cancellationToken = default) => Task.FromResult(Chosen);

    public Task<OperationResult<ImportReport>> ImportAsync(
        ImportRequest request, IProgress<ImportProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        Asked = request;
        return Importing ?? Task.FromResult(Result);
    }
}
