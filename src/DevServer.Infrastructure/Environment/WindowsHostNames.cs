using System.IO;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Discovery;

/// <summary>Reads the Windows hosts file, and has it changed by the elevated helper (CR-70).</summary>
internal sealed class WindowsHostNames : IHostNames
{
    /// <summary>What the helper takes for "no names".</summary>
    private const string None = "-";

    /// <summary>How the helper's block begins.</summary>
    private const string Mark = "# DevServer: start";

    private readonly string _file;
    private readonly ILogger<WindowsHostNames> _log;

    public WindowsHostNames(ILogger<WindowsHostNames> log)
        : this(Path.Combine(System.Environment.SystemDirectory, "drivers", "etc", "hosts"), log)
    {
    }

    internal WindowsHostNames(string file, ILogger<WindowsHostNames> log)
    {
        _file = file;
        _log = log;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Missing(IReadOnlyCollection<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);

        if (names.Count == 0)
        {
            return [];
        }

        var here = Read().Split('\n')
            .Select(line => line.Split('#')[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length > 1 && parts[0] == "127.0.0.1")
            .SelectMany(parts => parts.Skip(1))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return [.. names.Where(name => !here.Contains(name))];
    }

    /// <inheritdoc />
    public bool HasAny() => Read().Contains(Mark, StringComparison.Ordinal);

    /// <inheritdoc />
    public Task<OperationResult> SetAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(names);

        return ElevatedHelper.RunAsync(
            "host-names-set", names.Count == 0 ? [None] : names, ProblemCodes.HostNamesNotWritable, _file, cancellationToken);
    }

    private string Read()
    {
        try
        {
            return File.Exists(_file) ? File.ReadAllText(_file, Encoding.Latin1) : string.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "{File} could not be read", _file);
            return string.Empty;
        }
    }
}
