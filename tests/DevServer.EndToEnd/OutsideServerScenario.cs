using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using DevServer.Infrastructure.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>
/// A real SQL Server that this application did not install (CR-107): found, stopped, started, and its databases made,
/// saved, brought back, moved in a file and deleted. Whatever else is on the computer is not touched.
/// </summary>
internal sealed class OutsideServerScenario(RunPaths paths, ProcessGroup processes, Report report, bool withLaravel)
    : Scenario(paths, processes, report, Replace)
{
    private const string Instance = "DevServerEndToEnd";
    private const string Words = "مرحبا يا بغداد — it''s [x] 🌙";

    /// <summary>A service every Windows has, whose account is let into the folder the files go through.</summary>
    private const string StandIn = "Schedule";

    private IDatabases Databases => _services.GetRequiredService<IDatabases>();

    private IDatabaseBackups Backups => _services.GetRequiredService<IDatabaseBackups>();

    private static void Replace(IServiceCollection services)
    {
        services.AddSingleton<IWindowsServices, LocalInstance>();
        services.AddSingleton<IDeclarationSource>(provider => new Elsewhere(
            new ServiceCollection().AddSingleton(provider.GetRequiredService<IAppPaths>()).AddInfrastructure().BuildServiceProvider()
                .GetRequiredService<IDeclarationSource>()));
    }

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);

        // The driver needs a newer PHP than the one that is shipped with this application. What the provider listed since
        // can lie beside the archives.
        var listed = Path.Combine(_paths.DefaultDownloadDirectory, "provider-releases.json");

        if (withLaravel && File.Exists(listed))
        {
            File.Copy(listed, Path.Combine(_paths.DataDirectory, "provider-releases.json"), overwrite: true);
            await _services.GetRequiredService<IProviderReleases>().LoadAsync(cancellationToken);
        }

        LocalInstance.Run("delete", Instance);
        Require(_report.Check("an instance of this run's own", LocalInstance.Run("create", Instance).Contains(Instance, StringComparison.Ordinal)));

        var installed = _services.GetRequiredService<IInstalledServices>();
        var found = await installed.EverythingAsync(cancellationToken);
        Require(_report.Check("it is found, and not among what is installed here",
            found is [{ Record.Outside: not null, Name: "SQL Server" }] && (await installed.ListAsync(cancellationToken)).Count == 0, string.Join(", ", found.Select(entry => entry.Title))));
        var subject = found[0].Subject;

        _report.Check("it is not running at first", !(await _control.StatusAsync(subject, cancellationToken)).IsRunning);
        var started = await _control.StartAsync(new ServiceStartRequest { Subject = subject, RequestedBy = ServiceRequester.Person }, cancellationToken);
        Require(_report.Check("start", started.IsRunning, Describe(started.Problems)));

        var server = (await Databases.ServersAsync(cancellationToken)).Single();
        Require(_report.Check("its databases can be worked with", server.IsRunning && server.Declared.Address is not null));

        if (withLaravel)
        {
            await CheckLaravelAsync(server, cancellationToken);
        }
        else
        {
            await CheckAsync(server, cancellationToken);
        }

        var stopped = await _control.StopAsync(subject, cancellationToken);
        _report.Check("stop, and nobody calls that a crash", stopped is { IsRunning: false, TerminatedUnexpectedly: false }, Describe(stopped.Problems));
    }

    private async Task CheckAsync(DatabaseServer server, CancellationToken cancellationToken)
    {
        var own = await Databases.ListAsync(server, cancellationToken);
        Require(_report.Check("the ones it keeps for itself are not listed", own.Value is { Count: 0 }, Describe(own.Problems)));

        var made = await Databases.CreateAsync(server, "My Shop", cancellationToken);
        var again = await Databases.CreateAsync(server, "My Shop", cancellationToken);
        Require(_report.Check("two databases are made", (made.Value, again.Value) is ("my_shop", "my_shop_2"), Describe([.. made.Problems, .. again.Problems])));
        _report.Check("a new one is empty", (await Databases.IsEmptyAsync(server, "my_shop", cancellationToken)).Value);

        await AskAsync(server, $"USE my_shop; CREATE TABLE notes (body nvarchar(100)); INSERT notes VALUES (N'{Words}');", cancellationToken);
        _report.Check("and is not when there is something in it", !(await Databases.IsEmptyAsync(server, "my_shop", cancellationToken)).Value);

        var saved = await Backups.BackUpAsync(server, "my_shop", cancellationToken);
        Require(_report.Check("backup", saved.Value is { SizeInBytes: > 10_000 } && saved.Value.File.EndsWith(".bak.gz", StringComparison.Ordinal), Describe(saved.Problems)));
        _report.Check("it is on the list, with its server",
            (await Backups.ListAsync(cancellationToken)).Any(backup => backup.Database == "my_shop" && backup.PackageId == server.PackageId && backup.Version == server.Version));

        await AskAsync(server, "DELETE my_shop.dbo.notes;", cancellationToken);
        var restored = await Backups.RestoreAsync(server, saved.Value!, cancellationToken);
        _report.Check("restore brings every letter back", restored.IsSuccess && await NotesAsync(server, "my_shop", cancellationToken) == Words.Replace("''", "'"), Describe(restored.Problems));
        _report.Check("and others can open it again", await AskAsync(server, "SELECT user_access_desc FROM sys.databases WHERE name = 'my_shop'", cancellationToken) == "MULTI_USER");

        // A file for somebody else, and one from somebody else: as it is, and compressed.
        foreach (var name in new[] { "shop.bak", "shop.bak.gz" })
        {
            var file = Path.Combine(_paths.DataDirectory, name);
            var exported = await Backups.ExportAsync(server, "my_shop", file, cancellationToken);
            var target = $"from_{name.Replace('.', '_')}";
            var imported = await Backups.ImportAsync(server, new DatabaseImport(file, target, DatabaseImportMode.New), null, cancellationToken);
            _report.Check($"{name} goes out and into a new database",
                exported.IsSuccess && imported.IsSuccess && await NotesAsync(server, target, cancellationToken) == Words.Replace("''", "'"),
                Describe([.. exported.Problems, .. imported.Problems]));
        }

        var text = Path.Combine(_paths.DataDirectory, "text.bak");
        await File.WriteAllTextAsync(text, "CREATE TABLE x (id INT);", cancellationToken);
        var refused = await Backups.ImportAsync(server, new DatabaseImport(text, "never", DatabaseImportMode.New), null, cancellationToken);
        _report.Check("a file of another kind is refused before anything is made",
            refused.Problems is [{ Code: ProblemCodes.DatabaseFileOtherKind }] && !await IsThereAsync(server, "never", cancellationToken), Describe(refused.Problems));

        // Cut off in the middle: what was there comes back.
        var whole = await File.ReadAllBytesAsync(Path.Combine(_paths.DataDirectory, "shop.bak"), cancellationToken);
        var half = Path.Combine(_paths.DataDirectory, "half.bak");
        await File.WriteAllBytesAsync(half, whole[..(whole.Length / 2)], cancellationToken);
        var broken = await Backups.ImportAsync(server, new DatabaseImport(half, "my_shop", DatabaseImportMode.Replace), null, cancellationToken);
        _report.Check("a damaged file leaves the database as it was",
            broken.Problems is [{ Code: ProblemCodes.DatabaseImportPutBack }, ..] && await NotesAsync(server, "my_shop", cancellationToken) == Words.Replace("''", "'"), Describe(broken.Problems));

        var deleted = await Backups.DeleteDatabaseAsync(server, "my_shop_2", cancellationToken);
        _report.Check("one is deleted, and saved before", deleted.Value is not null && !await IsThereAsync(server, "my_shop_2", cancellationToken), Describe(deleted.Problems));

        // An account of the server itself, where the server takes such (CR-109).
        await AskAsync(server, "CREATE LOGIN boss WITH PASSWORD = N'Str0ng w $1#', CHECK_POLICY = OFF; ALTER SERVER ROLE sysadmin ADD MEMBER boss;", cancellationToken);
        var connection = new DatabaseConnection { PackageId = server.PackageId, Id = server.ConnectionId, User = "boss", Password = "Str0ng w $1#" };
        var wrong = await Databases.TryAsync(connection with { Password = "wrong" }, server, cancellationToken);
        var right = await Databases.TryAsync(connection, server, cancellationToken);
        _report.Check("an account of its own signs in with its password only",
            !wrong.IsSuccess && right.Value is { } seen && seen.Contains("my_shop"), Describe([.. wrong.Problems, .. right.Problems]));

        await CheckAddedAsync(server, connection, cancellationToken);

        var exchange = Path.Combine(_paths.DataDirectory, "exchange");
        _report.Check("nothing is left where the files went through", !Directory.Exists(exchange) || !Directory.EnumerateFileSystemEntries(exchange).Any());
        _report.Check("a backup nobody asked for is not made of somebody else's server", await RunScheduleAsync(cancellationToken) == 0);
    }

    /// <summary>The same server, added by its name as one of another computer would be (CR-109).</summary>
    private async Task CheckAddedAsync(DatabaseServer server, DatabaseConnection account, CancellationToken cancellationToken)
    {
        var kind = (await Databases.KindsAsync(cancellationToken)).Single(kind => kind.PackageId == server.PackageId);
        _report.Check("one can be added", kind is { IsInstalled: true, IsOutside: true, Port: 1433 }, kind.ToString());

        var shared = Directory.CreateDirectory(Path.Combine(_paths.DataDirectory, "shared")).FullName;
        var here = new DatabaseConnection { PackageId = server.PackageId, Id = "connection-here", IsAdded = true, Name = "Here", Host = $@"(localdb)\{Instance}", BacksUp = false };
        var connections = _services.GetRequiredService<IDatabaseConnections>();

        foreach (var connection in new[]
        {
            here,
            here with { Id = "connection-shared", Name = "Shared", Folder = shared, User = account.User, Password = account.Password },
            here with { Id = "connection-wrong", Name = "Wrong", User = account.User, Password = "wrong" },
            here with { Id = "connection-gone", Name = "Gone", Host = @"(localdb)\NoSuchInstance" },
        })
        {
            await connections.SaveAsync(connection, cancellationToken);
        }

        var added = await Databases.AddedAsync(cancellationToken);
        Require(_report.Check("those that let the user in are connected to, and the others say why",
            added.Select(one => one.IsRunning).SequenceEqual([true, true, false, false]) && added.Skip(2).All(one => one.Absence is { Code: ProblemCodes.DatabaseCommandFailed, Detail.Length: > 0 }),
            Describe(added.Skip(2).Select(one => one.Absence))));

        foreach (var one in added.Take(2))
        {
            var name = one.Connection!.Name;
            var saved = await Backups.BackUpAsync(one, "my_shop", cancellationToken);
            Require(_report.Check($"{name}: backup", saved.Value is { SizeInBytes: > 10_000 }, Describe(saved.Problems)));
            await AskAsync(server, "DELETE my_shop.dbo.notes;", cancellationToken);
            var restored = await Backups.RestoreAsync(one, saved.Value!, cancellationToken);
            _report.Check($"{name}: restore", restored.IsSuccess && await NotesAsync(server, "my_shop", cancellationToken) == Words.Replace("''", "'"), Describe(restored.Problems));
        }

        _report.Check("nothing is left in the shared folder", !Directory.EnumerateFileSystemEntries(shared).Any());

        foreach (var connection in connections.Current)
        {
            await connections.RemoveAsync(connection, cancellationToken);
        }
    }

    /// <summary>A new project that keeps its data there, with the part of PHP that speaks to it.</summary>
    private async Task CheckLaravelAsync(DatabaseServer server, CancellationToken cancellationToken)
    {
        var ports = FreePorts(2).Select(port => port.ToString()).ToArray();
        var root = Path.Combine(_paths.DataDirectory, "default");
        Directory.CreateDirectory(root);
        var php = await InstallAsync("php", cancellationToken, changed: new Dictionary<string, string> { ["port"] = ports[0] });
        await InstallAsync("nginx", cancellationToken, changed: new Dictionary<string, string>
        {
            ["port"] = ports[1], ["documentRoot"] = root, ["runtimeAddress"] = $"127.0.0.1:{ports[0]}",
        });
        await InstallAsync("composer", cancellationToken, hasService: false);

        var creator = _services.GetRequiredService<IProjectCreator>();
        var type = (await creator.KindsAsync(cancellationToken)).Single(kind => kind.Name == "Laravel").Type;
        var needs = await creator.NeedsAsync(type, cancellationToken);
        Require(_report.Check("it is offered for a new project, with what PHP needs for it",
            needs.Choices is [{ Module: "pdo_sqlsrv" }] && needs.Missing.Count == 0, string.Join(", ", needs.Choices)));

        var made = await creator.CreateAsync(
            new NewProjectRequest { Name = "Shop", Parent = Path.Combine(_paths.DataDirectory, "my sites"), Type = type, Database = needs.Choices[0].Server }, null, cancellationToken);
        Require(_report.Check("a Laravel project is made on it", made.Value?.Project is not null, Describe(made.Problems)));
        var project = made.Value!.Project!;

        var modules = await _services.GetRequiredService<IPackageModules>().ReadAsync(php.Installation, cancellationToken);
        _report.Check("PHP has the extension, in the version that was asked for",
            modules!.Modules.Single(module => module.Name == "pdo_sqlsrv") is { IsPresent: true, Version: { } version } && version.StartsWith("5.14", StringComparison.Ordinal),
            $"{modules.Modules.Single(module => module.Name == "pdo_sqlsrv").Version} in PHP {php.Installation.Version}");

        var settings = (await File.ReadAllLinesAsync(Path.Combine(project.Location, ".env"), cancellationToken))
            .Where(line => line.StartsWith("DB_", StringComparison.Ordinal)).ToArray();
        _report.Check("its settings lead there, without a password",
            settings.Contains("DB_CONNECTION=sqlsrv") && settings.Contains("DB_PORT=") && settings.Contains("DB_USERNAME=") && settings.Contains("DB_PASSWORD="), string.Join(" ", settings));

        var tables = await AskAsync(server, $"SELECT name FROM [{made.Value.Database}].sys.tables ORDER BY name", cancellationToken);
        _report.Check("Laravel made its tables there", tables.Contains("migrations", StringComparison.Ordinal) && tables.Contains("users", StringComparison.Ordinal), tables.ReplaceLineEndings(" "));

        // Through nginx and PHP, as a browser: a visit is written into the table of sessions.
        var projects = _services.GetRequiredService<Core.Modules.ProjectManager.IProjectOperations>();
        var started = await projects.StartAsync(project.Id, cancellationToken);
        var address = (await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken))[project.Id];
        var page = await GetAsync(address, cancellationToken);
        var visits = await AskAsync(server, $"SELECT COUNT(*) FROM [{made.Value.Database}].dbo.sessions", cancellationToken);
        _report.Check("its first page answers and has written into it", started.IsSuccess && page.Status == 200 && visits != "0",
            $"{page.Status}, {visits} sessions {Describe(started.Problems)}");

        await projects.StopAsync(project.Id, cancellationToken);
        _report.Check("stopping the project leaves the server running",
            (await Databases.ServersAsync(cancellationToken)).Single().IsRunning);
    }

    private async Task<int> RunScheduleAsync(CancellationToken cancellationToken)
    {
        await _services.GetRequiredService<IApplicationSettingsService>()
            .UpdateAsync(current => current with { BackupSchedule = Core.Configuration.BackupSchedule.Daily }, cancellationToken);

        return (await Backups.RunDueAsync(cancellationToken))?.Made ?? 0;
    }

    private async Task<bool> IsThereAsync(DatabaseServer server, string name, CancellationToken cancellationToken) =>
        (await Databases.ListAsync(server, cancellationToken)).Value?.Contains(name) == true;

    /// <summary>By its bytes: the program prints question marks for a line with a sign like the moon in it.</summary>
    private static async Task<string> NotesAsync(DatabaseServer server, string database, CancellationToken cancellationToken) =>
        Encoding.Unicode.GetString(Convert.FromHexString(await AskAsync(
            server, $"SELECT CONVERT(varchar(400), CAST(body AS varbinary(200)), 2) FROM [{database}].dbo.notes", cancellationToken)));

    private static async Task<string> AskAsync(DatabaseServer server, string statement, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(server.Declared.List.Executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8,
        };

        foreach (var argument in server.Declared.List.Arguments.SkipLast(1).Append($"SET NOCOUNT ON; {statement}"))
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync(cancellationToken);
        var said = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        return process.ExitCode == 0 ? said.Trim() : throw new InvalidOperationException(await errors);
    }

    public override async Task CleanUpAsync()
    {
        // It keeps them in the user's own folder, where they would stay behind.
        LocalInstance.Run("start", Instance);

        if (await Databases.ServersAsync() is [var server])
        {
            foreach (var name in (await Databases.ListAsync(server)).Value ?? [])
            {
                var removed = await Databases.RemoveAsync(server, name);
                _report.Check($"{name} is removed", removed.IsSuccess, Describe(removed.Problems));
            }
        }

        LocalInstance.Run("stop", Instance, "-k");
        LocalInstance.Run("delete", Instance);
        _report.Check("the instance is gone again", !LocalInstance.Run("info").Contains(Instance, StringComparison.OrdinalIgnoreCase));

        var files = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Microsoft SQL Server Local DB", "Instances", Instance);

        if (Directory.Exists(files))
        {
            Directory.Delete(files, recursive: true);
        }

        await base.CleanUpAsync();
    }

    /// <summary>The description that is shipped, with the name and the address of this run's instance.</summary>
    private sealed class Elsewhere(IDeclarationSource shipped) : IDeclarationSource
    {
        public Task<IReadOnlyDictionary<string, string>> ReadAllAsync(CancellationToken cancellationToken = default) => shipped.ReadAllAsync(cancellationToken);

        public Task<string?> ReadTemplateAsync(string name, CancellationToken cancellationToken = default) => shipped.ReadTemplateAsync(name, cancellationToken);

        public Task<string?> ReadProjectTypesAsync(CancellationToken cancellationToken = default) => shipped.ReadProjectTypesAsync(cancellationToken);

        public Task<string?> ReadPageProblemsAsync(CancellationToken cancellationToken = default) => shipped.ReadPageProblemsAsync(cancellationToken);

        public async Task<string?> ReadOutsideServersAsync(CancellationToken cancellationToken = default)
        {
            var content = JsonNode.Parse((await shipped.ReadOutsideServersAsync(cancellationToken))!)!;
            var server = content["servers"]![0]!;
            server["usualService"] = StandIn;
            server["usualAddress"] = $@"(localdb)\{Instance}";

            return content.ToJsonString();
        }
    }

    /// <summary>An SQL Server of the user's own, which needs no rights to be started and stopped.</summary>
    private sealed class LocalInstance : IWindowsServices
    {
        private bool _isRunning;

        public IReadOnlyList<WindowsService> Named(Regex name) => name.IsMatch(StandIn) ? [new WindowsService(StandIn, string.Empty)] : [];

        public ServiceRegistryEntry Query(string service) => new()
        {
            IsRegistered = true,
            State = _isRunning ? ServiceRunState.Running : ServiceRunState.Stopped,
            WasAskedToStop = true,
        };

        public Task<OperationResult> StartAsync(string service, CancellationToken cancellationToken = default) => Task.Run(
            () =>
            {
                Run("start", Instance);
                _isRunning = true;
                return OperationResult.Success();
            }, cancellationToken);

        public Task<OperationResult> StopAsync(string service, CancellationToken cancellationToken = default) => Task.Run(
            () =>
            {
                Run("stop", Instance, "-i");
                _isRunning = false;
                return OperationResult.Success();
            }, cancellationToken);

        public static string Run(params string[] arguments)
        {
            var start = new ProcessStartInfo("sqllocaldb.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };

            foreach (var argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }

            using var process = Process.Start(start)!;
            var said = process.StandardOutput.ReadToEnd();
            process.WaitForExit();

            return said;
        }
    }
}
