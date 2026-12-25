using DevServer.Infrastructure.Discovery;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using Xunit;

namespace DevServer.Tests.Discovery;

/// <summary>The entry in the list of programs Windows starts (CR-105), under a key of the test's own.</summary>
public sealed class StartWithWindowsTests : IDisposable
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    private readonly string _root = $@"Software\DevServer.Tests\{Guid.NewGuid():N}";

    private StartWithWindows Entry(string program = @"C:\Dev Server\DevServer.exe") => new(NullLogger<StartWithWindows>.Instance, _root, program);

    [Fact]
    public void It_is_off_until_it_is_turned_on_and_off_again_after_that()
    {
        var entry = Entry();
        Assert.False(entry.IsOn);

        Assert.True(entry.Set(true).IsSuccess);
        Assert.True(entry.IsOn);

        // In quotes, or Windows would look for a program named "Dev".
        using (var run = Registry.CurrentUser.OpenSubKey(_root + Run)!)
        {
            Assert.Equal("\"C:\\Dev Server\\DevServer.exe\" --quiet", run.GetValue("DevServer"));
        }

        Assert.True(entry.Set(false).IsSuccess);
        Assert.False(entry.IsOn);
    }

    [Fact]
    public void What_was_turned_off_in_Task_Manager_is_off_and_can_be_turned_on_again()
    {
        var entry = Entry();
        entry.Set(true);

        using (var approved = Registry.CurrentUser.CreateSubKey(_root + Approved))
        {
            approved.SetValue("DevServer", new byte[] { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 });
        }

        Assert.False(entry.IsOn);
        Assert.True(entry.Set(true).IsSuccess);
        Assert.True(entry.IsOn);
    }

    [Fact]
    public void An_entry_of_another_copy_is_not_this_one()
    {
        Entry(@"D:\old\DevServer.exe").Set(true);

        Assert.False(Entry().IsOn);
    }

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_root.TrimEnd('\\'), throwOnMissingSubKey: false);
}
