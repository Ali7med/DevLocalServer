using System;
using System.IO;
using System.Linq;

namespace DevServer.Elevation;

/// <summary>
/// The elevated helper: one verb per run, no state, no network.
/// </summary>
/// <remarks>
/// <para>
/// CR-13 revision 2. Everything here runs with administrative privilege, so the list of
/// things it can be asked to do is deliberately short and closed. An unrecognised verb is
/// refused rather than interpreted — a helper that accepted a general instruction would be
/// an elevated interpreter, which is the shape this design exists to avoid.
/// </para>
/// <para>
/// <b>It never downloads and never executes what it was given.</b> The four verbs below edit
/// the machine environment block and create or remove one service entry. Registering is not
/// executing: the image path is written for Windows to launch later, and no process is
/// started here. Anything that runs a vendor installer will be a separate verb taking a path
/// the caller has already verified against a published digest, and it is not implemented yet.
/// </para>
/// <para>
/// <b>The two service verbs are closed in three places at once</b> (CR-3, CR-34). The image
/// is resolved beside this executable rather than taken from an argument, because there is
/// exactly one service host; the name must carry the prefix this application derives, so
/// neither verb can be aimed at a service it did not install; and the start type and account
/// come from closed sets rather than being passed through to the platform. Take any one of
/// those away and what is left is a general-purpose service installer that runs elevated on
/// behalf of an unelevated caller.
/// </para>
/// <para>
/// Communication is arguments in, exit code out. That is not minimalism for its own sake:
/// a channel the elevated side listens on is a channel an unelevated process can write to,
/// and a one-shot process with no listener cannot be talked to after it starts.
/// </para>
/// </remarks>
internal static class Program
{
    private const string Variable = "PATH";

    /// <summary>Exit codes. Read by the caller, which owns every user-facing word.</summary>
    internal const int Ok = 0;
    internal const int UnknownVerb = 2;
    internal const int BadArguments = 3;
    internal const int NotWritable = 4;

    /// <summary>The one image every controllable service is registered as (CR-34).</summary>
    /// <remarks>
    /// Resolved beside this executable and never taken from an argument. That is the
    /// difference between a verb that registers <em>this project's service host</em> and a
    /// verb that will register any executable an unelevated caller names — and the second is
    /// a privilege-escalation primitive wearing a consent prompt that says nothing about
    /// which file it is for. CR-34 makes the restriction free: there is exactly one image.
    /// </remarks>
    /// <remarks>
    /// <b>In its own subdirectory, and that is not tidiness.</b> The host carries the hosting
    /// package's assemblies while this helper carries none, so laying both flat would mix one
    /// image's dependency set into the other's directory and make "what does the elevated
    /// helper's folder contain" a question with a long and changing answer. A relative path
    /// composed from <see cref="AppContext.BaseDirectory"/> is still not an argument, which is
    /// the property that matters.
    /// </remarks>
    private const string ServiceHostName = @"ServiceHost\DevServer.ServiceHost.exe";

    /// <summary>The generic service host is not beside this helper.</summary>
    internal const int ServiceHostMissing = 5;

    /// <summary>An entry already exists under that name.</summary>
    internal const int ServiceAlreadyRegistered = 6;

    /// <summary>The Service Control Manager refused the operation.</summary>
    internal const int ServiceOperationFailed = 7;

    /// <summary>A registration failed and what it created could not be taken back.</summary>
    /// <remarks>
    /// Distinct from <see cref="ServiceOperationFailed"/> because the caller's advice differs:
    /// this is the stranded entry CR-3(a) describes, and the user needs to be told a name to
    /// look for rather than told to try again.
    /// </remarks>
    internal const int ServiceStrandedEntry = 8;

    /// <summary>The token that stands in for "grant control to nobody".</summary>
    /// <remarks>
    /// A placeholder rather than an omitted argument, so every run of a verb has the same
    /// number of arguments in the same positions. Positional arguments that shift depending
    /// on what was supplied are how a working directory ends up read as an executable.
    /// </remarks>
    private const string NoController = "-";

    private static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            return BadArguments;
        }

        try
        {
            return args[0] switch
            {
                "machine-path-add" => WithDirectory(args, Add),
                "machine-path-remove" => WithDirectory(args, Remove),

                // CR-3: registration and deregistration go through this helper and nowhere
                // else. Closed like the two above — fixed positions, a checked name, a start
                // type and an account from closed sets, and an image this process resolves
                // rather than accepts.
                "service-register" => Register(args),
                "service-deregister" => Deregister(args),

                // CR-70: only names under .test, and only to this computer. See HostNames.
                "host-names-set" => HostNames.Set(args[1..]),

                _ => UnknownVerb,
            };
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // The one failure worth distinguishing: the process is elevated and the write
            // still did not land. The caller turns this into a sentence; nothing is printed
            // here because there is no console to print to.
            return NotWritable;
        }
    }

    /// <summary>Runs one of the two search-path verbs against its one argument.</summary>
    private static int WithDirectory(string[] args, Func<string, int> verb)
    {
        var directory = args[1];

        return string.IsNullOrWhiteSpace(directory) ? BadArguments : verb(directory);
    }

    /// <summary>
    /// Registers the service host against one installed tool.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>service-register &lt;name&gt; &lt;displayName&gt; &lt;startType&gt; &lt;account&gt;
    /// &lt;controllerSid&gt; &lt;workingDirectory&gt; &lt;executable&gt; &lt;environmentCount&gt;
    /// [NAME=VALUE...] [argument...]</c>
    /// </para>
    /// <para>
    /// <b>The environment block (CR-42) is fixed-width by count, not delimited.</b>
    /// <c>environmentCount</c> declared variables follow the executable, each one NAME=VALUE,
    /// and the tool's own arguments follow them. Both are variable-length, so a count is what
    /// keeps a variable from being read as an argument — a delimiter would be a token a value
    /// could contain. The variables are written into the image path as <c>--environment</c>
    /// host options; nothing an unelevated caller sets on the service account's own environment
    /// reaches the child, because the host reads only its image path.
    /// </para>
    /// <para>
    /// Every fixed position is checked before anything is created, and three of them are
    /// checked against closed sets rather than passed through: the name must carry the prefix
    /// this application derives (CR-34 consequence 2), the start type must be one of three,
    /// and the account must be one of the three built-in service accounts. A helper that
    /// accepted an arbitrary name could be aimed at a service this application never
    /// installed, and one that accepted an arbitrary account would be asked for a password.
    /// </para>
    /// <para>
    /// The trailing arguments are the tool's own, one element each, and they are quoted into
    /// the image path here. The Service Control Manager stores an image path as a single
    /// string that Windows re-splits with <c>CommandLineToArgvW</c> rules, so this is the one
    /// place a list becomes a string — and the reader on the other side cannot repair a badly
    /// written one.
    /// </para>
    /// </remarks>
    private static int Register(string[] args)
    {
        // Nine fixed positions. The ninth is the count of declared environment variables
        // (CR-42): the tool's own arguments are variable-length and so are the variables, so
        // a count is what keeps the boundary between them unambiguous — the alternative, a
        // delimiter, is a token that can appear in a value.
        const int fixedArguments = 9;

        if (args.Length < fixedArguments)
        {
            return BadArguments;
        }

        var name = args[1];
        var displayName = args[2];
        var account = args[4];
        var controllerSid = args[5];
        var workingDirectory = args[6];
        var executable = args[7];

        if (!IsOurs(name) ||
            string.IsNullOrWhiteSpace(displayName) ||
            string.IsNullOrWhiteSpace(workingDirectory) ||
            string.IsNullOrWhiteSpace(executable) ||
            !ServiceControlManager.TryStartType(args[3], out var startType) ||
            !ServiceControlManager.Accounts.TryGetValue(account, out var windowsAccount) ||
            !int.TryParse(args[8], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var environmentCount) ||
            environmentCount < 0 ||
            fixedArguments + environmentCount > args.Length)
        {
            return BadArguments;
        }

        // The variables sit between the count and the tool's arguments, each one NAME=VALUE.
        // Every one must carry a non-empty name before its first '=' — a malformed element is
        // refused rather than written into the image path, because the reader on the other
        // side cannot repair a badly written one.
        var environment = args.Skip(fixedArguments).Take(environmentCount).ToArray();

        foreach (var variable in environment)
        {
            var separator = variable.IndexOf('=', StringComparison.Ordinal);

            if (separator <= 0)
            {
                return BadArguments;
            }
        }

        var childArguments = args.Skip(fixedArguments + environmentCount);

        var host = Path.Combine(AppContext.BaseDirectory, ServiceHostName);

        if (!File.Exists(host))
        {
            return ServiceHostMissing;
        }

        var created = ServiceControlManager.Create(
            name,
            displayName,
            startType,
            windowsAccount,
            ImagePath(host, executable, workingDirectory, environment, childArguments),
            controllerSid == NoController ? null : controllerSid);

        // CR-36: with the service created under LocalSystem out of a root the interactive user
        // can write, tighten the root so that user can no longer replace the binary. After the
        // service exists and best-effort — this is defence-in-depth, and failing a registration
        // the user asked for because a DACL could not be tightened would deny them a working
        // service to close an exposure the catalog already shipped with (`17` §3.5). The
        // matching loosen is service-deregister's, and it runs before the removal deletes.
        if (created == Ok && controllerSid != NoController)
        {
            _ = InstallRootAccess.Tighten(workingDirectory, controllerSid);
        }

        return created;
    }

    /// <summary>
    /// Takes one service entry off the machine, and restores the installed root's write access.
    /// </summary>
    /// <remarks>
    /// <c>service-deregister &lt;name&gt; [&lt;installRoot&gt;]</c>. The root is optional and is
    /// supplied by the removal workflow, which is the only caller with files to delete
    /// afterwards. <b>Loosening is what makes the removal path whole (CR-36):</b> registration
    /// denied the interactive user write to the root, so an unelevated deletion cannot touch it
    /// until this — elevated, and ahead of the deletion in the workflow — takes the denial back
    /// off. It runs before the entry is deleted, so that a failure to restore write refuses the
    /// deregistration cleanly rather than letting the machine reach a state where the entry is
    /// gone and the files cannot be.
    /// </remarks>
    private static int Deregister(string[] args)
    {
        if (!IsOurs(args[1]))
        {
            return BadArguments;
        }

        // Reported as a deregistration failure, which is what it is: the removal workflow
        // deregisters before it deletes and refuses to delete if this step reports a problem,
        // so a root that could not be made writable stops the removal with the machine
        // unchanged rather than half-removed.
        if (args.Length > 2 && args[2] != NoController && !InstallRootAccess.Loosen(args[2]))
        {
            return ServiceOperationFailed;
        }

        return ServiceControlManager.Delete_(args[1]);
    }

    /// <summary>
    /// Whether a name is one this application derives.
    /// </summary>
    /// <remarks>
    /// The containment that makes these two verbs closed rather than general. Duplicated from
    /// <c>ServiceName.Prefix</c> on the unelevated side rather than shared, for the reason
    /// <see cref="Same"/> is duplicated: this executable references nothing on purpose, and
    /// the alternative to eleven characters of duplication is an elevated image with a
    /// dependency graph.
    /// </remarks>
    private static bool IsOurs(string? name) =>
        !string.IsNullOrWhiteSpace(name) &&
        name.Length > 10 &&
        name.StartsWith("DevServer_", StringComparison.Ordinal) &&
        name.IndexOfAny(['/', '\\']) < 0;

    /// <summary>
    /// The command line Windows will store and later re-split.
    /// </summary>
    /// <remarks>
    /// The grammar is the host's:
    /// <c>--child &lt;executable&gt; --working-directory &lt;directory&gt;
    /// [--environment NAME=VALUE...] [-- &lt;argument&gt;...]</c>. The environment options are
    /// the host's own and precede the bare separator; everything after the separator is the
    /// tool's, one element per argument — which is what keeps `17` §3.5 rule 2's "arguments
    /// are a list, never a string" true from the declaration all the way to the running
    /// process.
    /// </remarks>
    private static string ImagePath(
        string host,
        string executable,
        string workingDirectory,
        IEnumerable<string> environment,
        IEnumerable<string> arguments)
    {
        var line = new System.Text.StringBuilder()
            .Append(Quote(host))
            .Append(" --child ").Append(Quote(executable))
            .Append(" --working-directory ").Append(Quote(workingDirectory));

        // The declared environment (CR-42), each variable a single --environment NAME=VALUE
        // element quoted exactly as every other element is. A host option, so it goes before
        // the bare -- that ends the host's own options and hands the rest to the child.
        foreach (var variable in environment)
        {
            line.Append(" --environment ").Append(Quote(variable));
        }

        var separated = false;

        foreach (var argument in arguments)
        {
            if (!separated)
            {
                line.Append(" --");
                separated = true;
            }

            line.Append(' ').Append(Quote(argument));
        }

        return line.ToString();
    }

    /// <summary>
    /// Quotes one element so <c>CommandLineToArgvW</c> gives it back unchanged.
    /// </summary>
    /// <remarks>
    /// The rule is the awkward one Windows actually implements: a run of backslashes is
    /// literal unless a quote follows it, in which case each backslash must be doubled and
    /// the quote escaped. Every element is quoted whether or not it contains a space, because
    /// a rule with an exception is a rule with a case nobody tested — and the element that
    /// would have needed the exception is a path with a trailing backslash, which is exactly
    /// what a working directory is.
    /// </remarks>
    private static string Quote(string value)
    {
        var quoted = new System.Text.StringBuilder(value.Length + 2).Append('"');
        var backslashes = 0;

        foreach (var character in value)
        {
            if (character == '\\')
            {
                backslashes++;
                continue;
            }

            if (character == '"')
            {
                quoted.Append('\\', (backslashes * 2) + 1);
            }
            else
            {
                quoted.Append('\\', backslashes);
            }

            backslashes = 0;
            quoted.Append(character);
        }

        // The closing quote counts as a following quote for the run that precedes it.
        return quoted.Append('\\', backslashes * 2).Append('"').ToString();
    }

    /// <summary>
    /// Puts the directory at the front of the machine block.
    /// </summary>
    /// <remarks>
    /// <b>Front, and this is the one place where front actually means first.</b> Windows
    /// resolves the machine block before the user block, so prepending here is what makes
    /// the requested version the one a shell runs — which prepending to the user block
    /// could never do (CR-32).
    /// </remarks>
    private static int Add(string directory)
    {
        var kept = Entries().Where(entry => !Same(entry, directory));

        Write(new[] { directory }.Concat(kept));

        return Ok;
    }

    /// <summary>Takes the directory off the machine block, if it is there.</summary>
    /// <remarks>
    /// Absent is success. The requested state is the state that holds, and a second removal
    /// reporting failure would read as a defect.
    /// </remarks>
    private static int Remove(string directory)
    {
        var entries = Entries();
        var kept = entries.Where(entry => !Same(entry, directory)).ToArray();

        if (kept.Length != entries.Length)
        {
            Write(kept);
        }

        return Ok;
    }

    private static string[] Entries() =>
        (Environment.GetEnvironmentVariable(Variable, EnvironmentVariableTarget.Machine) ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static void Write(System.Collections.Generic.IEnumerable<string> entries) =>
        Environment.SetEnvironmentVariable(
            Variable,
            string.Join(Path.PathSeparator, entries),
            EnvironmentVariableTarget.Machine);

    /// <summary>Whether two entries name the same directory.</summary>
    /// <remarks>
    /// Duplicated from the unelevated side rather than shared, because sharing it would mean
    /// referencing a project — and this executable references nothing on purpose. Eleven
    /// lines of duplication is the price of an elevated image whose entire dependency set is
    /// the base library.
    /// </remarks>
    private static bool Same(string left, string right) =>
        string.Equals(
            left.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            right.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);
}
