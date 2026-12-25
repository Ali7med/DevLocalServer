using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.App.Services;

/// <summary>Opens a terminal for a Project (CR-58).</summary>
public interface ITerminalService
{
    /// <summary>False when Windows would not open it, usually because the folder is gone.</summary>
    bool Open(ProjectToolset toolset);
}

/// <summary>A command prompt in the Project's folder that finds the Project's tools first.</summary>
/// <remarks>
/// The command prompt and not PowerShell: Windows blocks PowerShell scripts by default, and Node's
/// <c>npm</c> is one there. Windows shows it in Windows Terminal where that is the default. Only
/// this window's search path changes, never the user's.
/// </remarks>
public sealed class TerminalService : ITerminalService
{
    /// <summary>The quotes hold the window's title, without which "start" takes the program for one.</summary>
    private const string NewWindow = "/D /C start \"DevServer\" cmd.exe";

    /// <inheritdoc />
    public bool Open(ProjectToolset toolset)
    {
        ArgumentNullException.ThrowIfNull(toolset);

        try
        {
            Process.Start(Compose(toolset))?.Dispose();
            return true;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    internal static ProcessStartInfo Compose(ProjectToolset toolset)
    {
        // Started by a second, hidden prompt, because "start" always gives a new window. Started
        // directly it would share the window DevServer itself was started from, if there is one.
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            WorkingDirectory = toolset.Location,
            UseShellExecute = false,
            CreateNoWindow = true,
            Arguments = NewWindow,
        };

        start.Environment[SearchPath.Variable] = SearchPath.Compose(
            toolset.Tools.Select(tool => tool.Directory),
            Environment.GetEnvironmentVariable(SearchPath.Variable),
            toolset.OtherVersions);

        // What this terminal uses, said once. The prompt would run anything after an "&", so only
        // plain names and versions are passed to it.
        var tools = string.Join(", ", toolset.Tools.Select(tool => $"{tool.Name} {tool.Version}").Where(IsPlain));

        if (tools.Length > 0)
        {
            start.Arguments += $" /K echo {tools}";
        }

        return start;
    }

    private static bool IsPlain(string text) =>
        text.All(character => char.IsAsciiLetterOrDigit(character) || character is ' ' or '.' or '-' or '+');
}
