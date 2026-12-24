using System.Diagnostics;
using DevServer.Core.Abstractions;
using DevServer.Infrastructure.Projects;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Projects;

/// <summary>Taking a folder away. Nothing here puts anything into the real Recycle Bin.</summary>
public sealed class ProjectFilesTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void What_a_link_leads_to_keeps_its_read_only_files()
    {
        var project = Directory.CreateDirectory(_directory.File("shop")).FullName;
        var outside = Directory.CreateDirectory(_directory.File("library")).FullName;
        var (own, foreign) = (Path.Combine(project, "own.txt"), Path.Combine(outside, "foreign.txt"));

        foreach (var file in new[] { own, foreign })
        {
            File.WriteAllText(file, "text");
            File.SetAttributes(file, FileAttributes.ReadOnly);
        }

        Link(Path.Combine(project, "vendor"), outside);

        ReadOnlyFiles.Release(project);

        Assert.False(File.GetAttributes(own).HasFlag(FileAttributes.ReadOnly));
        Assert.True(File.GetAttributes(foreign).HasFlag(FileAttributes.ReadOnly));

        File.SetAttributes(foreign, FileAttributes.Normal);
        Directory.Delete(Path.Combine(project, "vendor"));
    }

    [Fact]
    public void A_project_folder_that_is_itself_a_link_changes_nothing_where_it_leads()
    {
        var elsewhere = Directory.CreateDirectory(_directory.File("elsewhere")).FullName;
        var file = Path.Combine(elsewhere, "index.php");
        File.WriteAllText(file, "text");
        File.SetAttributes(file, FileAttributes.ReadOnly);
        Link(_directory.File("shop"), elsewhere);

        ReadOnlyFiles.Release(_directory.File("shop"));

        Assert.True(File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly));

        // Only the link would go, so what it leads to does not have to fit.
        Assert.True(RecycleBinRoom.Takes(_directory.File("shop"), 1));

        File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_directory.File("shop"));
    }

    /// <summary>A junction, because it needs no permission.</summary>
    private static void Link(string at, string target)
    {
        using var link = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", at, target]) { CreateNoWindow = true })!;
        link.WaitForExit();
        Assert.Equal(0, link.ExitCode);
    }

    [Theory]
    [InlineData(9, RecycleOutcome.Impossible, 0)]
    [InlineData(0, RecycleOutcome.Impossible, 0)]
    [InlineData(10, RecycleOutcome.Impossible, 1)]
    public async Task A_folder_the_bin_is_too_small_for_is_never_handed_to_windows(long room, RecycleOutcome outcome, int asked)
    {
        // Windows says "the bin, if possible" for such a folder too, and then deletes it for good. Nothing
        // here lets it go on, so the last case only shows that it was asked.
        var project = Directory.CreateDirectory(_directory.File("shop")).FullName;
        await File.WriteAllTextAsync(Path.Combine(project, "index.php"), "12345");
        await File.WriteAllTextAsync(Path.Combine(Directory.CreateDirectory(Path.Combine(project, "app")).FullName, "a.php"), "12345");
        var questions = 0;
        var bin = new WindowsRecycleBin(_ => ++questions < 0, _ => room, NullLogger<WindowsRecycleBin>.Instance);

        Assert.Equal(outcome, await bin.MoveAsync(project));

        Assert.Equal(asked, questions);
        Assert.Equal(2, Directory.GetFiles(project, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public void A_folder_with_a_path_that_is_too_long_is_not_for_the_bin()
    {
        var project = Directory.CreateDirectory(_directory.File("shop")).FullName;
        var deep = Path.Combine(project, new string('a', 120), new string('b', 120));
        Assert.True(RecycleBinRoom.Takes(project, 1000));

        Directory.CreateDirectory(Path.Combine(deep, new string('c', 60)));

        Assert.False(RecycleBinRoom.Takes(project, 1000));
    }

    [Fact]
    public void The_bin_takes_as_much_as_windows_is_set_to()
    {
        const long Drive = 1_000_000_000_000;

        Assert.Equal(50_000_000_000, RecycleBinRoom.Room(Drive, new()));
        Assert.Equal(3L * 1024 * 1024, RecycleBinRoom.Room(Drive, new(Megabytes: 3)));
        Assert.Equal(20_000_000_000, RecycleBinRoom.Room(Drive, new(Megabytes: 3, Percent: 2)));
        Assert.Equal(0, RecycleBinRoom.Room(Drive, new(Megabytes: 3, DeletesAtOnce: true)));
        Assert.Equal(0, RecycleBinRoom.Room(Drive, new(Megabytes: 3, IsForbidden: true)));
    }

    [Fact]
    public void The_settings_are_asked_for_the_drive_of_the_folder_and_a_network_drive_has_no_bin()
    {
        var asked = new List<string>();

        long Of(string folder) => RecycleBinRoom.Of(folder, volume =>
        {
            asked.Add(volume);
            return new(Megabytes: 7);
        });

        Assert.Equal(7L * 1024 * 1024, Of(_directory.Path));
        Assert.True(Guid.TryParseExact(Assert.Single(asked), "B", out _));

        Assert.Equal(0, Of(@"\\nobody\share\shop"));
        Assert.Single(asked);
    }

    [Theory]
    [InlineData(0x80u, true)]
    [InlineData(0x82u, true)]
    [InlineData(0x0u, false)]
    [InlineData(0x2u, false)]
    public void Only_what_windows_says_goes_to_the_bin_may_go(uint intent, bool may) =>
        Assert.Equal(may, WindowsRecycleBin.GoesToTheBin(intent));

    [Fact]
    public async Task What_windows_would_delete_for_good_stays_where_it_is()
    {
        var project = Directory.CreateDirectory(_directory.File("shop")).FullName;
        var file = Path.Combine(project, "index.php");
        await File.WriteAllTextAsync(file, "<?php");
        var asked = 0;
        var bin = new WindowsRecycleBin(_ =>
        {
            asked++;
            return false;
        }, _ => long.MaxValue, NullLogger<WindowsRecycleBin>.Instance);

        // Held open as well, so that Windows could not take it even if it were not stopped.
        await using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Equal(RecycleOutcome.Impossible, await bin.MoveAsync(project));
        }

        Assert.Equal(1, asked);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task A_folder_that_is_not_there_is_a_failure_and_not_an_exception() =>
        Assert.Equal(
            RecycleOutcome.Failed,
            await new WindowsRecycleBin(_ => false, _ => long.MaxValue, NullLogger<WindowsRecycleBin>.Instance).MoveAsync(_directory.File("nothing")));
}
