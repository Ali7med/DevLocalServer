using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using DevServer.Core.Results;
using DevServer.Infrastructure.Paths;

namespace DevServer.Infrastructure.Discovery;

/// <summary>Runs one instruction of the small program that may change Windows, after Windows asked the user.</summary>
internal static class ElevatedHelper
{
    private const string Name = "DevServer.Elevation.exe";

    private const int ElevationCancelled = 1223;

    /// <param name="refused">What to report when it ran and could not do it.</param>
    public static async Task<OperationResult> RunAsync(
        string verb,
        IEnumerable<string> arguments,
        string refused,
        string component,
        CancellationToken cancellationToken)
    {
        var helper = Path.Combine(InstallationFolder.Path, Name);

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

        start.ArgumentList.Add(verb);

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

            return process.ExitCode == 0
                ? OperationResult.Success()
                : OperationResult.Failure(Problem.Error(refused, component, $"The helper exited with {process.ExitCode}."));
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ElevationCancelled)
        {
            // Declining the prompt is an ordinary answer, not a failure of the application.
            return OperationResult.Failure(Problem.Warning(ProblemCodes.ElevationDeclined, component));
        }
    }
}
