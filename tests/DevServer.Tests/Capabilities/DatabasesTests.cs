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

    [Fact]
    public async Task Stopped_while_a_database_is_made_its_name_is_still_told()
    {
        // The server may have made it already. Without its name nobody could take it away again.
        using var stop = new CancellationTokenSource();
        _commands.During = command =>
        {
            if (command.StartsWith("create", StringComparison.Ordinal))
            {
                stop.Cancel();
            }
        };

        Assert.Equal("shop", (await Databases().CreateAsync(FakeDatabases.Server(Acme, "1"), "shop", stop.Token)).Value);
    }

    [Fact]
    public async Task Stopped_before_that_nothing_is_made_and_nothing_failed()
    {
        using var stop = new CancellationTokenSource();
        _commands.During = _ => stop.Cancel();

        Assert.True((await Databases().CreateAsync(FakeDatabases.Server(Acme, "1"), "shop", stop.Token)).IsCancelled);
        Assert.Equal(["list"], _commands.Ran);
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

    private static DatabaseServer Knowing(params string[] ways)
    {
        var server = FakeDatabases.Server(Acme, "1");

        return server with
        {
            Declared = server.Declared with
            {
                Describe = new DatabaseCommand("client.exe", ["describe {database}"]),
                CreateAs = [.. ways.Select(way => new DatabaseCommand("client.exe", [way]))],
            },
        };
    }

    [Fact]
    public async Task What_a_database_was_made_with_goes_into_its_file_and_out_again()
    {
        var server = Knowing("create {database} as {letters} by {rules}", "create {database} as {letters}");
        _commands.Answer = "letters=wide\r\nrules=en-US@numbers=yes\r\n";

        Assert.True((await Databases().SaveAsync(server, "shop", "file")).IsSuccess);
        Assert.Equal("letters=wide; rules=en-US@numbers=yes", _commands.Said);
        Assert.Equal(["describe shop", "shop"], _commands.Ran);

        var made = await Databases().MakeLikeAsync(server, "shop", "file");
        Assert.True(made.IsSuccess);
        Assert.Empty(made.Problems);
        Assert.Equal("create shop as wide by en-US@numbers=yes", _commands.Ran[^1]);

        // A way that needs what the file does not say is passed over.
        _commands.Said = "letters=wide";
        await Databases().MakeLikeAsync(server, "shop", "file");
        Assert.Equal("create shop as wide", _commands.Ran[^1]);

        _commands.Answer = "shop\n";
        Assert.Equal("shop_2", (await Databases().CreateLikeAsync(server, "shop", "file")).Value);
        Assert.Equal("create shop_2 as wide", _commands.Ran[^1]);
    }

    [Fact]
    public async Task A_file_from_before_that_and_a_server_that_says_nothing_still_work()
    {
        var made = await Databases().MakeLikeAsync(Knowing("create {database} as {letters}"), "shop", "file");
        Assert.True(made.IsSuccess);
        Assert.Empty(made.Problems);
        Assert.Equal(["create shop"], _commands.Ran);

        _commands.Refused = "describe";
        Assert.True((await Databases().SaveAsync(Knowing("create {database} as {letters}"), "shop", "file")).IsSuccess);
        Assert.Null(_commands.Said);
        Assert.Equal("shop", _commands.Ran[^1]);
    }

    [Fact]
    public async Task When_the_server_does_not_know_them_it_uses_its_own_and_that_is_said()
    {
        _commands.Said = "letters=strange";
        _commands.Refused = "create shop as";

        var made = await Databases().MakeLikeAsync(Knowing("create {database} as {letters}"), "shop", "file");

        Assert.True(made.IsSuccess);
        Assert.Equal(ProblemCodes.DatabaseOptionsNotKept, Assert.Single(made.Problems).Code);
        Assert.Equal(["create shop as strange", "create shop"], _commands.Ran);
    }

    [Theory]
    [InlineData("letters=x'; DROP DATABASE y")]
    [InlineData("letters=x' OR '1")]
    [InlineData("letters=x\\")]
    [InlineData("letters=\"x\"")]
    [InlineData("letters=`x`")]
    [InlineData("letters={database}")]
    [InlineData("letters=--x")]
    [InlineData("letters=")]
    [InlineData("letters=حرف")]
    [InlineData("LETTERS=x")]
    public async Task A_value_changed_in_the_file_never_reaches_a_statement(string said)
    {
        _commands.Said = said;

        var made = await Databases().MakeLikeAsync(Knowing("create {database} as '{letters}'"), "shop", "file");

        Assert.Equal(ProblemCodes.DatabaseOptionsNotKept, Assert.Single(made.Problems).Code);
        Assert.Equal(["create shop"], _commands.Ran);
    }

    [Theory]
    [InlineData("utf8mb4_unicode_ci")]
    [InlineData("C.UTF-8")]
    [InlineData("English_United States.1252")]
    [InlineData("Chinese (Simplified)_China.936")]
    [InlineData("English_Trinidad & Tobago.1252")]
    [InlineData("en-US-u-co-phonebk")]
    public void The_names_servers_use_are_accepted(string value) => Assert.True(DatabaseOptions.IsUsable(value));

    private sealed class Commands : IDatabaseCommands
    {
        public string Answer { get; set; } = string.Empty;

        public List<string> Ran { get; } = [];

        public Action<string>? During { get; set; }

        public Task<OperationResult<string>> RunAsync(DatabaseCommandRequest request, CancellationToken cancellationToken = default)
        {
            Ran.Add(string.Join(' ', request.Command.Arguments));
            During?.Invoke(Ran[^1]);

            // A program that is ended half way has no answer.
            return Task.FromResult(cancellationToken.IsCancellationRequested
                ? OperationResult<string>.Cancelled()
                : Refused is { } start && Ran[^1].StartsWith(start, StringComparison.Ordinal)
                ? OperationResult<string>.Failure(Problem.Error(ProblemCodes.DatabaseCommandFailed))
                : OperationResult<string>.Success(Answer));
        }

        /// <summary>What the file says about the database in it.</summary>
        public string? Said { get; set; }

        /// <summary>Requests the server refuses, by the start of their text.</summary>
        public string? Refused { get; set; }

        public Task<OperationResult> SaveAsync(
            DatabaseCommandRequest request, string file, string? note = null, CancellationToken cancellationToken = default)
        {
            Said = note;
            return Note(request);
        }

        public Task<string?> NoteAsync(string file, CancellationToken cancellationToken = default) => Task.FromResult(Said);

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
