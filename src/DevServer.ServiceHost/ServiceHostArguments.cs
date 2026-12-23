using System.Collections.Generic;

namespace DevServer.ServiceHost;

/// <summary>
/// Everything a run of this host is told: which executable to run, with which arguments,
/// in which directory. There is nothing else, by design.
/// </summary>
/// <remarks>
/// <para>
/// <b>The service arguments are the whole configuration surface.</b> No file is read, no
/// environment variable is consulted, no registry key is opened. That is not minimalism
/// for its own sake: a host that read a configuration file could be aimed at a different
/// executable by editing that file, whereas a host whose only input is its own image path
/// can only be re-aimed by re-registering the service — an elevated operation (CR-3), and
/// therefore one the user is asked about and one that leaves a record.
/// </para>
/// <para>
/// <b>The arguments must live in the service's image path, not in "Start parameters".</b>
/// Windows passes the image path's command line to the process on every start; the
/// parameters typed into the Services applet are handed to <c>OnStart</c> once and are not
/// persisted. A host configured through the applet would work when a human started it and
/// fail at boot, which is the worst possible failure shape for a service.
/// </para>
/// <para>
/// <b>The grammar:</b>
/// <c>--child &lt;executable&gt; --working-directory &lt;directory&gt; [-- &lt;argument&gt;...]</c>.
/// The two options may appear in either order. Everything after the bare <c>--</c> is
/// passed to the child verbatim, one element per argument — which is why the child's own
/// switches may start with <c>--</c> without ambiguity, and why nothing here has to
/// invent a quoting or escaping rule. `17` §4.4 rule 2 already says a declaration's
/// arguments are a list and never a string; this preserves that all the way to the child.
/// </para>
/// <para>
/// <b>The one thing the registrar must get right</b> is the reverse trip: the SCM stores
/// an image path as a single string that Windows re-splits with <c>CommandLineToArgvW</c>
/// rules, so whoever writes the registration verb quotes each element on the way in.
/// This type is the reader, and a reader cannot repair a badly written path.
/// </para>
/// </remarks>
public sealed class ServiceHostArguments
{
    /// <summary>Names the executable this host will run as its child.</summary>
    public const string ChildOption = "--child";

    /// <summary>Names the directory the child is started in.</summary>
    public const string WorkingDirectoryOption = "--working-directory";

    /// <summary>Sets one environment variable on the child, as <c>NAME=VALUE</c> (CR-42).</summary>
    /// <remarks>
    /// Repeatable, once per variable, and a host option rather than a child argument — so it
    /// appears before <see cref="ChildArgumentSeparator"/>. The value is split on its first
    /// <c>=</c>: an environment variable name cannot contain one, so everything after it is the
    /// value and may contain as many as it likes.
    /// </remarks>
    public const string EnvironmentOption = "--environment";

    /// <summary>Ends this host's own options; everything after it belongs to the child.</summary>
    public const string ChildArgumentSeparator = "--";

    private ServiceHostArguments(
        string childExecutablePath,
        string workingDirectory,
        IReadOnlyList<string> childArguments,
        IReadOnlyDictionary<string, string> environment,
        string? stopEvent,
        string? logFile,
        bool isCommand)
    {
        IsCommand = isCommand;
        StopEvent = stopEvent;
        LogFile = logFile;
        ChildExecutablePath = childExecutablePath;
        WorkingDirectory = workingDirectory;
        ChildArguments = childArguments;
        Environment = environment;
    }

    /// <summary>The executable this host runs and watches.</summary>
    /// <remarks>
    /// <b>Not checked for trust here, and that is deliberate.</b> The caller established
    /// it: the artifact was retrieved unelevated and verified against a published digest
    /// (§12.6, C45) before anything was installed, and the registration that produced this
    /// image path went through the elevated helper (CR-3). A check in this process would
    /// re-read a file the caller already vouched for, from a process that has no digest to
    /// compare it against and no way to know what the file was supposed to be — it would
    /// look like a security boundary while being none, and the next reader would trust it.
    /// Whether the file exists is answered by Windows when the child is started, which is
    /// a diagnosis and not a boundary.
    /// </remarks>
    public string ChildExecutablePath { get; }

    /// <summary>The directory the child is started in.</summary>
    /// <remarks>
    /// Given rather than derived. A service inherits <c>C:\Windows\System32</c> as its
    /// current directory, and a tool that resolves a relative path in its own
    /// configuration — every one of them does — would resolve it there.
    /// </remarks>
    public string WorkingDirectory { get; }

    /// <summary>The child's own arguments, one element per argument, in order.</summary>
    public IReadOnlyList<string> ChildArguments { get; }

    /// <summary>
    /// The environment variables to set on the child before it starts (CR-42), name to value.
    /// </summary>
    /// <remarks>
    /// <b>The whole of what shapes the child's environment, and it comes from the image path.
    /// </b> This host consults no ambient environment variable of its own to decide anything —
    /// the same property as reading no configuration file — so the only variables the child is
    /// given beyond what it inherits are these, which arrived in the image path an elevated
    /// registration wrote. A variable set on the service account's environment by anyone else
    /// cannot reach the child through this list, because nothing here reads that environment.
    /// Empty when the registration declared none, which is every service in the catalog but one.
    /// </remarks>
    public IReadOnlyDictionary<string, string> Environment { get; }

    /// <summary>The grammar, in the form it has to be written into the service image path.</summary>
    public static string Usage =>
        $"{ChildOption} <executable> {WorkingDirectoryOption} <directory> " +
        $"[{EnvironmentOption} NAME=VALUE...] [{StopEventOption} <name>] [{LogOption} <file>] [{CommandOption}] [{ChildArgumentSeparator} <argument>...]";

    /// <summary>The option naming the event that means "running", and whose setting means "stop".</summary>
    public const string StopEventOption = "--stop-event";

    /// <summary>The option naming the file this host writes its own log to.</summary>
    public const string LogOption = "--log";

    /// <summary>Says that the child is a command of the user's own, as typed in a terminal (CR-78).</summary>
    public const string CommandOption = "--command";

    /// <summary>
    /// Whether it is a command and not a server. Everything it says is kept, because it has no log of
    /// its own, and it is started again when it ends after it has worked.
    /// </summary>
    public bool IsCommand { get; }

    /// <summary>
    /// The named event this host holds while its child runs, or <see langword="null"/> when the
    /// Service Control Manager is the one starting and stopping it (CR-49).
    /// </summary>
    public string? StopEvent { get; }

    /// <summary>Where this host logs, or <see langword="null"/> for the event log or console.</summary>
    public string? LogFile { get; }

    /// <summary>Reads the service arguments, or says why they cannot be read.</summary>
    /// <param name="arguments">The arguments as the process received them.</param>
    /// <param name="parsed">The arguments, when the return value is <see langword="true"/>.</param>
    /// <param name="error">Why they could not be read, when the return value is <see langword="false"/>.</param>
    /// <returns><see langword="true"/> when the arguments name a child to run.</returns>
    /// <remarks>
    /// Returns a reason rather than throwing, because the caller is the entry point of a
    /// service: the only useful thing it can do with a bad image path is write the reason
    /// somewhere a human will find it and exit. An exception would carry a stack trace
    /// nobody needs and a message written for a developer.
    /// </remarks>
    public static bool TryParse(
        IReadOnlyList<string> arguments,
        out ServiceHostArguments? parsed,
        out string? error)
    {
        parsed = null;
        error = null;

        string? childExecutablePath = null;
        string? workingDirectory = null;
        string? stopEvent = null;
        string? logFile = null;
        var isCommand = false;
        var childArguments = new List<string>();
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);

        var index = 0;

        for (; index < arguments.Count; index++)
        {
            var token = arguments[index];

            if (token == ChildArgumentSeparator)
            {
                index++;
                break;
            }

            switch (token)
            {
                case ChildOption:
                    if (childExecutablePath is not null)
                    {
                        error = $"{ChildOption} was given more than once.";
                        return false;
                    }

                    if (!TryTakeValue(arguments, ref index, ChildOption, out childExecutablePath, out error))
                    {
                        return false;
                    }

                    break;

                case WorkingDirectoryOption:
                    if (workingDirectory is not null)
                    {
                        error = $"{WorkingDirectoryOption} was given more than once.";
                        return false;
                    }

                    if (!TryTakeValue(arguments, ref index, WorkingDirectoryOption, out workingDirectory, out error))
                    {
                        return false;
                    }

                    break;

                case StopEventOption:
                    if (!TryTakeValue(arguments, ref index, StopEventOption, out stopEvent, out error))
                    {
                        return false;
                    }

                    break;

                case LogOption:
                    if (!TryTakeValue(arguments, ref index, LogOption, out logFile, out error))
                    {
                        return false;
                    }

                    break;

                case CommandOption:
                    isCommand = true;
                    break;

                case EnvironmentOption:
                    if (!TryTakeValue(arguments, ref index, EnvironmentOption, out var variable, out error))
                    {
                        return false;
                    }

                    // Split on the first '=', because a name cannot contain one and a value
                    // may. A missing separator or an empty name is refused rather than guessed
                    // at: a host that quietly dropped a malformed variable would start the tool
                    // without the setting the registration went to the trouble of writing in,
                    // and the failure would surface as the tool misbehaving with no cause on
                    // screen.
                    var separator = variable!.IndexOf('=', StringComparison.Ordinal);

                    if (separator <= 0)
                    {
                        error = $"{EnvironmentOption} was given '{variable}', which is not NAME=VALUE.";
                        return false;
                    }

                    var variableName = variable[..separator];

                    if (!environment.TryAdd(variableName, variable[(separator + 1)..]))
                    {
                        error = $"{EnvironmentOption} set '{variableName}' more than once.";
                        return false;
                    }

                    break;

                default:
                    // Refused rather than ignored, for the same reason DevServer.Elevation
                    // refuses an unrecognised verb: a host that silently drops what it does
                    // not understand runs a child that is not the one the image path
                    // describes, and nobody finds out until the tool misbehaves.
                    error = $"'{token}' is not an option this host understands.";
                    return false;
            }
        }

        for (; index < arguments.Count; index++)
        {
            childArguments.Add(arguments[index]);
        }

        if (childExecutablePath is null)
        {
            error = $"{ChildOption} was not given.";
            return false;
        }

        if (workingDirectory is null)
        {
            // Not defaulted to the child's own directory, tempting as that is. A default
            // would be right for most tools and quietly wrong for one, and the wrongness
            // would surface as a tool failing to find its data — a symptom nobody traces
            // back to a default nobody wrote down.
            error = $"{WorkingDirectoryOption} was not given.";
            return false;
        }

        parsed = new ServiceHostArguments(
            childExecutablePath, workingDirectory, childArguments, environment, stopEvent, logFile, isCommand);
        return true;
    }

    private static bool TryTakeValue(
        IReadOnlyList<string> arguments,
        ref int index,
        string option,
        out string? value,
        out string? error)
    {
        value = null;
        error = null;

        if (index + 1 >= arguments.Count)
        {
            error = $"{option} was given without a value.";
            return false;
        }

        index++;
        var candidate = arguments[index];

        if (string.IsNullOrWhiteSpace(candidate))
        {
            error = $"{option} was given an empty value.";
            return false;
        }

        value = candidate;
        return true;
    }
}
