using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Paths;

// The namespace the other adapters in this folder already use. `Environment` would shadow
// System.Environment inside every file that opened it, which is why nothing here is named
// for the folder it sits in.
namespace DevServer.Infrastructure.Discovery;

/// <summary>
/// Registers and controls Windows services: the two privileged halves through the elevated
/// helper, the three unprivileged ones directly.
/// </summary>
/// <remarks>
/// <para>
/// <b>Not what the application uses today.</b> CR-49 runs services under the user's own account,
/// through <see cref="UserServiceRegistry"/>. This stays for the day a Windows service is offered
/// as a choice, and must not be wired up while declarations still ask for <c>LocalSystem</c>.
/// </para>
/// <para>
/// CR-3 and CR-13 revision 2. The application itself stays a standard user; the privilege
/// lives in a separate image with its own manifest, and this class is the seam — the same
/// position <c>ElevatedMachinePathRegistry</c> occupies, launched the same way, for the same
/// reason.
/// </para>
/// <para>
/// <b>Arguments in, exit code out, and no channel in between.</b> A pipe or a socket the
/// elevated process listened on would be something an unelevated process could write to; a
/// one-shot child with no listener cannot be talked to after it starts.
/// </para>
/// <para>
/// <b>The service host is resolved, never declared.</b> CR-34 makes it one image for every
/// controllable service in the catalog, so its location is a property of this deployment and
/// is found beside the application — exactly as the helper itself is. Nothing above L1 holds
/// a path to a binary, and the helper resolves the same image independently rather than
/// accepting one from here, which is what keeps the registration verb closed.
/// </para>
/// </remarks>
public sealed class ElevatedServiceRegistry : IServiceRegistry
{
    private const string HelperName = "DevServer.Elevation.exe";

    /// <summary>
    /// The image the helper registers. Named here only to report its absence early.
    /// </summary>
    /// <remarks>
    /// The helper checks for it too and refuses without it. Checking here as well is not
    /// duplication for its own sake: it is the difference between telling the user the
    /// capability is missing before a consent prompt, and raising a prompt that can only be
    /// answered by a failure. The path must match the helper's own constant, subdirectory
    /// included; <c>IsolatedExecutableBehaviourTests</c> compares the two.
    /// </remarks>
    internal const string ServiceHostName = @"ServiceHost\DevServer.ServiceHost.exe";

    /// <inheritdoc />
    public bool LocksInstallRoot => true;

    /// <summary>The token the helper reads as "grant control to nobody".</summary>
    private const string NoController = "-";

    /// <summary>The helper's exit codes. Mirrored here because nothing is shared between them.</summary>
    private const int Ok = 0;
    private const int ServiceHostMissing = 5;
    private const int ServiceAlreadyRegistered = 6;
    private const int ServiceStrandedEntry = 8;

    /// <summary>Windows' own code for "the user dismissed the consent prompt".</summary>
    private const int ElevationCancelled = 1223;

    /// <summary>
    /// How long a start or a stop is waited on before it is reported as not having settled.
    /// </summary>
    /// <remarks>
    /// A bound rather than an indefinite wait, and generous rather than tight: a database
    /// server closing its files cleanly can take most of this, and the alternative to waiting
    /// is reporting a state the machine has not reached. Readiness — whether the tool inside
    /// the host is actually serving — is observed separately and by the caller, because only
    /// the caller knows what the declaration named as evidence.
    /// </remarks>
    private static readonly TimeSpan SettleBound = TimeSpan.FromSeconds(30);

    /// <inheritdoc />
    public ServiceRegistryEntry Query(ServiceName name) => WindowsServiceControl.Query(name.Value);

    /// <inheritdoc />
    public async Task<OperationResult> RegisterAsync(
        ServiceRegistration registration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(registration);

        if (!File.Exists(Path.Combine(InstallationFolder.Path, ServiceHostName)))
        {
            return OperationResult.Failure(Problem.Error(
                ProblemCodes.ServiceHostMissing, component: ServiceHostName));
        }

        var arguments = new List<string>
        {
            "service-register",
            registration.Name.Value,
            registration.DisplayName,
            Word(registration.StartType),
            Word(registration.Account),

            // The account that will be allowed to start and stop it. This process's own,
            // because this process is the one the user is sitting in front of — and because
            // the helper runs under an elevated token that may belong to a different account
            // entirely, so it cannot work this out for itself.
            ControllerSid(),
            registration.WorkingDirectory,
            registration.Executable,

            // The count of declared environment variables (CR-42), so the helper can tell
            // them from the tool's own arguments that follow — both are variable-length, and a
            // count is what keeps a variable from being read as an argument or the reverse.
            // A number rather than a delimiter, because a delimiter can appear in a value.
            registration.Environment.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };

        // Each as one NAME=VALUE element (CR-42). The name cannot contain '=' — Windows does
        // not allow it — so the far side splits on the first one, which lets a value contain
        // as many as it likes. Order is not relied on; the helper reads them all before the
        // arguments begin.
        foreach (var (name, value) in registration.Environment)
        {
            arguments.Add($"{name}={value}");
        }

        arguments.AddRange(registration.Arguments);

        return await RunAsync(
            arguments,
            registration.Name.Value,
            ProblemCodes.ServiceRegistrationFailed,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<OperationResult> DeregisterAsync(
        ServiceName name,
        string installRoot,
        CancellationToken cancellationToken = default) =>
        RunAsync(
            // The root travels as the third argument so the helper can restore the write
            // access registration removed (CR-36), before the removal workflow deletes the
            // files. NoController stands in for "no root to restore" so the position never
            // shifts — the same fixed-position discipline the register verb keeps.
            ["service-deregister", name.Value, string.IsNullOrEmpty(installRoot) ? NoController : installRoot],
            name.Value,
            ProblemCodes.ServiceDeregistrationFailed,
            cancellationToken);

    /// <inheritdoc />
    public async Task<OperationResult> StartAsync(ServiceName name, CancellationToken cancellationToken = default)
    {
        var started = await WindowsServiceControl
            .StartAsync(name.Value, SettleBound, cancellationToken)
            .ConfigureAwait(false);

        return started
            ? OperationResult.Success()
            : OperationResult.Failure(Problem.Error(ProblemCodes.ServiceStartFailed, name.Value));
    }

    /// <inheritdoc />
    public async Task<OperationResult> StopAsync(ServiceName name, CancellationToken cancellationToken = default)
    {
        var stopped = await WindowsServiceControl
            .StopAsync(name.Value, SettleBound, cancellationToken)
            .ConfigureAwait(false);

        return stopped
            ? OperationResult.Success()
            : OperationResult.Failure(Problem.Error(ProblemCodes.ServiceStopFailed, name.Value));
    }

    /// <summary>The account this application is running as, as a security identifier.</summary>
    /// <remarks>
    /// Answers the helper's "grant control to nobody" token when the identity cannot be read.
    /// The registration still happens: a service only an administrator can start is worse than
    /// one the user can start and better than no service at all, and the state is visible the
    /// first time they press start.
    /// </remarks>
    private static string ControllerSid()
    {
        try
        {
            return WindowsIdentity.GetCurrent().User?.Value ?? NoController;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            return NoController;
        }
    }

    /// <summary>The word the declaration format uses, which is the word the helper reads.</summary>
    /// <remarks>
    /// Spelled here rather than taken from <c>Enum.ToString</c>. The helper matches the
    /// declaration's own lowercase-initial words, and a mapping driven by member names would
    /// silently change the wire format the day a member was renamed.
    /// </remarks>
    private static string Word(ServiceStartType startType) => startType switch
    {
        ServiceStartType.Automatic => "automatic",
        ServiceStartType.Disabled => "disabled",
        _ => "manual",
    };

    private static string Word(ServiceAccount account) => account switch
    {
        ServiceAccount.LocalService => "localService",
        ServiceAccount.NetworkService => "networkService",
        _ => "localSystem",
    };

    private static async Task<OperationResult> RunAsync(
        IReadOnlyList<string> arguments,
        string component,
        string failureCode,
        CancellationToken cancellationToken)
    {
        var helper = Path.Combine(InstallationFolder.Path, HelperName);

        if (!File.Exists(helper))
        {
            return OperationResult.Failure(Problem.Error(ProblemCodes.ElevationHelperMissing, component: helper));
        }

        var start = new ProcessStartInfo
        {
            FileName = helper,

            // UseShellExecute is required for the runas verb: the elevation prompt is the
            // shell's, and a process started without it inherits this one's token and would
            // silently do nothing privileged.
            UseShellExecute = true,
            Verb = "runas",
            CreateNoWindow = true,
        };

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(start);

            if (process is null)
            {
                return OperationResult.Failure(Problem.Error(ProblemCodes.ElevationHelperMissing, component: helper));
            }

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

            return Interpret(process.ExitCode, component, failureCode);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ElevationCancelled)
        {
            // Declining the prompt is an ordinary answer, not a failure of the application.
            // CR-13 revision 2 requires elevation to stay refusable: the package is installed
            // and what the user does not have is a service they can control, which is a state
            // to describe rather than a fault to report.
            return OperationResult.Failure(Problem.Warning(ProblemCodes.ElevationDeclined, component));
        }
    }

    /// <summary>Turns the helper's exit code into a reported condition.</summary>
    /// <remarks>
    /// Three of the codes are distinguished because the user's next step differs for each: a
    /// missing host is a deployment fault, an existing entry is the stranded registration
    /// CR-3(a) describes, and a stranded entry left by a failed rollback is the same thing
    /// with the additional fact that this application already tried to clean it up.
    /// </remarks>
    private static OperationResult Interpret(int exitCode, string component, string failureCode) => exitCode switch
    {
        Ok => OperationResult.Success(),

        ServiceHostMissing => OperationResult.Failure(Problem.Error(
            ProblemCodes.ServiceHostMissing, component)),

        ServiceAlreadyRegistered => OperationResult.Failure(Problem.Error(
            ProblemCodes.ServiceAlreadyRegistered, component)),

        ServiceStrandedEntry => OperationResult.Failure(Problem.Critical(
            failureCode,
            component,
            "The helper created an entry and could not remove it again.")),

        _ => OperationResult.Failure(Problem.Error(
            failureCode,
            component,
            $"The helper exited with {exitCode}.")),
    };
}
