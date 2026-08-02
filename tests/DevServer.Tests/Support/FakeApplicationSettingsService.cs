using DevServer.Core.Abstractions;
using DevServer.Core.Configuration;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>
/// Application Configuration held in memory, so a screen's preference can be read and
/// written without a file.
/// </summary>
/// <remarks>
/// Applies the change function for real rather than accepting and discarding it: the
/// behaviour worth testing is what the screen stores, and a double that ignored the
/// function would let a wrong value pass.
/// </remarks>
internal sealed class FakeApplicationSettingsService : IApplicationSettingsService
{
    /// <inheritdoc />
    public ApplicationSettings Current { get; private set; } = ApplicationSettings.Defaults;

    /// <summary>When set, every write fails with it and <see cref="Current"/> is unchanged.</summary>
    public Problem? WriteFailure { get; init; }

    /// <inheritdoc />
    public event EventHandler<ApplicationSettings>? Changed;

    /// <inheritdoc />
    public Task<OperationResult<ApplicationSettings>> LoadAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult<ApplicationSettings>.Success(Current));

    /// <inheritdoc />
    public Task<OperationResult> UpdateAsync(
        Func<ApplicationSettings, ApplicationSettings> change,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);

        if (WriteFailure is { } failure)
        {
            return Task.FromResult(OperationResult.Failure(failure));
        }

        Current = change(Current);
        Changed?.Invoke(this, Current);

        return Task.FromResult(OperationResult.Success());
    }
}
