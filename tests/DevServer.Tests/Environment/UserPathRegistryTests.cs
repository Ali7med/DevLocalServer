using DevServer.Infrastructure.Discovery;
using Microsoft.Win32;
using Xunit;

namespace DevServer.Tests.Discovery;

/// <summary>
/// Writes a real registry value, under a key of the test's own.
/// </summary>
public sealed class UserPathRegistryTests : IDisposable
{
    private const string WindowsApps = @"%USERPROFILE%\AppData\Local\Microsoft\WindowsApps";

    private readonly string _keyName = @"Software\DevServer.Tests\" + Guid.NewGuid().ToString("N");

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_keyName, throwOnMissingSubKey: false);

    private UserPathRegistry With(string path)
    {
        using var key = Registry.CurrentUser.CreateSubKey(_keyName);
        key.SetValue("Path", path, RegistryValueKind.ExpandString);

        return new UserPathRegistry(_keyName);
    }

    private (string Path, RegistryValueKind Kind) Stored()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_keyName)!;

        return (
            (string)key.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames)!,
            key.GetValueKind("Path"));
    }

    [Fact]
    public void Adding_an_entry_leaves_the_others_exactly_as_they_were_written()
    {
        var registry = With(WindowsApps + @";C:\Tools\");

        Assert.True(registry.Register(@"C:\DevServer\composer").IsSuccess);

        Assert.Equal(
            (@"C:\DevServer\composer;" + WindowsApps + @";C:\Tools\", RegistryValueKind.ExpandString),
            Stored());
    }

    [Fact]
    public void Removing_an_entry_leaves_the_others_exactly_as_they_were_written()
    {
        var registry = With(@"C:\DevServer\composer;" + WindowsApps);

        Assert.True(registry.Remove(@"C:\DevServer\composer\").IsSuccess);

        Assert.Equal((WindowsApps, RegistryValueKind.ExpandString), Stored());
    }

    [Fact]
    public void An_entry_written_with_a_variable_is_the_directory_it_stands_for()
    {
        var registry = With(WindowsApps);
        var expanded = Environment.ExpandEnvironmentVariables(WindowsApps);

        Assert.True(registry.Contains(expanded));

        registry.Register(expanded);

        Assert.Equal(expanded, Stored().Path);
    }

    [Fact]
    public void A_user_with_no_path_of_their_own_gets_one()
    {
        var registry = new UserPathRegistry(_keyName);

        Assert.False(registry.Contains(@"C:\DevServer\composer"));
        Assert.True(registry.Register(@"C:\DevServer\composer").IsSuccess);
        Assert.Equal(@"C:\DevServer\composer", Stored().Path);
    }
}
