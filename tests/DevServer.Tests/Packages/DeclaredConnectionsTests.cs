using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>What the shipped programs are given to sign in elsewhere, or as somebody else (CR-109).</summary>
public sealed class DeclaredConnectionsTests
{
    private readonly FakeDatabaseConnections _connections = new();

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : default;

    private DeclaredDatabaseSource Source()
    {
        var provider = ShippedDeclarations.Provider();
        return new DeclaredDatabaseSource(provider, new DeclaredServiceEndpointSource(provider), connections: _connections);
    }

    private static readonly Dictionary<string, string> Values = new() { ["port"] = "3999" };

    private static IEnumerable<DatabaseCommand> All(DeclaredDatabaseServer server) =>
        new[] { server.List, server.Create, server.Remove, server.Save, server.Load, server.Content, server.Describe, server.Import?.Program }
            .OfType<DatabaseCommand>().Concat(server.CreateAs);

    [Theory]
    [InlineData("mysql", "MYSQL_PWD", 3306)]
    [InlineData("mariadb", "MYSQL_PWD", 3306)]
    [InlineData("postgresql", "PGPASSWORD", 5432)]
    public void Every_program_goes_to_the_added_server_and_none_has_the_password_on_its_command_line(string package, string setting, int usual)
    {
        var connection = new DatabaseConnection
        {
            PackageId = Id(package), Id = "connection-shop", IsAdded = true, Name = "Shop", Host = "db.example.com", Port = 3310, User = "me", Password = "four words of it",
        };

        var server = Source().Server(FakeVersionManager.Record(Id(package), "1.2.3") with { DataDirectory = @"D:\data" }, Values, connection)!;

        Assert.All(All(server), command =>
        {
            Assert.Contains("--host=db.example.com", command.Arguments);
            Assert.Contains("--port=3310", command.Arguments);
            Assert.Contains(command.Arguments, argument => argument is "--user=me" or "--username=me");
            Assert.DoesNotContain(command.Arguments, argument => argument.Contains("words", StringComparison.Ordinal) || argument.Contains("127.0.0.1", StringComparison.Ordinal));
        });
        Assert.Equal("four words of it", server.Environment[setting]);
        Assert.Equal(("me", "db.example.com", 3310), (server.User, server.Host, server.Port));

        // They would change the settings of somebody's server, or open files that are not there.
        Assert.Null(server.Ready);
        Assert.Null(server.Rescue);
        Assert.Null(server.Folder);
        Assert.Equal((usual, false), Source().Kinds().Where(kind => kind.PackageId == Id(package)).Select(kind => (kind.Port, kind.IsOutside)).Single());
    }

    [Theory]
    [InlineData("mysql")]
    [InlineData("mariadb")]
    [InlineData("postgresql")]
    public void An_installed_one_is_signed_in_to_as_the_user_said_also_after_an_update(string package)
    {
        var old = FakeVersionManager.Record(Id(package), "11.8.1") with { DataDirectory = @"D:\data" };
        var before = Source().Server(old, Values)!;
        _connections.Kept.Add(new DatabaseConnection { PackageId = Id(package), Id = before.Folder!, User = "boss", Password = "secret" });

        var now = Source().Server(old with { Version = "11.8.2" }, Values)!;
        var other = Source().Server(old with { DataDirectory = @"D:\other" }, Values)!;

        Assert.Equal(("boss", "127.0.0.1", 3999), (now.User, now.Host, now.Port));
        Assert.Contains("secret", now.Environment.Values);
        Assert.NotNull(now.Folder);
        Assert.Equal(before.Rescue is null, now.Rescue is null);
        Assert.Equal(before.User, other.User);
        Assert.DoesNotContain("secret", other.Environment.Values);
        Assert.Equal(before.User, Source().Server(old, Values, connection: null)!.User);
    }

    /// <summary>Whoever only said when it is saved gets the same commands as before.</summary>
    [Theory]
    [InlineData("mysql")]
    [InlineData("mariadb")]
    public void Without_another_account_nothing_is_different(string package)
    {
        var record = FakeVersionManager.Record(Id(package), "1.2.3") with { DataDirectory = @"D:\data" };
        var usual = Source().Server(record, Values)!;
        var same = Source().Server(record, Values, new DatabaseConnection { PackageId = Id(package), Id = "x", User = usual.User, BacksUp = false })!;

        Assert.Equal(All(usual).Select(command => string.Join(' ', command.Arguments)), All(same).Select(command => string.Join(' ', command.Arguments)));
        Assert.Contains("--host=127.0.0.1", usual.List.Arguments);
        Assert.Contains("--user=root", usual.List.Arguments);
    }

    /// <summary>It asks nobody who they are at first, has no client, and makes backups with programs of another Package (CR-110).</summary>
    [Fact]
    public void A_server_whose_tools_come_apart_is_reached_without_being_installed()
    {
        var kind = Source().Kinds().Single(kind => kind.PackageId == Id("mongodb"));
        Assert.Equal((27017, string.Empty, "mongodb-tools", "MongoDB Database Tools", true), (kind.Port, kind.User, kind.Needs!.Value.Value, kind.Programs, kind.OffersEncryption));

        var open = new DatabaseConnection { PackageId = kind.PackageId, Id = "connection-a", IsAdded = true, Host = "db.example.com", Port = 27018 };
        var server = Source().Elsewhere(open)!.WithPrograms(@"D:\tools");

        Assert.True(server is { MakesItself: true, IsOpen: true, Folder: null, Format.Extension: "archive" });
        Assert.Equal(@"D:\tools\bin\mongodump.exe", server.Save.Executable);
        Assert.Equal(@"D:\tools\bin\mongorestore.exe", server.Load.Executable);
        Assert.StartsWith("@", server.List.Executable, StringComparison.Ordinal);
        Assert.All(All(server), command =>
        {
            Assert.Contains("--host=db.example.com", command.Arguments);
            Assert.DoesNotContain(command.Arguments, argument => argument.StartsWith("--username", StringComparison.Ordinal) || argument.StartsWith("--config", StringComparison.Ordinal) || argument == "--ssl");
        });

        var named = Source().Elsewhere(open with { User = "me", Password = "secret", IsEncrypted = true })!;
        Assert.Equal("secret", named.Environment[DeclaredDatabaseServer.SecretSetting]);
        Assert.All(All(named), command =>
        {
            Assert.Contains("--username=me", command.Arguments);
            Assert.Contains("--config={secret}", command.Arguments);
            Assert.Contains("--ssl", command.Arguments);
            Assert.DoesNotContain(command.Arguments, argument => argument.Contains("=secret", StringComparison.Ordinal));
        });

        // One of this computer keeps a folder for each line, and what is saved about one is not about the other.
        var record = FakeVersionManager.Record(kind.PackageId, "8.0.40") with { DataDirectory = @"D:\data" };
        Assert.EndsWith(@"\8", Source().Server(record, Values)!.Folder, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"programs\": \"mongodb-tools\",", "", "programs")]
    [InlineData("\"--username={user}\"", "\"--username=me\"", "connect")]
    [InlineData("{programs}/bin/mongodump.exe", "{programs}/../mongodump.exe", null)]
    public void What_such_a_server_leaves_out_is_refused(string from, string to, string? detail)
    {
        var documents = ShippedDeclarations.Documents.ToDictionary(StringComparer.Ordinal);
        Assert.Contains(from, documents["mongodb.json"], StringComparison.Ordinal);
        documents["mongodb.json"] = documents["mongodb.json"].Replace(from, to, StringComparison.Ordinal);

        Assert.Contains(PackageCatalog.Load(documents).Problems, problem => detail is null
            ? problem.Code == ProblemCodes.DeclarationPathEscapesRoot
            : problem.Code == ProblemCodes.DeclarationDatabasesInvalid && problem.Detail == detail);
    }

    [Theory]
    [InlineData("\"password\": \"MYSQL_PWD\"", "\"passwort\": \"MYSQL_PWD\"")]
    [InlineData("\"port\": 3306", "\"port\": 0")]
    [InlineData("--host={host}", "--host=127.0.0.1")]
    [InlineData("--user={user}", "--user=root")]
    public void A_declaration_that_would_lead_to_another_server_is_refused(string from, string to)
    {
        var documents = ShippedDeclarations.Documents.ToDictionary(StringComparer.Ordinal);
        Assert.Contains(from, documents["mysql.json"], StringComparison.Ordinal);
        documents["mysql.json"] = documents["mysql.json"].Replace(from, to, StringComparison.Ordinal);

        Assert.Contains(PackageCatalog.Load(documents).Problems, problem => problem is { Code: ProblemCodes.DeclarationDatabasesInvalid, Detail: "connect" });
    }
}
