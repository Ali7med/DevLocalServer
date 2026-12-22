namespace DevServer.ServiceHost;

/// <summary>
/// The process exit codes this host produces. They exist so a failure survives the
/// process that had it.
/// </summary>
/// <remarks>
/// <para>
/// The same habit as <c>DevServer.Elevation</c>: the code is the whole message, and the
/// caller owns every user-facing word. Nothing here is written for a user to read — a
/// service has no one to read it to at the moment it fails.
/// </para>
/// <para>
/// These are also what the Service Control Manager sees when the service ends, so they
/// are what a configured recovery action reacts to. <see cref="Ok"/> means the service was
/// asked to stop and did; every other value means it stopped because something was wrong,
/// and that distinction is the difference between "the user stopped it" and "restart it".
/// </para>
/// </remarks>
public static class ServiceHostExitCode
{
    /// <summary>The service ran and stopped because it was asked to.</summary>
    public const int Ok = 0;

    /// <summary>
    /// The service arguments do not name a child to run. Nothing was started, and nothing
    /// can be: the image path is wrong and re-registration is the only fix.
    /// </summary>
    public const int ArgumentsNotUsable = 3;

    /// <summary>
    /// The child could not be started, or exited so immediately that it never ran. The
    /// service reports a failed start rather than a start followed by a stop, because
    /// "it never came up" and "it came up and died" are different problems.
    /// </summary>
    public const int ChildNotStarted = 4;

    /// <summary>
    /// The child was running and exited without being asked to. The service stops itself
    /// so that the failure is visible — see <see cref="ChildProcessSupervisor"/> for why
    /// stopping was chosen over restarting.
    /// </summary>
    public const int ChildExited = 5;

    /// <summary>Another host already holds the stop event, so this service is already running.</summary>
    public const int AlreadyRunning = 6;
}
