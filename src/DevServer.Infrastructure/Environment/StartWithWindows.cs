using System.IO;
using System.Security;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace DevServer.Infrastructure.Discovery;

/// <summary>Keeps the entry in the list of programs that Windows starts for the signed-in user.</summary>
public sealed class StartWithWindows : IStartWithWindows
{
    /// <summary>What it is started with then, so that it opens behind its icon and not in front of the user.</summary>
    public const string QuietArgument = "--quiet";

    /// <summary>The name of the entry. The uninstaller removes it (installer/DevServer.iss).</summary>
    private const string Name = "DevServer";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>Where Task Manager writes down what the user turned off there.</summary>
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    private readonly ILogger<StartWithWindows> _log;
    private readonly string _root;
    private readonly string? _program;

    public StartWithWindows(ILogger<StartWithWindows> log)
        : this(log, string.Empty, System.Environment.ProcessPath)
    {
    }

    /// <summary>For a test, which must never write the list of whoever runs it.</summary>
    internal StartWithWindows(ILogger<StartWithWindows> log, string root, string? program)
    {
        _log = log;
        _root = root;
        _program = program;
    }

    /// <inheritdoc />
    public bool IsOn
    {
        get
        {
            try
            {
                using var run = Registry.CurrentUser.OpenSubKey(_root + RunKey);

                // An entry of another copy opens that one, so it is no answer about this one.
                if (run?.GetValue(Name) is not string command || !string.Equals(command, Command, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                using var approved = Registry.CurrentUser.OpenSubKey(_root + ApprovedKey);

                // An odd first byte is how Task Manager says that it is turned off.
                return approved?.GetValue(Name) is not byte[] { Length: > 0 } state || state[0] % 2 == 0;
            }
            catch (Exception ex) when (IsExpected(ex))
            {
                _log.LogWarning(ex, "Whether DevServer starts with Windows could not be read");
                return false;
            }
        }
    }

    /// <inheritdoc />
    public OperationResult Set(bool isOn)
    {
        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(_root + RunKey);

            if (isOn && _program is not null)
            {
                run.SetValue(Name, Command);
            }
            else
            {
                run.DeleteValue(Name, throwOnMissingValue: false);
            }

            // What was turned off in Task Manager would otherwise stay off.
            using var approved = Registry.CurrentUser.OpenSubKey(_root + ApprovedKey, writable: true);
            approved?.DeleteValue(Name, throwOnMissingValue: false);

            return IsOn == isOn ? OperationResult.Success() : OperationResult.Failure(Problem.Error(ProblemCodes.StartWithWindowsUnwritable));
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            _log.LogError(ex, "Whether DevServer starts with Windows could not be changed");
            return OperationResult.Failure(Problem.Error(ProblemCodes.StartWithWindowsUnwritable, detail: ex.Message));
        }
    }

    private string Command => $"\"{_program}\" {QuietArgument}";

    private static bool IsExpected(Exception ex) => ex is IOException or SecurityException or UnauthorizedAccessException;
}
