using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>Offers one fix for the problems it is told to, and remembers being asked to apply it.</summary>
internal sealed class FakeFixes : IFixes
{
    /// <summary>The problem codes there is a fix for.</summary>
    public HashSet<string> Fixable { get; } = new(StringComparer.Ordinal);

    public bool Installs { get; set; }

    public List<string> Asked { get; } = [];

    public int Applied { get; private set; }

    /// <summary>What applying does, to make the next try succeed.</summary>
    public Action? Applying { get; set; }

    /// <summary>Why it does not work, or null.</summary>
    public string? Refusal { get; set; }

    public static FixItem Item { get; } = new(new ProblemFix.Install([], []), "Fix it", "Fixing");

    /// <summary>What is known about a server that did not start, or null.</summary>
    public ServiceFailure? Explanation { get; set; }

    public int Explained { get; private set; }

    public List<ServiceFailure> ShownLogs { get; } = [];

    public List<ServiceFailure> OpenedSettings { get; } = [];

    public Task<ServiceFailure?> ExplainAsync(IReadOnlyList<Problem> problems, ServiceSubject? service = null)
    {
        Explained++;
        return Task.FromResult(problems.Any(problem => problem.Code is ProblemCodes.ServiceStartFailed or ProblemCodes.ServiceTerminatedUnexpectedly) ? Explanation : null);
    }

    public void ShowLog(ServiceFailure failure) => ShownLogs.Add(failure);

    public void OpenSettingsFile(ServiceFailure failure) => OpenedSettings.Add(failure);

    public Task<FixItem?> ForAsync(IReadOnlyList<Problem> problems, ProblemContext context)
    {
        Asked.AddRange(problems.Select(problem => problem.Code));
        return Task.FromResult(problems.Any(problem => Fixable.Contains(problem.Code)) ? Item : null);
    }

    public Task<FixItem?> ForMissingAsync(IReadOnlyList<IReadOnlyList<string>> missing) =>
        Task.FromResult(Installs ? Item : null);

    public Task<string?> ApplyAsync(FixItem fix, Action<string>? activity = null, CancellationToken cancellationToken = default)
    {
        Applied++;
        Applying?.Invoke();
        return Task.FromResult(Refusal);
    }
}
