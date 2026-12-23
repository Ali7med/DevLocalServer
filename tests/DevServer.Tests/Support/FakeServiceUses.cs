using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;

namespace DevServer.Tests.Support;

/// <summary>Which Projects use what, and what ran last, as the test says.</summary>
internal sealed class FakeServiceUses : IServiceUses
{
    public List<(SuppliedPackage Version, string Project)> Uses { get; } = [];

    public IReadOnlyList<string> Last { get; set; } = [];

    public Task<ILookup<SuppliedPackage, string>> ProjectsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Uses.ToLookup(use => use.Version, use => use.Project));

    public Task RememberAsync(IReadOnlyList<string> running, CancellationToken cancellationToken = default)
    {
        Last = running.Count > 0 ? running : Last;
        return Task.CompletedTask;
    }
}
