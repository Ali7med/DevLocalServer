using System.ComponentModel;
using System.Diagnostics;
using DevServer.Infrastructure.Paths;

namespace DevServer.Infrastructure.Discovery;

/// <summary>The program AI tools start (CR-74), seen from outside.</summary>
public static class AiProgram
{
    private const string Name = "DevServer.Mcp";

    /// <summary>
    /// Ends the ones that run from this installation. An AI tool keeps one open for hours, and its files
    /// could not be replaced meanwhile. It holds nothing that could be lost, and the tool starts it again.
    /// </summary>
    /// <returns>False when one is still there.</returns>
    public static async Task<bool> EndAsync(CancellationToken cancellationToken = default)
    {
        var folder = Path.Combine(InstallationFolder.Path, "Mcp") + Path.DirectorySeparatorChar;
        var ended = true;

        foreach (var process in Process.GetProcessesByName(Name))
        {
            using (process)
            {
                try
                {
                    if (process.MainModule?.FileName is not { } file || !file.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    process.Kill();
                    await process.WaitForExitAsync(cancellationToken).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
                }
                catch (InvalidOperationException)
                {
                    // It ended by itself.
                }
                catch (Exception ex) when (ex is Win32Exception or TimeoutException)
                {
                    ended = false;
                }
            }
        }

        return ended;
    }
}
