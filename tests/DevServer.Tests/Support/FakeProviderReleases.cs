using DevServer.Core.Abstractions;

namespace DevServer.Tests.Support;

/// <summary>Providers whose answer is arranged by the test.</summary>
internal sealed class FakeProviderReleases : IProviderReleases
{
    public DateTimeOffset? LastChecked { get; set; }

    public int Checks { get; private set; }

    public Func<ProviderCheck> Checking { get; init; } = () => new ProviderCheck();

    public Dictionary<string, ProviderIntegrity> Published { get; } = new(StringComparer.Ordinal);

    public Task LoadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<ProviderCheck> CheckAsync(CancellationToken cancellationToken = default)
    {
        Checks++;

        return Task.FromResult(Checking());
    }

    public ProviderIntegrity? Integrity(string reference) => Published.GetValueOrDefault(reference);
}
