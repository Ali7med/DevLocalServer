using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

internal sealed class FakeSiteNames : ISiteNames
{
    public bool IsOn { get; set; }

    public OperationResult Answer { get; set; } = OperationResult.Success();

    public int Ensured { get; private set; }

    public Task<OperationResult> TurnOnAsync(CancellationToken cancellationToken = default) => Turn(on: true);

    public Task<OperationResult> TurnOffAsync(CancellationToken cancellationToken = default) => Turn(on: false);

    public Task<OperationResult> EnsureAsync(CancellationToken cancellationToken = default)
    {
        Ensured++;
        return Task.FromResult(IsOn ? Answer : OperationResult.Success());
    }

    private Task<OperationResult> Turn(bool on)
    {
        IsOn = Answer.IsSuccess ? on : IsOn;
        return Task.FromResult(Answer);
    }
}

/// <summary>The Windows hosts file, in memory.</summary>
internal sealed class FakeHostNames : IHostNames
{
    public HashSet<string> Known { get; } = new(StringComparer.Ordinal);

    public Problem? Refusal { get; set; }

    public int Asked { get; private set; }

    public IReadOnlyList<string> Missing(IReadOnlyCollection<string> names) => [.. names.Where(name => !Known.Contains(name))];

    public bool HasAny() => Known.Count > 0;

    public Task<OperationResult> SetAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken = default)
    {
        Asked++;

        if (Refusal is not null)
        {
            return Task.FromResult(OperationResult.Failure(Refusal));
        }

        Known.Clear();
        Known.UnionWith(names);
        return Task.FromResult(OperationResult.Success());
    }
}
