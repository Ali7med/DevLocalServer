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
        new InstalledServices(new FakePackageIndexSource(), new FakeVersionManager(), new FakePackageConfigurationStore()),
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

    /// <summary>Making one would leave something in it that nobody asked for (CR-110).</summary>
    [Fact]
    public async Task Where_a_database_makes_itself_nothing_is_done_and_the_right_to_it_can_still_be_tried()
    {
        var server = FakeDatabases.Server(Acme, "1");
        server = server with { Declared = server.Declared with { MakesItself = true } };

        Assert.True((await Databases().MakeAsync(server, "shop")).IsSuccess);
        Assert.Empty(_commands.Ran);

        Assert.True((await Databases().MayMakeAsync(server)).IsSuccess);
        Assert.Equal(["create devserver_check", "remove devserver_check"], _commands.Ran.Select(ran => ran[..ran.LastIndexOf('_')]));

        _commands.Refused = "remove";
        Assert.False((await Databases().MayMakeAsync(server)).IsSuccess);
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
    [InlineData("shop.")]
    [InlineData("shop ")]
    [InlineData("..")]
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

    [Fact]
    public async Task Before_a_file_is_read_the_server_is_made_ready_for_what_it_gave_out_itself()
    {
        var server = FakeDatabases.Server(Acme, "1");
        server = server with
        {
            Declared = server.Declared with
            {
                Ready = new DatabaseCommand("client.exe", ["ready"]),
                Import = new DeclaredDatabaseImport { Program = new DatabaseCommand("client.exe", ["import", "{database}"]) },
            },
        };

        await Databases().LoadAsync(server, "shop", "x");
        await Databases().ImportAsync(server, "shop", "x");
        Assert.Equal(["ready", "load shop", "ready", "import shop"], _commands.Ran);

        // One that cannot be made ready says itself what it does not take.
        _commands.Refused = "ready";
        Assert.True((await Databases().LoadAsync(server, "shop", "x")).IsSuccess);
    }

    [Theory]
    [InlineData("shop", true)]
    [InlineData("Client_2-a", true)]
    [InlineData("2026", true)]
    [InlineData("", false)]
    [InlineData("-shop", false)]
    [InlineData("_shop", false)]
    [InlineData("my shop", false)]
    [InlineData("shop.old", false)]
    [InlineData("shop`; DROP", false)]
    [InlineData("متجر", false)]
    [InlineData("nul", false)]
    [InlineData("COM1", false)]
    public void A_name_the_user_types_is_plain(string name, bool isNew)
    {
        Assert.Equal(isNew, DatabaseName.IsNew(name));
        Assert.False(DatabaseName.IsNew(new string('a', DatabaseName.Longest + 1)));
        Assert.True(DatabaseName.IsNew(new string('a', DatabaseName.Longest)));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("\r\n", true)]
    [InlineData("users\n", false)]
    public async Task A_database_is_empty_when_the_server_names_nothing_in_it(string answer, bool isEmpty)
    {
        var server = FakeDatabases.Server(Acme, "1");
        _commands.Answer = answer;

        // One that cannot be asked is not called empty: something could be lost.
        Assert.False((await Databases().IsEmptyAsync(server, "shop")).Value);

        server = server with { Declared = server.Declared with { Content = new DatabaseCommand("client.exe", ["content {database}"]) } };
        Assert.Equal(isEmpty, (await Databases().IsEmptyAsync(server, "shop")).Value);
        Assert.Equal("content shop", _commands.Ran[^1]);
        Assert.Equal(ProblemCodes.DatabaseNameUnusable, (await Databases().IsEmptyAsync(server, "a'b")).Problems[0].Code);
    }

    [Fact]
    public async Task A_file_is_imported_with_the_program_for_that_and_only_where_there_is_one()
    {
        var server = FakeDatabases.Server(Acme, "1");
        Assert.Equal(ProblemCodes.DatabaseImportUnsupported, (await Databases().ImportAsync(server, "shop", "a.sql")).Problems[0].Code);
        Assert.Equal(ProblemCodes.DatabaseImportUnsupported, (await Databases().InspectAsync(server, "a.sql")).Problems[0].Code);

        server = server with
        {
            Declared = server.Declared with { Import = new DeclaredDatabaseImport { Program = new DatabaseCommand("client.exe", ["import {database}"]) } },
        };

        Assert.True((await Databases().InspectAsync(server, "a.sql")).IsSuccess);
        Assert.True((await Databases().ImportAsync(server, "shop", "a.sql")).IsSuccess);
        Assert.Equal(["import shop"], _commands.Ran);
        Assert.Equal(ProblemCodes.DatabaseNameUnusable, (await Databases().ImportAsync(server, "system", "a.sql")).Problems[0].Code);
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
        public Task<OperationResult<DatabaseFileContent>> InspectAsync(
            DeclaredDatabaseImport import, string file, IProgress<DatabaseFileProgress>? progress = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<DatabaseFileContent>.Success(new DatabaseFileContent([], [])));

        public Task<OperationResult> ImportAsync(
            DatabaseCommandRequest request, DeclaredDatabaseImport import, string file, IProgress<DatabaseFileProgress>? progress = null, CancellationToken cancellationToken = default) =>
            Note(request);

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

        public DeclaredDatabaseServer? Server(
            InstallationRecord record, IReadOnlyDictionary<string, string> configurationValues, DatabaseConnection? connection) => null;

        public DeclaredDatabaseServer? Elsewhere(DatabaseConnection connection) => null;

        public IReadOnlyList<DatabaseKind> Kinds() => [];
    }
}
