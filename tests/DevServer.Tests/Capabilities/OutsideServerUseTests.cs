using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.VersionManager.Workflow;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>Who gets a server that somebody else installed, and who does not (CR-107).</summary>
public sealed class OutsideServerUseTests
{
    private static readonly InstalledService Alpha = FakeOutsideServers.Server("store", "ALPHA");

    private static readonly PackageSettings Part = new(
        [Alpha.Record.PackageId],
        new Dictionary<string, string> { ["KIND"] = "store", ["HOST"] = "{server};Trust=true", ["PORT"] = "", ["NAME"] = "{database}", ["USER"] = "" });

    [Fact]
    public async Task Whoever_installs_and_repairs_does_not_see_it_and_whoever_shows_servers_does()
    {
        var installed = new InstalledServices(
            new FakePackageIndexSource(), new FakeVersionManager(), new FakePackageConfigurationStore(), new FakeOutsideServers(Alpha));

        Assert.Empty(await installed.ListAsync());
        Assert.Equal(["Store Server ALPHA"], (await installed.EverythingAsync()).Select(entry => entry.Title));
        Assert.Equal(["Store Server ALPHA"], (await installed.OfAsync(Alpha.Record.PackageId)).Select(entry => entry.Title));
    }

    [Theory]
    [InlineData(@".\ALPHA;Trust=true", true)]
    [InlineData(@"localhost\alpha", true)]
    [InlineData(@"(local)\ALPHA", true)]
    [InlineData(@".\BETA", false)]
    [InlineData(".", false)]
    [InlineData(@"office-server\ALPHA", false)]
    [InlineData("", false)]
    public void The_settings_of_a_project_lead_to_it_only_when_they_name_this_computer_and_this_instance(string host, bool leads)
    {
        var said = new Dictionary<string, string> { ["KIND"] = "store", ["HOST"] = host, ["PORT"] = "", ["NAME"] = "shop", ["USER"] = "" };
        var file = new ProjectSettingsFile { File = ".env", Format = ProjectSettingsFormat.Env, With = [Part] };
        var server = new FakeDatabases().Add(Alpha.Record.PackageId, "ALPHA", running: true, "shop");
        server = server with { Declared = server.Declared with { Port = 0, Address = Alpha.Record.Outside!.Address } };

        Assert.Equal(leads ? "shop" : null, ProjectDatabasePlace.NameOn(file, said, server));
    }
}
