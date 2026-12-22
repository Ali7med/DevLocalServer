using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>What the shipped PHP configuration must say for PHP to start at all.</summary>
public sealed class PhpTemplateTests
{
    [Fact]
    public void Each_installation_has_an_opcode_cache_of_its_own()
    {
        // Found 2026-12-22 by running it: with another copy of PHP 8.5.9 open under the same
        // user, this one exited at once. Services run as the user (CR-49), so that is ordinary.
        var current = new DirectoryInfo(AppContext.BaseDirectory);

        while (current is not null && !File.Exists(Path.Combine(current.FullName, "DevServer.slnx")))
        {
            current = current.Parent;
        }

        Assert.NotNull(current);

        var template = File.ReadAllLines(Path.Combine(
            current.FullName, "src", "DevServer.App", "Content", "Templates", "php.ini.template"));

        Assert.Contains("opcache.cache_id = \"{extensionDir}\"", template);
    }
}
