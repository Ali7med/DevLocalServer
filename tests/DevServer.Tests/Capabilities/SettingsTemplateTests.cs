using DevServer.Core.Capabilities;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>Settings that keep a server, a port and a database in one address (CR-80).</summary>
public sealed class SettingsTemplateTests
{
    private const string Address = "mysql://{user}@127.0.0.1:{port}/{database}";

    [Theory]
    [InlineData(Address, "mysql://root@127.0.0.1:3306/shop", "shop")]
    [InlineData(Address, "mysql://ali:s3cret@localhost/shop?ssl-mode=disabled", "shop")]
    [InlineData(Address, "mysql://root@db.example.com:3306/shop", null)]          // somebody else's server
    [InlineData(Address, "postgres://postgres@127.0.0.1:5432/shop", null)]        // another kind of server
    [InlineData(Address, "mysql://root@127.0.0.1:3306/", null)]
    [InlineData("{database}", @"D:\sites\shop\database.sqlite", @"D:\sites\shop\database.sqlite")]
    [InlineData("{database}", "", null)]
    public void The_database_is_found_inside_the_value(string template, string value, string? expected) =>
        Assert.Equal(expected, SettingsTemplate.DatabaseIn(template, value));

    [Theory]
    [InlineData(Address, "mysql://ali:3306@localhost:3306/shop3306", "mysql://ali:3306@localhost:3307/shop3306")]
    [InlineData(Address, "mysql://root@127.0.0.1:3310/shop", null)]
    [InlineData(Address, "mysql://root@127.0.0.1/shop", null)]
    [InlineData(Address, "mysql://root@db.example.com:3306/shop", null)]
    [InlineData("{port}", "3306", "3307")]
    [InlineData("{port}", "33060", null)]
    [InlineData("127.0.0.1:{port}", "127.0.0.1:3306", "127.0.0.1:3307")]
    [InlineData("127.0.0.1", "127.0.0.1", null)]
    public void Only_the_port_is_changed(string template, string value, string? expected) =>
        Assert.Equal(expected, SettingsTemplate.WithPort(template, value, 3306, 3307));
}
