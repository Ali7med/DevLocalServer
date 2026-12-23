using System.Resources;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using DevServer.Packages.Declarations;
using ModelContextProtocol;

namespace DevServer.Mcp;

/// <summary>What the application does before its first screen, done once, when the first tool is used.</summary>
internal sealed class Ready(
    IApplicationSettingsService settings,
    IOperationalStore store,
    IDeclarationSource declarations,
    PackageCatalogProvider catalog,
    IProviderReleases releases)
{
    private readonly SemaphoreSlim _one = new(1, 1);
    private bool _done;

    public async Task WhenAsync(CancellationToken cancellationToken)
    {
        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (_done)
            {
                // The user may have changed them in the window meanwhile.
                await settings.LoadAsync(cancellationToken).ConfigureAwait(false);
                return;
            }

            await settings.LoadAsync(cancellationToken).ConfigureAwait(false);
            var opened = await store.InitializeAsync(cancellationToken).ConfigureAwait(false);

            if (!opened.IsSuccess)
            {
                throw new McpException(Explain.Say("DevServer's own data could not be read.", opened.Problems));
            }

            catalog.Set(PackageCatalog.Load(await declarations.ReadAllAsync(cancellationToken).ConfigureAwait(false)));
            await releases.LoadAsync(cancellationToken).ConfigureAwait(false);
            _done = true;
        }
        finally
        {
            _one.Release();
        }
    }
}

/// <summary>Whatever would ask the user is refused: there is no window here to ask in.</summary>
internal sealed class RefuseEverything : IApprovalService
{
    public Task<ApprovalDecision> RequestAsync(ApprovalRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(ApprovalDecision.Declined);
}

/// <summary>Says a problem the way the application does, with its code for whoever wants to look it up.</summary>
internal static class Explain
{
    private static readonly ResourceManager Texts = new("DevServer.Mcp.Strings", typeof(Explain).Assembly);

    public static string Say(string what, IReadOnlyList<Problem> problems) => string.Join(' ', [what, .. problems.Select(One)]);

    internal static string One(Problem problem)
    {
        var key = "Problem_" + string.Concat(problem.Code
            .Split('.', '_')
            .Where(part => part.Length > 0)
            .Select(part => char.ToUpperInvariant(part[0]) + part[1..]));
        var text = Texts.GetString(key, System.Globalization.CultureInfo.InvariantCulture);
        var detail = string.Join(", ", new[] { problem.Code, problem.Component, problem.Detail }.Where(part => !string.IsNullOrEmpty(part)));

        return text is null || text.Contains("{0}", StringComparison.Ordinal) ? detail : $"{text} ({detail})";
    }
}
