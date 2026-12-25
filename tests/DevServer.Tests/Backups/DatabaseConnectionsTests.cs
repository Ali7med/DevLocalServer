using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Infrastructure.Configuration;
using DevServer.Infrastructure.Databases;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Backups;

/// <summary>How the saved connections are kept (CR-109).</summary>
public sealed class DatabaseConnectionsTests : IDisposable
{
    private const string Password = "كلمة $1 \"two\" 'words'";

    private static readonly PackageId Acme = PackageId.TryCreate("acme", out var id) ? id.Value : default;

    private readonly TemporaryDirectory _directory = new();

    private string File => Path.Combine(new TestAppPaths(_directory).DataDirectory, "connections.json");

    public void Dispose() => _directory.Dispose();

    private DatabaseConnections Connections() => new(
        new JsonFileStore(NullLogger<JsonFileStore>.Instance, new TestClock()), new TestAppPaths(_directory), NullLogger<DatabaseConnections>.Instance);

    private static DatabaseConnection One(string id = "connection-shop", bool isAdded = true) => new()
    {
        PackageId = Acme, Id = id, IsAdded = isAdded, Name = "Shop", Host = "db.example.com", Port = 3306, User = "me", Password = Password, BacksUp = false, Folder = @"\\pc\share", IsEncrypted = true,
    };

    [Fact]
    public async Task What_is_saved_is_there_at_the_next_start_and_the_password_is_not_readable_in_the_file()
    {
        using var first = Connections();
        Assert.Empty(first.Current);
        Assert.True((await first.SaveAsync(One())).IsSuccess);

        using var next = Connections();
        Assert.Equal(One(), Assert.Single(next.Current));

        var text = await System.IO.File.ReadAllTextAsync(File);
        Assert.Contains("db.example.com", text, StringComparison.Ordinal);
        Assert.DoesNotContain("words", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Password)), text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task One_takes_the_place_of_the_same_one_and_an_installed_server_is_another()
    {
        using var connections = Connections();
        await connections.SaveAsync(One());
        await connections.SaveAsync(One("other"));
        await connections.SaveAsync(One() with { Name = "Renamed" });
        await connections.SaveAsync(One(isAdded: false));

        Assert.Equal(["Renamed", "Shop", "Shop"], connections.Current.Select(connection => connection.Name));

        await connections.RemoveAsync(One());
        Assert.Equal(["other", "connection-shop"], connections.Current.Select(connection => connection.Id));
    }

    /// <summary>The program that answers an AI tool is another one than the window.</summary>
    [Fact]
    public async Task What_another_program_saved_is_noticed()
    {
        using var window = Connections();
        using var other = Connections();
        await window.SaveAsync(One());
        Assert.Single(other.Current);

        await window.SaveAsync(One("second"));
        System.IO.File.SetLastWriteTimeUtc(File, DateTime.UtcNow.AddSeconds(5));
        Assert.Equal(2, other.Current.Count);
    }

    [Theory]
    [InlineData("AAAA")]
    [InlineData("not base 64")]
    public async Task A_password_of_another_computer_is_empty_and_the_rest_is_there(string locked)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        await System.IO.File.WriteAllTextAsync(
            File, $$"""[{ "package": "acme", "id": "a", "isAdded": true, "host": "h", "port": 1, "user": "me", "password": "{{locked}}" }, { "id": "nothing" }]""");

        using var connections = Connections();
        var one = Assert.Single(connections.Current);

        Assert.Equal(("me", string.Empty, true), (one.User, one.Password, one.BacksUp));
    }

    [Fact]
    public async Task A_damaged_file_is_put_aside_and_does_not_stop_anything()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        await System.IO.File.WriteAllTextAsync(File, "[{");
        using var connections = Connections();

        Assert.Empty(connections.Current);
        Assert.True((await connections.SaveAsync(One())).IsSuccess);
        Assert.Single(connections.Current);
        Assert.Contains(Directory.GetFiles(Path.GetDirectoryName(File)!), file => file != File && System.IO.File.ReadAllText(file) == "[{");
    }

    [Fact]
    public void The_password_is_in_no_text_that_is_made_of_it() => Assert.DoesNotContain("words", $"{One()} {FakeDatabases.Server(Acme, "1") with { Connection = One() }}", StringComparison.Ordinal);
}
