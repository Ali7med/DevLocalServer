using DevServer.Infrastructure.Storage;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Storage;

/// <summary>A file that is there whole or not at all.</summary>
public sealed class WholeFileTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    private string Target => _directory.File("settings.json");

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task What_goes_wrong_half_way_leaves_the_old_file_and_nothing_else()
    {
        await File.WriteAllTextAsync(Target, "the one before");

        await Assert.ThrowsAsync<InvalidOperationException>(() => WholeFile.WriteAsync(Target, async stream =>
        {
            await stream.WriteAsync("half"u8.ToArray());
            throw new InvalidOperationException();
        }));

        Assert.False(await WholeFile.WriteAsync(Target, async stream =>
        {
            await stream.WriteAsync("half"u8.ToArray());
            return false;
        }));

        Assert.Equal("the one before", await File.ReadAllTextAsync(Target));
        Assert.Equal([Target], Directory.GetFiles(_directory.Path));
    }

    [Fact]
    public async Task Nobody_sees_it_before_it_is_complete()
    {
        await File.WriteAllTextAsync(Target, "the one before");

        Assert.True(await WholeFile.WriteAsync(Target, async stream =>
        {
            await stream.WriteAsync("the new one"u8.ToArray());
            Assert.Equal("the one before", await File.ReadAllTextAsync(Target));
            return true;
        }));

        Assert.Equal("the new one", await File.ReadAllTextAsync(Target));
    }

    [Fact]
    public async Task Somebody_who_reads_it_at_that_moment_does_not_keep_it_from_being_written()
    {
        await File.WriteAllTextAsync(Target, "the one before");
        Task written;

        await using (new FileStream(Target, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            written = WholeFile.WriteAsync(Target, "the new one"u8.ToArray());
            await Task.Delay(100);
            Assert.False(written.IsCompleted);
        }

        await written;
        Assert.Equal("the new one", await File.ReadAllTextAsync(Target));
        Assert.Equal([Target], Directory.GetFiles(_directory.Path));
    }

    [Fact]
    public async Task Two_programs_can_write_the_same_file_at_the_same_time()
    {
        // The second begins and ends while the first is still at it. With one temporary name between them, the
        // second could not even open its own.
        await WholeFile.WriteAsync(Target, async stream =>
        {
            await stream.WriteAsync("first"u8.ToArray());
            await WholeFile.WriteAsync(Target, "second"u8.ToArray());
            Assert.Equal("second", await File.ReadAllTextAsync(Target));
            return true;
        });

        Assert.Equal("first", await File.ReadAllTextAsync(Target));
        Assert.Equal([Target], Directory.GetFiles(_directory.Path));
    }
}
