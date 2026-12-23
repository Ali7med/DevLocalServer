using DevServer.Core.Domain;
using Xunit;

namespace DevServer.Tests.Domain;

/// <summary>The name each Project answers to (CR-50, CR-53).</summary>
public sealed class SiteHostTests
{
    private static Project Named(string name, string location = @"D:\work\folder", int day = 0) => new()
    {
        Id = ProjectId.New(),
        Name = name,
        Location = location,
        Type = ProjectType.TryCreate("web", out var type) ? type.Value : default,
        Origin = ProjectOrigin.Registered,
        RegisteredAt = DateTimeOffset.UnixEpoch.AddDays(day),
    };

    private static string HostOf(Project project) => SiteHost.Assign([project])[project.Id];

    [Theory]
    [InlineData("shop", "shop.localhost")]
    [InlineData("My Blog!", "my-blog.localhost")]
    [InlineData("  api__v2  ", "api-v2.localhost")]
    [InlineData("a.b.c", "a-b-c.localhost")]
    public void The_project_name_becomes_a_host_name(string name, string host) =>
        Assert.Equal(host, HostOf(Named(name)));

    [Fact]
    public void A_name_in_another_script_falls_back_to_the_folder() =>
        Assert.Equal("matjar.localhost", HostOf(Named("متجر", @"D:\work\matjar\")));

    [Fact]
    public void A_name_and_a_folder_in_another_script_still_give_an_address()
    {
        var project = Named("متجر", @"D:\work\متجر");

        Assert.Equal($"site-{project.Id.Value[..6]}.localhost", HostOf(project));
    }

    [Fact]
    public void Projects_never_share_a_host_and_the_first_registered_keeps_the_name()
    {
        var second = Named("Shop", day: 2);
        var first = Named("shop", day: 1);

        var hosts = SiteHost.Assign([second, first]);

        Assert.Equal("shop.localhost", hosts[first.Id]);
        Assert.Equal($"shop-{second.Id.Value[..6]}.localhost", hosts[second.Id]);
    }

    [Fact]
    public void A_long_name_fits_in_one_label_even_when_it_is_shared()
    {
        var name = new string('a', 80);
        var hosts = SiteHost.Assign([Named(name, day: 1), Named(name, day: 2)]);

        Assert.Equal(2, hosts.Values.Distinct().Count());
        Assert.All(hosts.Values, host => Assert.True(host.Split('.')[0].Length <= 63));
    }

    [Fact]
    public void A_reserved_name_is_never_given_to_a_project()
    {
        var project = Named("Adminer", day: 1);

        var host = SiteHost.Assign([project], reserved: ["adminer"])[project.Id];

        Assert.StartsWith("adminer-", host, StringComparison.Ordinal);
        Assert.EndsWith(".localhost", host, StringComparison.Ordinal);
    }
}
