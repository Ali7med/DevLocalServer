using DevServer.Infrastructure.Discovery;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Projects;

/// <summary>Which names Windows already sends to this computer (CR-70).</summary>
public sealed class WindowsHostNamesTests
{
    [Fact]
    public void Names_are_found_wherever_they_are_and_only_when_they_lead_here()
    {
        using var directory = new TemporaryDirectory();
        var file = directory.File("hosts");
        var names = new WindowsHostNames(file, NullLogger<WindowsHostNames>.Instance);
        Assert.Equal(["shop.test"], names.Missing(["shop.test"]));
        Assert.False(names.HasAny());

        File.WriteAllText(file, "127.0.0.1\tshop.test  BLOG.test # mine.test\n#127.0.0.1 off.test\n10.0.0.1 far.test\n");
        Assert.Equal(["mine.test", "off.test", "far.test"], names.Missing(["shop.test", "blog.test", "mine.test", "off.test", "far.test"]));
        Assert.False(names.HasAny());

        File.AppendAllText(file, "# DevServer: start. These lines\n");
        Assert.True(names.HasAny());
    }
}
