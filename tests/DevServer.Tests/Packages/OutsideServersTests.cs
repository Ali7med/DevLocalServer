using System.Text.Json;
using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Packages.Declarations;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>A server that somebody else installed (CR-107), against the description that is shipped.</summary>
public sealed class OutsideServersTests
{
    private static string Content => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Content", "OutsideServers.json"));

    internal static IReadOnlyList<DeclaredOutsideServers.Kind> Shipped() =>
        [.. JsonSerializer.Deserialize<DeclaredOutsideServers.Document>(Content, JsonSerializerOptions.Web)!.Servers!.Select(DeclaredOutsideServers.Read)];

    private readonly Windows _windows = new();

    private DeclaredOutsideServers Servers() => new(new Source(), _windows, NullLogger<DeclaredOutsideServers>.Instance, @"C:\Program Files");

    [Fact]
    public async Task Every_instance_is_a_server_with_its_own_name_and_address()
    {
        _windows.Services.AddRange(["MSSQL$ALPHA", "MSSQLSERVER", "MSSQLFDLauncher$ALPHA", "MSSQLLaunchpad$ALPHA", "SQLAgent$ALPHA", "SQLBrowser", "Spooler"]);

        var found = await Servers().ListAsync();

        Assert.Equal(["SQL Server ALPHA", "SQL Server MSSQLSERVER"], found.Select(entry => entry.Title));
        Assert.Equal([new OutsideServer("MSSQL$ALPHA", @".\ALPHA"), new OutsideServer("MSSQLSERVER", ".")], found.Select(entry => entry.Record.Outside!));
        Assert.All(found, entry => Assert.Empty(entry.Record.CreatedPaths));
    }

    [Fact]
    public async Task It_is_worked_with_by_the_account_of_the_user_and_the_file_is_the_servers()
    {
        _windows.Services.Add("MSSQL$ALPHA");
        var servers = Servers();
        var record = (await servers.ListAsync())[0].Record;

        var declared = servers.Databases(record)!;

        Assert.Equal(@".\ALPHA", declared.Address);
        Assert.Equal(@"NT SERVICE\MSSQL$ALPHA", declared.Account);
        Assert.Equal("bak", declared.Format!.Extension);
        Assert.Contains("-E", declared.List.Arguments);
        Assert.Contains(@".\ALPHA", declared.List.Arguments);
        Assert.All(new[] { declared.Save, declared.Load }, command => Assert.Contains(DeclaredDatabaseServer.FilePlaceholder, command.Arguments[^1], StringComparison.Ordinal));
        Assert.All(
            new[] { declared.Create, declared.Remove, declared.Save, declared.Load, declared.Content! },
            command => Assert.Contains(DeclaredDatabaseServer.DatabasePlaceholder, command.Arguments[^1], StringComparison.Ordinal));
    }

    [Fact]
    public async Task It_can_be_signed_in_to_with_an_account_of_its_own()
    {
        _windows.Services.Add("MSSQL$ALPHA");
        var servers = Servers();
        var record = (await servers.ListAsync())[0].Record;
        var connection = new DatabaseConnection { PackageId = record.PackageId, Id = record.Version, User = "sa", Password = "secret" };

        var declared = servers.Databases(record, connection)!;

        Assert.DoesNotContain("-E", declared.List.Arguments);
        Assert.Equal("sa", declared.List.Arguments[declared.List.Arguments.ToList().IndexOf("-U") + 1]);
        Assert.DoesNotContain(declared.List.Arguments, argument => argument.Contains("secret", StringComparison.Ordinal));
        Assert.Equal(["secret"], declared.Environment.Values);
        Assert.Equal("sa", declared.User);

        // Whoever only said when it is saved goes on as the user of Windows.
        Assert.Contains("-E", servers.Databases(record, connection with { User = string.Empty })!.List.Arguments);
    }

    [Theory]
    [InlineData(@"PC\ONE", 0, @"PC\ONE", @"PC\ONE")]
    [InlineData("db.example.com", 1433, "tcp:db.example.com,1433", "db.example.com:1433")]
    public async Task One_can_be_added_by_its_address_without_any_on_this_computer(string host, int port, string asked, string shown)
    {
        using var programs = new Support.TemporaryDirectory();
        var program = Path.Combine(programs.Path, "Microsoft SQL Server", "Client SDK", "ODBC", "180", "Tools", "Binn", "SQLCMD.EXE");
        var servers = new DeclaredOutsideServers(new Source(), _windows, NullLogger<DeclaredOutsideServers>.Instance, programs.Path);
        Assert.Empty(servers.Kinds());
        Assert.Empty(await servers.ListAsync());
        Directory.CreateDirectory(Path.GetDirectoryName(program)!);
        await File.WriteAllTextAsync(program, string.Empty);

        var kind = Assert.Single(servers.Kinds());
        Assert.Equal(("SQL Server", 1433, true, true), (kind.Name, kind.Port, kind.IsOutside, kind.IsInstalled));

        var connection = new DatabaseConnection { PackageId = kind.PackageId, Id = "connection-a", IsAdded = true, Host = host, Port = port };
        var here = servers.Databases(connection)!;
        Assert.Equal(program, here.List.Executable);
        Assert.Equal(asked, here.List.Arguments[here.List.Arguments.ToList().IndexOf("-S") + 1]);
        Assert.Equal((shown, "S-1-5-80-0", null), (here.Address, here.Account, here.Exchange));
        Assert.Contains("-E", here.List.Arguments);

        // Nobody waits for one that is switched off as long as for the one of this computer.
        Assert.Equal("6", here.List.Arguments[here.List.Arguments.ToList().IndexOf("-l") + 1]);

        // On another computer Windows cannot let an account of that one into a folder here.
        var shared = servers.Databases(connection with { Folder = @"\\pc\share", User = "sa", Password = "secret" })!;
        Assert.Equal((null, @"\\pc\share"), (shared.Account, shared.Exchange));
        Assert.DoesNotContain("-E", shared.List.Arguments);
        Assert.Null(servers.Databases(connection with { PackageId = PackageId.TryCreate("mysql", out var other) ? other.Value : default }));
    }

    [Fact]
    public async Task Windows_is_asked_about_those_and_the_own_registry_about_everything_else()
    {
        _windows.Services.Add("MSSQL$ALPHA");
        var servers = Servers();
        var record = (await servers.ListAsync())[0].Record;
        var own = new Support.FakeServiceRegistry();
        var registry = new OutsideServiceRegistry(own, servers, _windows);
        var name = ServiceName.Derive(record.PackageId, record.Version);

        Assert.Equal(ServiceRunState.Stopped, registry.Query(name).State);
        Assert.True((await registry.StartAsync(name)).IsSuccess);
        Assert.Equal(["start MSSQL$ALPHA"], _windows.Asked);
        Assert.Equal(ServiceRunState.Running, registry.Query(name).State);

        // It runs, so there is nothing for the user to be asked.
        Assert.True((await registry.StartAsync(name)).IsSuccess);
        Assert.Single(_windows.Asked);

        Assert.True((await registry.StopAsync(name)).IsSuccess);
        Assert.Equal(["start MSSQL$ALPHA", "stop MSSQL$ALPHA"], _windows.Asked);
        Assert.False(registry.Query(ServiceName.Derive(PackageIdOf("other"), "1.0")).IsRegistered);
    }

    [Theory]
    [InlineData("MSSQLSERVER", true)]
    [InlineData("MSSQL$ALPHA", true)]
    [InlineData("mssql$a_1", true)]
    [InlineData("WinDefend", false)]
    [InlineData("MSSQL$", false)]
    [InlineData("MSSQL$ALPHA extra", false)]
    [InlineData("MSSQLSERVER\n", false)]
    [InlineData("MSSQLFDLauncher$ALPHA", false)]
    public void The_program_with_rights_takes_the_names_of_those_services_and_no_other(string name, bool isAllowed)
    {
        // The helper stands on its own and refers to nothing, so what it accepts is compared by its text.
        var source = File.ReadAllText(Path.Combine(Architecture.DocumentTests.FindRoot(), "src", "DevServer.Elevation", "DatabaseService.cs"));
        var allowed = Regex.Match(source, @"GeneratedRegex\(@""(?<pattern>[^""]+)""").Groups["pattern"].Value;

        Assert.Equal(isAllowed, Regex.IsMatch(name, allowed, RegexOptions.IgnoreCase));
    }

    private static PackageId PackageIdOf(string id) => PackageId.TryCreate(id, out var known) ? known.Value : default;

    private sealed class Source : IDeclarationSource
    {
        public Task<IReadOnlyDictionary<string, string>> ReadAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());

        public Task<string?> ReadTemplateAsync(string name, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        public Task<string?> ReadProjectTypesAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        public Task<string?> ReadOutsideServersAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(Content);
    }

    private sealed class Windows : IWindowsServices
    {
        private readonly HashSet<string> _running = [];

        public List<string> Services { get; } = [];

        public List<string> Asked { get; } = [];

        public IReadOnlyList<WindowsService> Named(Regex name) =>
            [.. Services.Where(service => name.IsMatch(service)).Order(StringComparer.OrdinalIgnoreCase).Select(service => new WindowsService(service, @"C:\sql\Binn\sqlservr.exe"))];

        public ServiceRegistryEntry Query(string service) => new()
        {
            IsRegistered = true, State = _running.Contains(service) ? ServiceRunState.Running : ServiceRunState.Stopped, WasAskedToStop = true,
        };

        public Task<OperationResult> StartAsync(string service, CancellationToken cancellationToken = default)
        {
            Asked.Add($"start {service}");
            _running.Add(service);
            return Task.FromResult(OperationResult.Success());
        }

        public Task<OperationResult> StopAsync(string service, CancellationToken cancellationToken = default)
        {
            Asked.Add($"stop {service}");
            _running.Remove(service);
            return Task.FromResult(OperationResult.Success());
        }
    }
}
