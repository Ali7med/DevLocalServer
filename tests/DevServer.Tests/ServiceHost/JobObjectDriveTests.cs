using System.Diagnostics;
using System.Runtime.InteropServices;
using Xunit;

namespace DevServer.Tests.ServiceHost;

/// <summary>
/// CR-37, driven for real: a host that is <em>killed</em> rather than stopped takes its child
/// down with it, instead of leaving a process orphaned and holding its port.
/// </summary>
/// <remarks>
/// <para>
/// The Job Object is interop and cannot be unit-tested — <c>CreateJobObject</c>,
/// <c>AssignProcessToJobObject</c> and the kernel closing a handle on process death are not
/// things a fake can stand in for. So this drives the actual behaviour: it launches the built
/// <c>DevServer.ServiceHost.exe</c> against a long-lived child, finds the child by watching for
/// the new process the host spawns, kills the <em>host</em> (not the child, and not the tree —
/// the whole point is that nothing kills the child directly), and confirms the child is gone.
/// </para>
/// <para>
/// Revert the Job Object and this fails: with no <c>KILL_ON_JOB_CLOSE</c> job holding it, the
/// child outlives the killed host, which is the orphan CR-37 exists to make impossible.
/// </para>
/// <para>
/// The child is found in the process table by its parent, and the host is killed the moment it
/// appears. That is the hardest moment: until 2026-12-23 the host put the child in the job just
/// after starting it, and a kill in between left the child running. It is tried several times,
/// because a gap like that shows itself only sometimes.
/// </para>
/// </remarks>
public sealed class JobObjectDriveTests
{
    private const string ChildName = "ping";

    [Fact]
    public void A_killed_host_takes_its_child_down_with_it()
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            KillAHostTheMomentItsChildAppears();
        }
    }

    private static void KillAHostTheMomentItsChildAppears()
    {
        var host = HostExecutable();
        var child = Path.Combine(Environment.SystemDirectory, "ping.exe");

        Assert.True(File.Exists(child), $"The long-lived child {child} is not present.");

        var working = Path.Combine(Path.GetTempPath(), "devserver-job-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(working);

        var start = new ProcessStartInfo
        {
            FileName = host,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        // ping -n 600 127.0.0.1 runs for ~10 minutes: far longer than this test, so if the
        // child is still alive at the end it is because it was orphaned, not because it
        // finished on its own.
        foreach (var argument in new[] { "--child", child, "--working-directory", working, "--", "-n", "600", "127.0.0.1" })
        {
            start.ArgumentList.Add(argument);
        }

        Process? hostProcess = null;
        var childPids = Array.Empty<int>();

        try
        {
            hostProcess = Process.Start(start)!;

            childPids = WaitForChildrenOf(hostProcess.Id, TimeSpan.FromSeconds(30));

            Assert.True(
                childPids.Length > 0,
                "The host did not start its child; no new ping process appeared within the wait.");

            // Kill the HOST, and only the host — not its tree. Nothing here ends the child; if
            // it dies, the job did it.
            hostProcess.Kill(entireProcessTree: false);
            hostProcess.WaitForExit(TimeSpan.FromSeconds(15));

            Assert.True(
                WaitUntilAllGone(childPids, TimeSpan.FromSeconds(20)),
                $"A child ({string.Join(", ", childPids)}) was still running after the host was killed — it was orphaned.");
        }
        finally
        {
            foreach (var pid in childPids)
            {
                TryKill(pid);
            }

            if (hostProcess is { HasExited: false })
            {
                TryKill(hostProcess.Id);
            }

            hostProcess?.Dispose();

            try
            {
                Directory.Delete(working, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static int[] WaitForChildrenOf(int host, TimeSpan within)
    {
        var deadline = DateTime.UtcNow + within;

        while (DateTime.UtcNow < deadline)
        {
            var appeared = PingProcessIds().Where(pid => ParentOf(pid) == host).ToArray();

            if (appeared.Length > 0)
            {
                return appeared;
            }

            Thread.Yield();
        }

        return [];
    }

    private static bool WaitUntilAllGone(IReadOnlyCollection<int> pids, TimeSpan within)
    {
        var deadline = DateTime.UtcNow + within;

        while (DateTime.UtcNow < deadline)
        {
            if (pids.All(pid => !IsAlive(pid)))
            {
                return true;
            }

            Thread.Sleep(100);
        }

        return false;
    }

    private static HashSet<int> PingProcessIds()
    {
        var ids = new HashSet<int>();

        foreach (var process in Process.GetProcessesByName(ChildName))
        {
            ids.Add(process.Id);
            process.Dispose();
        }

        return ids;
    }

    private static int ParentOf(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            var information = new BasicInformation();

            return NtQueryInformationProcess(
                process.Handle, 0, ref information, Marshal.SizeOf<BasicInformation>(), out _) == 0
                    ? (int)information.ParentId
                    : 0;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInformation
    {
        public IntPtr ExitStatus;
        public IntPtr PebAddress;
        public IntPtr AffinityMask;
        public IntPtr BasePriority;
        public IntPtr Id;
        public IntPtr ParentId;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(
        IntPtr process, int kind, ref BasicInformation information, int length, out int written);

    private static bool IsAlive(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited &&
                   process.ProcessName.Contains(ChildName, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            // No process with that id: it has exited and its entry is gone.
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static void TryKill(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }

    /// <summary>The built host executable, located without a reference to its project.</summary>
    private static string HostExecutable()
    {
        // The framework is part of the path: after a move to a newer one, the old build stays on
        // disk beside the new one and would be found first.
        var tests = new DirectoryInfo(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
        var configuration = tests.Parent?.Name ?? "Debug";
        var output = Path.Combine(SolutionRoot, "src", "DevServer.ServiceHost", "bin", configuration, tests.Name);

        Assert.True(Directory.Exists(output), $"DevServer.ServiceHost has no {configuration} output at {output}.");

        var candidates = Directory.GetFiles(output, "DevServer.ServiceHost.exe", SearchOption.AllDirectories);

        Assert.True(candidates.Length > 0, $"No DevServer.ServiceHost.exe under {output}.");

        return candidates[0];
    }

    private static readonly string SolutionRoot = FindSolutionRoot();

    private static string FindSolutionRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);

        while (current is not null && !File.Exists(Path.Combine(current.FullName, "DevServer.slnx")))
        {
            current = current.Parent;
        }

        Assert.True(current is not null, $"No DevServer.slnx above {AppContext.BaseDirectory}.");

        return current!.FullName;
    }
}
