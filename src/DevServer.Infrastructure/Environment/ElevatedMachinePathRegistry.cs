using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Infrastructure.Discovery;

/// <summary>
/// Edits the machine search path by launching the elevated helper.
/// </summary>
/// <remarks>
/// <para>
/// CR-13 revision 2. The application itself stays a standard user; the privilege lives in a
/// separate image with its own manifest, and this class is the seam between them.
/// </para>
/// <para>
/// <b>Arguments in, exit code out, and no channel in between.</b> A pipe or a socket the
/// elevated process listened on would be something an unelevated process could write to;
/// a one-shot child with no listener cannot be talked to after it starts.
/// </para>
/// </remarks>
public sealed class ElevatedMachinePathRegistry : IMachinePathRegistry
{
    private const string Variable = "PATH";
    private const string HelperName = "DevServer.Elevation.exe";

    /// <summary>The helper's exit codes. Mirrored here because nothing is shared between them.</summary>
    private const int Ok = 0;
    private const int NotWritable = 4;

    /// <summary>Windows' own code for "the user dismissed the consent prompt".</summary>
    private const int ElevationCancelled = 1223;

    /// <inheritdoc />
    public bool Contains(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        return (System.Environment.GetEnvironmentVariable(Variable, EnvironmentVariableTarget.Machine) ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(entry => string.Equals(
                entry.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase));
    }

    /// <inheritdoc />
    public Task<OperationResult> RegisterAsync(string directory, CancellationToken cancellationToken = default) =>
        RunAsync("machine-path-add", directory, cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult> RemoveAsync(string directory, CancellationToken cancellationToken = default) =>
        RunAsync("machine-path-remove", directory, cancellationToken);

    private static Task<OperationResult> RunAsync(string verb, string directory, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        return ElevatedHelper.RunAsync(verb, [directory], ProblemCodes.MachinePathNotWritable, directory, cancellationToken);
    }
}
