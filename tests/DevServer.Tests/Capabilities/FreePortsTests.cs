using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>Who has which port, and one that nobody has (CR-68).</summary>
public sealed class FreePortsTests
{
    private static readonly PackageId Store = PackageId.TryCreate("store", out var id) ? id.Value : default;

    private readonly FakeDeclaredValueSource _values = new();
    private readonly FakePortProbe _probe = new() { InUse = [5000] };
    private readonly InstallationRecord _record = FakeVersionManager.Record(Store, "1");

    private FreePorts Ports(params (string Name, string Value)[] settings) => new(
        new InstalledServices(
            new FakePackageIndexSource { Packages = [FakePackageIndexSource.Summary("store") with { Name = "Store" }] },
            new FakeVersionManager { Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>> { [Store] = [_record] } },
            new FakePackageConfigurationStore().With(
                new PackageConfiguration
                {
                    PackageId = Store, Version = "1", DeclarationRevision = "1", Values = settings.ToDictionary(entry => entry.Name, entry => entry.Value),
                },
                _record.InstallRoot)),
        _values,
        _probe);

    [Fact]
    public async Task What_is_a_port_is_what_the_declaration_says_and_not_what_the_name_ends_with()
    {
        _values.Said["console"] = new DeclaredSetting(DeclaredValueKind.Port);
        _values.Said["support"] = new DeclaredSetting(DeclaredValueKind.Text);
        var ports = Ports(("console", "7000"), ("support", "7100"));

        Assert.Equal(7001, await ports.NextAsync(7000));
        Assert.Equal(7100, await ports.NextAsync(7100));
        Assert.Equal(7000, await ports.NextAsync(7000, except: _record));
        Assert.Equal(
            new Dictionary<string, int> { ["console"] = 7000 },
            ports.PortsOf(new ServiceSubject
            {
                Installation = _record,
                ConfigurationValues = new Dictionary<string, string> { ["console"] = "7000", ["support"] = "7100" },
            }));
    }

    [Fact]
    public async Task Whoever_has_a_port_is_named_and_an_installation_before_the_program_that_listens()
    {
        var ports = Ports(("port", "7000"));

        Assert.Equal(new PortHolder("Store 1"), await ports.HolderAsync(7000));
        Assert.Null(await ports.HolderAsync(7000, except: _record));
        Assert.NotNull(await ports.HolderAsync(5000));
        Assert.Null(await ports.HolderAsync(7001));
    }

    [Fact]
    public async Task Several_ports_are_all_different_and_a_typed_one_gives_way_to_an_installation_only()
    {
        var ports = Ports(("port", "7000"));

        Assert.Equal([5001, 5002, 7001], await ports.ChooseAsync([new WantedPort(5000), new WantedPort(5000), new WantedPort(7000, IsSuggested: false)]));

        // The program that has 5000 now is the user's to stop.
        Assert.Equal([5000], await ports.ChooseAsync([new WantedPort(5000, IsSuggested: false)]));
    }
}
