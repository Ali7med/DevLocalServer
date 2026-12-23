using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>Working with the databases inside a server (CR-65).</summary>
public sealed class DatabasesTests
{
    private static readonly PackageId Acme = PackageId.TryCreate("acme", out var id) ? id.Value : default;

    private readonly Commands _commands = new();

    private Databases Databases() => new(
        new FakePackageIndexSource(),
        new FakeVersionManager(),
        new FakePackageConfigurationStore(),
        new FakeServiceOperations(),
        new Nothing(),
        _commands);

    [Fact]
    public async Task The_servers_own_databases_are_not_listed()
    {
        _commands.Answer = "shop\r\nSystem\r\nblog\r\n";

        var result = await Databases().ListAsync(FakeDatabases.Server(Acme, "1"));

        Assert.Equal(["shop", "blog"], result.Value!);
    }

    [Theory]
    [InlineData("My Shop", "my_shop")]
    [InlineData("متجر", "project")]
    [InlineData("2026", "db_2026")]
    [InlineData("'; DROP DATABASE x; --", "drop_database_x")]
    [InlineData("Shop", "shop_3")]
    [InlineData("system", "system_2")]
    public async Task A_new_database_gets_a_plain_name_that_is_free(string wanted, string expected)
    {
        _commands.Answer = "shop\nSHOP_2\n";

        var result = await Databases().CreateAsync(FakeDatabases.Server(Acme, "1"), wanted);

        Assert.Equal(expected, result.Value);
        Assert.Equal($"create {expected}", _commands.Ran[^1]);
    }

    [Theory]
    [InlineData("a`b")]
    [InlineData("a\"b")]
    [InlineData("a'b")]
    [InlineData("--all-databases")]
    [InlineData("متجر")]
    [InlineData("")]
    [InlineData("system")]
    public async Task A_name_the_programs_could_misread_never_reaches_them(string name)
    {
        var databases = Databases();
        var server = FakeDatabases.Server(Acme, "1");

        Assert.Equal(ProblemCodes.DatabaseNameUnusable, Assert.Single((await databases.RemoveAsync(server, name)).Problems).Code);
        Assert.Equal(ProblemCodes.DatabaseNameUnusable, Assert.Single((await databases.SaveAsync(server, name, "x")).Problems).Code);
        Assert.Equal(ProblemCodes.DatabaseNameUnusable, Assert.Single((await databases.LoadAsync(server, name, "x")).Problems).Code);
        Assert.Empty(_commands.Ran);
    }

    private sealed class Commands : IDatabaseCommands
    {
        public string Answer { get; set; } = string.Empty;

        public List<string> Ran { get; } = [];

        public Task<OperationResult<string>> RunAsync(DatabaseCommandRequest request, CancellationToken cancellationToken = default)
        {
            Ran.Add(string.Join(' ', request.Command.Arguments));
            return Task.FromResult(OperationResult<string>.Success(Answer));
        }

        public Task<OperationResult> SaveAsync(DatabaseCommandRequest request, string file, CancellationToken cancellationToken = default) => Note(request);

        public Task<OperationResult> LoadAsync(DatabaseCommandRequest request, string file, CancellationToken cancellationToken = default) => Note(request);

        private Task<OperationResult> Note(DatabaseCommandRequest request)
        {
            Ran.Add(string.Join(' ', request.Command.Arguments));
            return Task.FromResult(OperationResult.Success());
        }
    }

    private sealed class Nothing : IDeclaredDatabaseSource
    {
        public DeclaredDatabaseServer? Server(InstallationRecord record, IReadOnlyDictionary<string, string> configurationValues) => null;
    }
}
