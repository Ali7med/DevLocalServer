using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.Core.Modules.ProjectManager.Workflow;

/// <summary>
/// Answers `04`'s Start, Stop and Restart for a Project — CR-43 and CR-46, built.
/// </summary>
/// <remarks>
/// <para>
/// <b>Starting a Project is starting the services its Environment supplies.</b> A Project owns
/// no service of its own: `04` gives it a location, a type, requirements and the Environment it
/// runs in, and `05` puts the runtimes in the Environment. So this resolves the Project to that
/// Environment's supplied Packages and asks the Service Manager for each one — nothing here
/// invents a component a Project has that an Environment does not.
/// </para>
/// <para>
/// <b>Two contracts, and the split between them is CR-4's.</b> What the services <em>are</em>
/// comes from <see cref="IProjectServiceResolver"/>, the Category A capability CR-43 was
/// answered with, because a <c>ServiceSubject</c> needs an installation record and resolved
/// configuration values this module has no edge to. What happens to them goes through
/// <see cref="IServiceOperations"/>, the edge §6.11 has always granted this module — and it is
/// that edge, rather than the capability, that carries
/// <see cref="ServiceRequester.ForProject"/> on every start. A resolver that also started
/// things would have had to invent the requester where nothing knows which Project asked.
/// </para>
/// <para>
/// <b>The order and the containment are not decided here.</b> Both are
/// <see cref="ServiceSweep"/>, shared with the Environment Manager's activation, so that
/// starting a Project and activating the Environment it runs in cannot disagree about the same
/// three services. What is decided here is which stable codes the outcome carries, because
/// those name the operation the user asked for (`07`).
/// </para>
/// <para>
/// <b>Stopping a Project leaves the services another running Project needs</b> (CR-48), and says
/// which and for whom. Which those are is asked of the caller, because it is about other Projects.
/// </para>
/// </remarks>
internal static class ProjectStarter
{
    /// <summary>Names this module in a <see cref="Problem"/>, per `07`.</summary>
    private const string Component = "ProjectManager";

    /// <summary>Starts everything the Project runs on, in the order they depend on.</summary>
    public static async Task<OperationResult> StartAsync(
        ProjectId projectId,
        IProjectServiceResolver resolver,
        IServiceOperations services,
        IDeclaredDependencySource dependencies,
        CancellationToken cancellationToken)
    {
        var resolved = await Resolve(projectId, resolver, cancellationToken).ConfigureAwait(false);

        if (resolved is not { IsSuccess: true, Value: { } subjects })
        {
            return OperationResult.Failure([.. resolved.Problems]);
        }

        var outcome = await ServiceSweep
            .StartAsync(
                [.. subjects.Keys],
                DeclaredRequirements.From(dependencies),
                (packageId, token) => Start(subjects[packageId], projectId, services, token),
                (packageId, token) => Stop(subjects[packageId], services, token),
                cancellationToken)
            .ConfigureAwait(false);

        return ServiceSweep.Report(
            outcome,
            Component,
            ProblemCodes.ProjectServiceStartFailed,
            ProblemCodes.ProjectServiceStartSkipped,
            ProblemCodes.ProjectServiceStopped,
            ProblemCodes.ProjectServiceStranded);
    }

    /// <summary>
    /// Stops what the Project runs on and nothing else needs, in the reverse of that order.
    /// </summary>
    public static async Task<OperationResult> StopAsync(
        ProjectId projectId,
        IProjectServiceResolver resolver,
        IServiceOperations services,
        IDeclaredDependencySource dependencies,
        IReadOnlySet<(PackageId Package, string Version)> needed,
        CancellationToken cancellationToken)
    {
        var resolved = await Resolve(projectId, resolver, cancellationToken).ConfigureAwait(false);

        if (resolved is not { IsSuccess: true, Value: { } subjects })
        {
            return OperationResult.Failure([.. resolved.Problems]);
        }

        var outcome = await ServiceSweep
            .StopAsync(
                [.. subjects.Where(entry => IsOurs(entry.Value) && !needed.Contains((entry.Key, entry.Value.Installation.Version))).Select(entry => entry.Key)],
                DeclaredRequirements.From(dependencies),
                (packageId, token) => Stop(subjects[packageId], services, token),
                cancellationToken)
            .ConfigureAwait(false);

        return ServiceSweep.Report(outcome, Component, ProblemCodes.ProjectServiceStopFailed);
    }

    /// <summary>Stops everything the Project runs on, then starts it again.</summary>
    /// <remarks>
    /// <para>
    /// <b>Two whole sweeps, not one restart per service.</b> Restarting each service where it
    /// stands would bring a database down while the runtime talking to it is still up, which is
    /// the half-written state Rule 13 exists to prevent — and the only ordering that avoids it
    /// is the one a stop and a start already have between them.
    /// </para>
    /// <para>
    /// <b>A service that would not stop did not restart, whatever the start then said.</b> It
    /// was still running when the start reached it, so the Service Manager reported it running
    /// and the start "succeeded" against something that never went down. Reporting that as
    /// restarted would be this application confirming an operation it did not perform, so the
    /// failed stops are carried into the outcome and the start's success for those members is
    /// withdrawn.
    /// </para>
    /// </remarks>
    public static async Task<OperationResult> RestartAsync(
        ProjectId projectId,
        IProjectServiceResolver resolver,
        IServiceOperations services,
        IDeclaredDependencySource dependencies,
        CancellationToken cancellationToken)
    {
        var resolved = await Resolve(projectId, resolver, cancellationToken).ConfigureAwait(false);

        if (resolved is not { IsSuccess: true, Value: { } subjects })
        {
            return OperationResult.Failure([.. resolved.Problems]);
        }

        var members = subjects.Keys.ToArray();
        var requires = DeclaredRequirements.From(dependencies);

        var down = await ServiceSweep
            .StopAsync(
                [.. members.Where(member => IsOurs(subjects[member]))],
                requires,
                (packageId, token) => Stop(subjects[packageId], services, token),
                cancellationToken)
            .ConfigureAwait(false);

        var up = await ServiceSweep
            .StartAsync(
                members,
                requires,
                (packageId, token) => Start(subjects[packageId], projectId, services, token),
                (packageId, token) => Stop(subjects[packageId], services, token),
                cancellationToken)
            .ConfigureAwait(false);

        return ServiceSweep.Report(
            Restarted(down, up),
            Component,
            ProblemCodes.ProjectServiceStartFailed,
            ProblemCodes.ProjectServiceStartSkipped,
            ProblemCodes.ProjectServiceStopped,
            ProblemCodes.ProjectServiceStranded);
    }

    /// <summary>The two halves of a restart, read as one outcome.</summary>
    private static SweepOutcome Restarted(SweepOutcome down, SweepOutcome up)
    {
        var unstoppable = down.Failed.ToHashSet();

        return up with
        {
            Completed = [.. up.Completed.Where(member => !unstoppable.Contains(member))],
            Failed = [.. up.Failed, .. unstoppable.Where(member => !up.Failed.Contains(member))],
            Problems = [.. down.Problems, .. up.Problems],
        };
    }

    /// <summary>The Project's services, keyed by Package and still in start order.</summary>
    /// <remarks>
    /// A dictionary rather than the list, because <see cref="ServiceSweep"/> works in
    /// <see cref="PackageId"/> — it holds no Service Manager vocabulary at all, which is what
    /// lets the Environment Manager use it without gaining an edge. Insertion-ordered, so the
    /// tie-break CR-46(a) names survives the conversion.
    /// </remarks>
    private static async Task<OperationResult<Dictionary<PackageId, ServiceSubject>>> Resolve(
        ProjectId projectId,
        IProjectServiceResolver resolver,
        CancellationToken cancellationToken)
    {
        var resolved = await resolver.ResolveAsync(projectId, cancellationToken).ConfigureAwait(false);

        if (resolved is not { IsSuccess: true, Value: { } subjects })
        {
            return OperationResult<Dictionary<PackageId, ServiceSubject>>.Failure(
                [.. resolved.Problems]);
        }

        var indexed = new Dictionary<PackageId, ServiceSubject>();

        foreach (var subject in subjects)
        {
            indexed[subject.Installation.PackageId] = subject;
        }

        return resolved.Problems.Count > 0
            ? OperationResult<Dictionary<PackageId, ServiceSubject>>.SuccessWithProblems(
                indexed, [.. resolved.Problems])
            : OperationResult<Dictionary<PackageId, ServiceSubject>>.Success(indexed);
    }

    /// <summary>One service started, recorded against the Project that asked (CR-4).</summary>
    private static async Task<OperationResult> Start(
        ServiceSubject subject,
        ProjectId projectId,
        IServiceOperations services,
        CancellationToken cancellationToken)
    {
        var report = await services
            .StartAsync(
                new ServiceStartRequest
                {
                    Subject = subject,
                    RequestedBy = ServiceRequester.ForProject(projectId),
                },
                cancellationToken)
            .ConfigureAwait(false);

        return ServiceOutcome.Started(report, ProblemCodes.ProjectServiceStartFailed, Component);
    }

    /// <summary>One that somebody else installed is not stopped with a Project: other programs use it too (CR-107).</summary>
    private static bool IsOurs(ServiceSubject subject) => subject.Installation.Outside is null;

    /// <summary>One service stopped.</summary>
    private static async Task<OperationResult> Stop(
        ServiceSubject subject,
        IServiceOperations services,
        CancellationToken cancellationToken)
    {
        var report = await services.StopAsync(subject, cancellationToken).ConfigureAwait(false);

        return ServiceOutcome.Stopped(report, ProblemCodes.ProjectServiceStopFailed, Component);
    }
}
