using System;
using System.IO;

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
/// <b>It never downloads and never executes what it was given.</b> Its verbs change one entry of
/// the machine's search path, and names under .test in the hosts file that lead to this computer, and start or stop
/// the service of one kind of database server.
/// Anything that runs a vendor installer would be a separate verb taking a path the caller has
/// already verified against a published digest, and there is none.
/// </para>
/// <para>
/// Communication is arguments in, exit code out. That is not minimalism for its own sake:
/// a channel the elevated side listens on is a channel an unelevated process can write to,
/// and a one-shot process with no listener cannot be talked to after it starts.
/// </para>
/// </remarks>
internal static class Program
{
    /// <summary>Exit codes. Read by the caller, which owns every user-facing word.</summary>
    internal const int Ok = 0;
    internal const int UnknownVerb = 2;
    internal const int BadArguments = 3;
    internal const int NotWritable = 4;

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
                "machine-path-add" => WithDirectory(args, MachinePath.Add),
                "machine-path-remove" => WithDirectory(args, MachinePath.Remove),

                // CR-70: only names under .test, and only to this computer. See HostNames.
                "host-names-set" => HostNames.Set(args[1..]),

                // CR-107: only a database server that has an installer of its own. See DatabaseService.
                "service-start" => WithDirectory(args, DatabaseService.Start),
                "service-stop" => WithDirectory(args, DatabaseService.Stop),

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

    /// <summary>Runs a verb against its one argument.</summary>
    private static int WithDirectory(string[] args, Func<string, int> verb)
    {
        var directory = args[1];

        return string.IsNullOrWhiteSpace(directory) ? BadArguments : verb(directory);
    }
}
