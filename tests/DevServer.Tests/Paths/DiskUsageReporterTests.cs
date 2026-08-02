using System.Security.AccessControl;
using System.Security.Principal;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using DevServer.Infrastructure.Paths;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Paths;

/// <summary>
/// The measurement itself: what it counts, and what it says about what it could not count.
/// </summary>
/// <remarks>
/// <para>
/// Driven against a real directory tree rather than an abstraction over one. The whole
/// value of this type is how it behaves when the file system refuses — a seam in front of
/// the file system would be a seam that never refuses, and the tests would then assert the
/// double's manners instead of the capability's.
/// </para>
/// <para>
/// The refusal is arranged with a deny entry for the account running the tests, applied to
/// a directory that account owns. It costs no privilege, it is removed before the temporary
/// directory is deleted, and it is the only way to observe the one outcome that matters:
/// that a folder which cannot be read is reported and never reported as zero bytes.
/// </para>
/// </remarks>
public sealed class DiskUsageReporterTests
{
    [Fact]
    public async Task Every_file_under_the_area_is_counted_at_every_depth()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);

        Write(Path.Combine(paths.PackagesDirectory, "top.bin"), 100);
        Write(Path.Combine(paths.PackagesDirectory, "mysql", "8.4.0", "bin", "server.bin"), 250);
        Write(Path.Combine(paths.PackagesDirectory, "mysql", "8.4.0", "share", "data.bin"), 400);

        var result = await new DiskUsageReporter(paths).MeasureAsync(DiskArea.InstalledPackages);

        Assert.True(result.IsSuccess);
        Assert.Equal(750, result.Value);

        // A complete measurement reports nothing. That is what makes the presence of a
        // problem meaningful to a caller: it says the figure beside it is qualified.
        Assert.Empty(result.Problems);
    }

    [Fact]
    public async Task The_two_areas_are_measured_apart()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);

        Write(Path.Combine(paths.PackagesDirectory, "installed.bin"), 64);
        Write(Path.Combine(paths.DefaultDownloadDirectory, "downloaded.bin"), 32);

        var reporter = new DiskUsageReporter(paths);

        // Each area answers for its own root and nothing else. The roots come from IAppPaths,
        // so a user who moved their download directory is measured where their artifacts
        // actually are rather than where a second copy of the layout expected them.
        Assert.Equal(64, (await reporter.MeasureAsync(DiskArea.InstalledPackages)).Value);
        Assert.Equal(32, (await reporter.MeasureAsync(DiskArea.RetrievedArtifacts)).Value);
    }

    [Fact]
    public async Task An_area_that_does_not_exist_is_a_zero_that_says_so()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);

        // Nothing has ever been downloaded, so nothing created the folder. Zero is the true
        // answer here — and it is marked, so a caller can tell this zero from the other kind.
        var result = await new DiskUsageReporter(paths).MeasureAsync(DiskArea.RetrievedArtifacts);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, result.Value);
        Assert.Equal(ProblemCodes.DiskUsageAreaMissing, Assert.Single(result.Problems).Code);
    }

    [Fact]
    public async Task An_area_that_cannot_be_read_reports_that_rather_than_zero()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);

        Write(Path.Combine(paths.PackagesDirectory, "hidden.bin"), 4096);

        using var denied = Deny(paths.PackagesDirectory);

        var result = await new DiskUsageReporter(paths).MeasureAsync(DiskArea.InstalledPackages);

        // The claim this capability exists to prevent. Four kilobytes are sitting there and
        // this process cannot see them; answering "0" would tell the user the folder is
        // empty, which is a statement about their disk that nothing established.
        Assert.False(result.IsSuccess);
        Assert.Equal(ProblemCodes.DiskUsageUnreadable, Assert.Single(result.Problems).Code);
    }

    [Fact]
    public async Task A_subtree_that_cannot_be_read_leaves_the_rest_measured_and_says_it_is_short()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);

        Write(Path.Combine(paths.PackagesDirectory, "readable.bin"), 500);
        Write(Path.Combine(paths.PackagesDirectory, "locked", "unreadable.bin"), 9000);

        using var denied = Deny(Path.Combine(paths.PackagesDirectory, "locked"));

        var result = await new DiskUsageReporter(paths).MeasureAsync(DiskArea.InstalledPackages);

        // One refused subtree costs that subtree and nothing else. The naive walk —
        // EnumerateFiles with AllDirectories — would have thrown here and lost the 500 bytes
        // it had already counted, so the screen would show nothing at all for a folder that
        // is almost entirely readable.
        Assert.True(result.IsSuccess);
        Assert.Equal(500, result.Value);
        Assert.Equal(ProblemCodes.DiskUsagePartiallyMeasured, Assert.Single(result.Problems).Code);
    }

    [Fact]
    public async Task A_withdrawn_measurement_reports_a_cancellation_and_no_figure()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);

        Write(Path.Combine(paths.PackagesDirectory, "file.bin"), 10);

        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var result = await new DiskUsageReporter(paths).MeasureAsync(
            DiskArea.InstalledPackages, cancellation.Token);

        // A user who navigated away has not encountered a condition. Cancellation arrives as
        // a status rather than as an exception, so the caller has nothing to catch and
        // nothing to report to them.
        Assert.True(result.IsCancelled);
        Assert.Empty(result.Problems);
    }

    private static void Write(string path, int bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
    }

    /// <summary>
    /// Denies this account the right to list the directory, until the returned handle is
    /// disposed.
    /// </summary>
    /// <remarks>
    /// Removed in <c>Dispose</c> rather than left to the temporary directory's own cleanup:
    /// a directory nobody may list is also a directory nobody may delete the contents of, so
    /// a test that skipped this would leave one behind on every run.
    /// </remarks>
    private static IDisposable Deny(string path) => new DeniedDirectory(path);

    private sealed class DeniedDirectory : IDisposable
    {
        private readonly DirectoryInfo _directory;
        private readonly FileSystemAccessRule _rule;

        public DeniedDirectory(string path)
        {
            _directory = new DirectoryInfo(path);

            _rule = new FileSystemAccessRule(
                WindowsIdentity.GetCurrent().User!,
                FileSystemRights.ListDirectory | FileSystemRights.ReadData,
                InheritanceFlags.None,
                PropagationFlags.None,
                AccessControlType.Deny);

            var security = _directory.GetAccessControl();
            security.AddAccessRule(_rule);
            _directory.SetAccessControl(security);
        }

        public void Dispose()
        {
            var security = _directory.GetAccessControl();
            security.RemoveAccessRule(_rule);
            _directory.SetAccessControl(security);
        }
    }
}
