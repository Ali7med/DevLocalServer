using DevServer.Core.Domain;
using DevServer.Packages.Declarations;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>
/// CR-39: the projection that offers a Package's installed dependency's service address,
/// so the configuration screen proposes it instead of asking the developer to type it.
/// </summary>
/// <remarks>
/// Driven over the declarations that actually ship — a web server declares
/// <c>dependsOn: php</c> and PHP declares a service on a port (CR-40), so the chain the
/// projection walks is real content rather than a fixture built to pass. It reads declarations
/// only and is handed the installed set; it performs no IO.
/// </remarks>
public sealed class DeclaredRuntimeAddressTests
{
    private static DeclaredRuntimeAddressSource Source()
    {
        var provider = new PackageCatalogProvider();
        provider.Set(PackageCatalog.Load(ShippedDocuments()));

        // The same endpoint projection the port-conflict rule reads, so "what port does the
        // runtime bind" has one answer in this layer.
        return new DeclaredRuntimeAddressSource(provider, new DeclaredServiceEndpointSource(provider));
    }

    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id!.Value;
    }

    [Fact]
    public void It_offers_the_installed_dependency_service_address_for_a_web_server()
    {
        // The fact the catalog already states, offered rather than asked for (Rule 12). nginx
        // depends on php; php declares its FastCGI service on port 9000 (php.json defaults).
        // So configuring nginx with php installed offers 127.0.0.1:9000 for {runtimeAddress}.
        var offered = Source().Offered(Id("nginx"), [Id("php")]);

        Assert.True(offered.TryGetValue(DeclaredRuntimeAddressSource.RuntimeAddressPlaceholder, out var address));
        Assert.Equal("127.0.0.1:9000", address);
    }

    [Fact]
    public void It_offers_nothing_when_the_dependency_is_not_installed()
    {
        // CR-39: an address is offered only for a dependency that is actually present. With php
        // absent the field stays empty, and the CR-29b refusal-before-approval applies as it
        // does for any value the developer has not supplied — no fabricated address.
        var offered = Source().Offered(Id("nginx"), []);

        Assert.Empty(offered);
    }

    [Fact]
    public void It_offers_nothing_for_a_package_whose_dependencies_declare_no_service()
    {
        // php itself declares a service but depends on nothing, so it has no runtime to point
        // at. Empty is an answer rather than a failure: there is no cross-package address to
        // propose.
        var offered = Source().Offered(Id("php"), [Id("php")]);

        Assert.Empty(offered);
    }

    [Fact]
    public void The_offered_port_is_the_dependency_own_declared_service_port()
    {
        // The address is loopback and its port is the runtime's, not a number chosen here: it
        // is read through the endpoint projection against php's own suggestions, which is what
        // makes a server and its runtime unable to disagree (CR-40 consequence 2, now derived
        // rather than two static suggestions lined up by hand).
        var provider = new PackageCatalogProvider();
        provider.Set(PackageCatalog.Load(ShippedDocuments()));

        var php = provider.Current.Find(Id("php"));
        Assert.True(php.IsSuccess && php.Value is not null);

        var declaredPort = new DeclaredServiceEndpointSource(provider)
            .Endpoints(Id("php"), php.Value!.Defaults)
            .Single()
            .Port;

        var offered = new DeclaredRuntimeAddressSource(provider, new DeclaredServiceEndpointSource(provider))
            .Offered(Id("nginx"), [Id("php")]);

        Assert.Equal($"127.0.0.1:{declaredPort}", offered[DeclaredRuntimeAddressSource.RuntimeAddressPlaceholder]);
    }

    /// <summary>The declaration files as they are copied beside the executable.</summary>
    private static IReadOnlyDictionary<string, string> ShippedDocuments()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Content", "Declarations");

        Assert.True(
            Directory.Exists(directory),
            $"Shipped declarations were not copied to the output at {directory}.");

        return Directory.EnumerateFiles(directory, "*.json")
            .ToDictionary(
                file => Path.GetFileName(file) ?? file,
                File.ReadAllText,
                StringComparer.Ordinal);
    }
}
