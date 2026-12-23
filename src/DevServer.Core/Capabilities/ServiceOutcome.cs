using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <summary>
/// Turns one <see cref="ServiceReport"/> into the result the caller that asked for it returns.
/// </summary>
/// <remarks>
/// <para>
/// <b>Two callers, one reading of the same report.</b> An Environment activating a supplied
/// Package and a Project starting the same Package are asking the Service Manager for the same
/// thing, and the three cases that are not failures — nothing declared, already in the asked-for
/// state, conditions reported alongside a success — are the same three in both. Read twice, they
/// would eventually be read differently, and the user would meet that as an Environment that
/// activates cleanly and a Project that will not start over the same runtime.
/// </para>
/// <para>
/// <b>A Package that declares no service is not a failed start.</b> An Environment supplying a
/// language or a toolchain with nothing to run is ordinary (`03`), and the Service Manager says
/// so with <see cref="ServiceReport.IsDeclared"/> false rather than by being absent from a list.
/// Failing over it would report something wrong with a correct Environment.
/// </para>
/// <para>
/// <b>Both verbs ask for a state, not for an event.</b> Something already running is what a
/// start asked for, and something already stopped is what a stop asked for. Reporting either as
/// a failure would make an operation the user repeats — pressing Start on a Project whose
/// database is already up — look like a fault.
/// </para>
/// </remarks>
internal static class ServiceOutcome
{
    /// <summary>What a start reported, read as a result.</summary>
    public static OperationResult Started(ServiceReport report, string code, string component) =>
        !report.IsDeclared || report.IsRunning
            ? Reported(report)
            : Refused(report, code, component);

    /// <summary>What a stop reported, read as a result.</summary>
    public static OperationResult Stopped(ServiceReport report, string code, string component) =>
        !report.IsDeclared || !report.IsRunning
            ? Reported(report)
            : Refused(report, code, component);

    /// <summary>A success that still carries whatever the Service Manager observed.</summary>
    private static OperationResult Reported(ServiceReport report)
    {
        // A language or a tool has nothing to start, and what was asked for has been done without it.
        var problems = report.Problems.Where(problem => problem.Code != ProblemCodes.ServiceNotDeclared).ToArray();

        return problems.Length > 0 ? OperationResult.SuccessWithProblems(problems) : OperationResult.Success();
    }

    /// <summary>
    /// A failure carrying the reported conditions, and a stable code when there are none.
    /// </summary>
    /// <remarks>
    /// The Service Manager's own problems come first because they say <em>why</em> — a service
    /// that is not registered, a requirement that is not running. The fallback exists so that a
    /// report which is simply "not running" with nothing to add still fails with something a
    /// caller can match on rather than with an empty failure.
    /// </remarks>
    private static OperationResult Refused(ServiceReport report, string code, string component) =>
        report.Problems.Count > 0
            ? OperationResult.Failure([.. report.Problems])
            : OperationResult.Failure(Problem.Error(
                code,
                component: component,
                detail: $"{report.PackageId.Value} {report.Version}"));
}
