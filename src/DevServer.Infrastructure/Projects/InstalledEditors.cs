using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using DevServer.Core.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace DevServer.Infrastructure.Projects;

/// <summary>Finds the programs people write code in where they are installed, and opens a folder in them.</summary>
internal sealed class InstalledEditors : IEditors
{
    private readonly IEditorSource _known;
    private readonly ILogger<InstalledEditors> _log;

    /// <summary>What Windows runs for a program's name, as a command.</summary>
    private readonly Func<string, string?> _command;

    /// <summary>What a place that begins with a variable of Windows is here.</summary>
    private readonly Func<string, string> _expand;

    public InstalledEditors(IEditorSource known, ILogger<InstalledEditors> log)
        : this(known, log, CommandOf, System.Environment.ExpandEnvironmentVariables)
    {
    }

    internal InstalledEditors(IEditorSource known, ILogger<InstalledEditors> log, Func<string, string?> command, Func<string, string> expand)
    {
        _known = known;
        _log = log;
        _command = command;
        _expand = expand;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Editor>> FindAsync(CancellationToken cancellationToken = default)
    {
        var known = await _known.ReadAsync(cancellationToken).ConfigureAwait(false);

        return await Task.Run(
            () => (IReadOnlyList<Editor>)[.. known.Select(Locate).OfType<Editor>()], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Where its installer puts it, and otherwise where Windows was told that it is, which is how one in a folder of its own is found.</summary>
    private Editor? Locate(KnownEditor editor)
    {
        try
        {
            // Two versions beside each other: the one that came last.
            var path = editor.Places
                .SelectMany(place => Folders(_expand(place)))
                .Select(folder => Path.Combine(folder, editor.Program))
                .Where(File.Exists)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault() ?? ProgramIn(_command(editor.Program), editor.Program);

            return path is null ? null : new Editor(editor.Id, editor.Name, path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            _log.LogWarning(ex, "{Editor} could not be looked for", editor.Name);
            return null;
        }
    }

    /// <summary>The folders a place stands for. None for a variable that Windows does not have.</summary>
    private static IEnumerable<string> Folders(string place)
    {
        var parts = place.Split('/', '\\');

        if (!Path.IsPathFullyQualified(parts[0] + '\\'))
        {
            return [];
        }

        IEnumerable<string> found = [parts[0] + '\\'];

        foreach (var part in parts.Skip(1).Where(part => part.Length > 0))
        {
            found = part.Contains('*', StringComparison.Ordinal)
                ? found.Where(Directory.Exists).SelectMany(folder => Directory.EnumerateDirectories(folder, part)).ToList()
                : found.Select(folder => Path.Combine(folder, part));
        }

        return found;
    }

    /// <summary>The program in <c>"C:\...\program.exe" "%1"</c>. Only when it is the one that was asked about, and is there.</summary>
    private static string? ProgramIn(string? command, string program)
    {
        var path = command is null ? null
            : command.StartsWith('"') ? command.Split('"', 3)[1]
            : command.Split(' ', 2)[0];

        return path is not null && Path.IsPathFullyQualified(path) && File.Exists(path) &&
            string.Equals(Path.GetFileName(path), program, StringComparison.OrdinalIgnoreCase)
                ? path
                : null;
    }

    /// <summary>From the user's own part of Windows' settings, which is the only one this application reads.</summary>
    private static string? CommandOf(string program)
    {
        using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\Applications\{program}\shell\open\command", writable: false);

        return key?.GetValue(null) as string;
    }

    /// <inheritdoc />
    public bool Open(Editor editor, string folder)
    {
        ArgumentNullException.ThrowIfNull(editor);

        if (!Directory.Exists(folder))
        {
            return false;
        }

        try
        {
            Process.Start(Compose(editor, folder))?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException)
        {
            _log.LogWarning(ex, "{Editor} could not be started", editor.Name);
            return false;
        }
    }

    /// <summary>The folder is handed over as one argument, whatever it is called.</summary>
    internal static ProcessStartInfo Compose(Editor editor, string folder) =>
        new(editor.Path) { WorkingDirectory = folder, UseShellExecute = false, ArgumentList = { folder } };
}
