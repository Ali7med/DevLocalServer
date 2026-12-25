using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>Knows the one thing to do about a problem, and does it (CR-68).</summary>
public interface IProblemFixes
{
    /// <summary>What would fix the first of these that can be fixed, or null. Changes nothing.</summary>
    Task<ProblemFix?> FindAsync(
        IReadOnlyList<Problem> problems,
        ProblemContext context,
        CancellationToken cancellationToken = default);

    /// <summary>What installs these: one of each group, by product name.</summary>
    Task<ProblemFix?> InstallingAsync(IReadOnlyList<IReadOnlyList<string>> missing, CancellationToken cancellationToken = default);

    /// <summary>Does it. What failed before has to be tried again by whoever asked.</summary>
    Task<OperationResult> ApplyAsync(
        ProblemFix fix,
        IProgress<InstallProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

/// <summary>What the problem happened to, as far as it is known.</summary>
public sealed record ProblemContext
{
    public ServiceSubject? Service { get; init; }

    public ProjectId? Project { get; init; }
}

/// <summary>One thing that can be done. The set is closed: each has its own words on the button.</summary>
public abstract record ProblemFix
{
    private ProblemFix()
    {
    }

    /// <summary>Gives an installation another port, and tells everything that uses the old one.</summary>
    public sealed record ChangePort(ServiceSubject Service, string Name, int From, int To) : ProblemFix;

    /// <summary>Stops another version that works on the same data, so that this one can start.</summary>
    public sealed record StopOther(ServiceSubject Other, string Name) : ProblemFix;

    /// <summary>Starts what it depends on.</summary>
    public sealed record StartOther(ServiceSubject Other, string Name) : ProblemFix;

    /// <summary>Puts the files back, or only the settings files.</summary>
    public sealed record Repair(ServiceSubject Service, string Name, bool SettingsOnly) : ProblemFix;

    /// <summary>Gives a Project an Environment made of what is installed.</summary>
    public sealed record ChooseEnvironment(ProjectId Project) : ProblemFix;

    /// <summary>Switches a module of an installation on, and starts it again when it runs.</summary>
    /// <param name="IsFetched">Whether it has to be downloaded first.</param>
    public sealed record TurnOnModule(ServiceSubject Service, string Name, string Module, bool IsFetched) : ProblemFix;

    /// <summary>Reads the databases of a server out of its damaged files into new ones (CR-108).</summary>
    public sealed record Rescue(ServiceSubject Service, string Name) : ProblemFix;

    public sealed record Install(IReadOnlyList<WantedPackage> Packages, IReadOnlyList<string> Names) : ProblemFix;
}
