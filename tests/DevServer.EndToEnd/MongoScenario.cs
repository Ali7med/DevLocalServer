using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>The databases of a real MongoDB, which has no client of its own and makes backups with tools of another Package (CR-110).</summary>
internal sealed class MongoScenario(RunPaths paths, ProcessGroup processes, Report report)
    : Scenario(paths, processes, report)
{
    private const string Words = "مرحبا يا بغداد — it's \"x\" \\ 🌙";

    /// <summary>With what a command line and the tools' file would take for something else. MongoDB takes no Arabic beside Latin letters.</summary>
    private const string Password = "p@ss \"w\" 'x' $1 #é: \\ %PATH%";

    private IDatabases Databases => _services.GetRequiredService<IDatabases>();

    private IDatabaseBackups Backups => _services.GetRequiredService<IDatabaseBackups>();

    private IDatabaseConnections Connections => _services.GetRequiredService<IDatabaseConnections>();

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        var port = FreePorts(1)[0];
        var subject = await InstallAsync("mongodb", cancellationToken, "8.0", new Dictionary<string, string> { ["port"] = $"{port}" });
        await StartAsync(subject, cancellationToken);

        // ----- without the tools
        var server = await ServerAsync(subject, cancellationToken);
        await FillAsync(server, "shop", cancellationToken);
        var listed = await Databases.ListAsync(server, cancellationToken);
        Require(_report.Check("without the tools its databases are listed, and not its own", !server.HasPrograms && listed.Value is ["shop"], $"{string.Join(", ", listed.Value ?? [])} {Describe(listed.Problems)}"));
        _report.Check("the schedule waits for the tools", await Backups.RunDueAsync(cancellationToken) is null);

        var kind = (await Databases.KindsAsync(cancellationToken)).Single(kind => kind.PackageId == server.PackageId);
        await InstallAsync("mongodb-tools", cancellationToken, hasService: false);
        var now = (await Databases.KindsAsync(cancellationToken)).Single(kind => kind.PackageId == server.PackageId);
        _report.Check("they are what has to be installed", kind is { IsInstalled: false, Programs: "MongoDB Database Tools" } && now.IsInstalled);

        // ----- everything the page does
        server = await ServerAsync(subject, cancellationToken);
        await CheckAsync("open", server, cancellationToken);

        // ----- with accounts
        foreach (var user in new[]
        {
            new { createUser = "boss", pwd = Password, roles = new[] { new { role = "root", db = "admin" } }, mechanisms = new[] { "SCRAM-SHA-256", "SCRAM-SHA-1" } },
            new { createUser = "old", pwd = Password, roles = new[] { new { role = "root", db = "admin" } }, mechanisms = new[] { "SCRAM-SHA-1" } },
            new { createUser = "limited", pwd = Password, roles = new[] { new { role = "readWrite", db = "shop" } }, mechanisms = new[] { "SCRAM-SHA-256" } },
        })
        {
            await AskAsync(server, "admin", JsonSerializer.Serialize(user), cancellationToken);
        }

        await _control.StopAsync(subject, cancellationToken);
        await File.AppendAllTextAsync(Path.Combine(subject.Installation.InstallRoot, "mongod.cfg"), "\nsecurity:\n  authorization: enabled\n", cancellationToken);
        await StartAsync(subject, cancellationToken);

        server = await ServerAsync(subject, cancellationToken);
        var refused = await Databases.ListAsync(server, cancellationToken);
        _report.Check("a server with accounts refuses, and says why", refused.Problems is [{ Code: ProblemCodes.DatabaseCommandFailed, Detail: { } said }] && said.Contains("authentication", StringComparison.Ordinal), Describe(refused.Problems));

        var boss = new DatabaseConnection { PackageId = server.PackageId, Id = server.ConnectionId, User = "boss", Password = Password };
        var wrong = await Databases.TryAsync(boss with { Password = "wrong" }, server, cancellationToken);
        var old = await Databases.TryAsync(boss with { User = "old" }, server, cancellationToken);
        var right = await Databases.TryAsync(boss, server, cancellationToken);
        Require(_report.Check("both ways to sign in work, and only with the password",
            !wrong.IsSuccess && old.Value?.Contains("shop") == true && right.Value?.Contains("shop") == true, Describe([.. wrong.Problems, .. old.Problems, .. right.Problems])));
        await Connections.SaveAsync(boss, cancellationToken);
        await CheckAsync("with an account", await ServerAsync(subject, cancellationToken), cancellationToken);

        // ----- by its address
        var added = new DatabaseConnection
        {
            PackageId = server.PackageId, Id = "connection-boss", IsAdded = true, Name = "Boss", Host = "127.0.0.1", Port = port, User = "boss", Password = Password, BacksUp = false,
        };
        await Connections.SaveAsync(added, cancellationToken);
        await Connections.SaveAsync(added with { Id = "connection-limited", Name = "Limited", User = "limited" }, cancellationToken);
        var servers = await Databases.AddedAsync(cancellationToken);
        Require(_report.Check("it can be added", servers.All(one => one is { IsRunning: true, HasPrograms: true })));
        await CheckAsync("added", servers[0], cancellationToken);

        var limited = servers[1];
        var seen = await Databases.ListAsync(limited, cancellationToken);
        var saved = await Backups.BackUpAsync(limited, "shop", cancellationToken);
        _report.Check("an account sees what it may, and can back it up", seen.Value is ["shop"] && saved.Value is not null, $"{string.Join(", ", seen.Value ?? [])} {Describe([.. seen.Problems, .. saved.Problems])}");
        var restored = await Backups.RestoreAsync(limited, saved.Value!, cancellationToken);
        _report.Check("it replaces nothing it could not make again", restored.Problems is [{ Code: ProblemCodes.DatabaseMayNotCreate }, ..] && await IsWholeAsync(servers[0], "shop", cancellationToken), Describe(restored.Problems));
        await _control.StopAsync(subject, cancellationToken);

        await CheckEncryptedAsync(subject, added with { User = string.Empty, Password = string.Empty }, cancellationToken);
    }

    private async Task CheckAsync(string name, DatabaseServer server, CancellationToken cancellationToken)
    {
        _report.Check($"{name}: what is empty is known", (await Databases.IsEmptyAsync(server, "nothing", cancellationToken)).Value && !(await Databases.IsEmptyAsync(server, "shop", cancellationToken)).Value);

        var saved = await Backups.BackUpAsync(server, "shop", cancellationToken);
        Require(_report.Check($"{name}: backup", saved.Value is { SizeInBytes: > 200 } && saved.Value.File.EndsWith(".archive.gz", StringComparison.Ordinal), Describe(saved.Problems)));
        await AskAsync(server, "shop", """{"delete":"notes","deletes":[{"q":{},"limit":0}]}""", cancellationToken);
        await AskAsync(server, "shop", """{"insert":"later","documents":[{"a":1}]}""", cancellationToken);
        var restored = await Backups.RestoreAsync(server, saved.Value!, cancellationToken);
        _report.Check($"{name}: restore brings every letter, the index and the view back, and nothing else",
            restored.IsSuccess && await IsWholeAsync(server, "shop", cancellationToken), Describe(restored.Problems));

        foreach (var file in new[] { "out.archive", "out.archive.gz" }.Select(file => Path.Combine(_paths.DataDirectory, file)))
        {
            var target = $"from_{Path.GetFileName(file).Replace('.', '_')}";
            var exported = await Backups.ExportAsync(server, "shop", file, cancellationToken);
            var imported = await Backups.ImportAsync(server, new DatabaseImport(file, target, DatabaseImportMode.New), null, cancellationToken);
            _report.Check($"{name}: {Path.GetFileName(file)} goes out and into a new database",
                exported.IsSuccess && imported is { IsSuccess: true, Problems: [{ Code: ProblemCodes.DatabaseFileFromAnother, Component: "shop" }] } && await IsWholeAsync(server, target, cancellationToken),
                Describe([.. exported.Problems, .. imported.Problems]));
            var deleted = await Backups.DeleteDatabaseAsync(server, target, cancellationToken);
            _report.Check($"{name}: it is saved and deleted", deleted.IsSuccess && (await Databases.ListAsync(server, cancellationToken)).Value is ["shop"], Describe(deleted.Problems));
        }

        // Cut off in the middle, and something else.
        var whole = await File.ReadAllBytesAsync(Path.Combine(_paths.DataDirectory, "out.archive"), cancellationToken);
        var half = Path.Combine(_paths.DataDirectory, "half.archive");
        await File.WriteAllBytesAsync(half, whole[..(whole.Length - 60)], cancellationToken);
        var broken = await Backups.ImportAsync(server, new DatabaseImport(half, "shop", DatabaseImportMode.Replace), null, cancellationToken);
        _report.Check($"{name}: a damaged file leaves the database as it was",
            broken.Problems is [{ Code: ProblemCodes.DatabaseImportPutBack }, ..] && await IsWholeAsync(server, "shop", cancellationToken), Describe(broken.Problems));

        var text = Path.Combine(_paths.DataDirectory, "text.archive");
        await File.WriteAllTextAsync(text, "CREATE TABLE x (id INT);", cancellationToken);
        var other = await Backups.ImportAsync(server, new DatabaseImport(text, "never", DatabaseImportMode.New), null, cancellationToken);
        _report.Check($"{name}: a file of another kind is refused", other.Problems is [{ Code: ProblemCodes.DatabaseFileOtherKind }], Describe(other.Problems));

        var due = await Backups.RunDueAsync(cancellationToken);
        _report.Check($"{name}: the schedule has nothing to complain about", due is null or { Failed.Count: 0 }, Describe(due?.Failed ?? []));
    }

    /// <summary>A server that talks to nobody who does not encrypt, with a certificate it made itself.</summary>
    private async Task CheckEncryptedAsync(ServiceSubject subject, DatabaseConnection open, CancellationToken cancellationToken)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_paths.DataDirectory, "encrypted")).FullName;
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(2));
        var file = Path.Combine(folder, "server.pem");
        await File.WriteAllTextAsync(file, $"{certificate.ExportCertificatePem()}\n{key.ExportPkcs8PrivateKeyPem()}\n", cancellationToken);

        var port = FreePorts(1)[0];
        var start = new ProcessStartInfo(Path.Combine(subject.Installation.InstallRoot, "bin", "mongod.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true,
            ArgumentList =
            {
                "--dbpath", Directory.CreateDirectory(Path.Combine(folder, "data")).FullName, "--port", $"{port}", "--bind_ip", "127.0.0.1",
                "--tlsMode", "requireTLS", "--tlsCertificateKeyFile", file, "--tlsCAFile", file, "--tlsAllowConnectionsWithoutCertificates", "--logpath", Path.Combine(folder, "server.log"),
            },
        };
        using var process = Process.Start(start)!;

        try
        {
            var encrypted = open with { Id = "connection-encrypted", Name = "Encrypted", Port = port, IsEncrypted = true };

            if (!_report.Check("a server that wants encryption is reached with it",
                await WaitAsync(async () => (await Databases.TryAsync(encrypted, null, cancellationToken)).IsSuccess, 60), Describe((await Databases.TryAsync(encrypted, null, cancellationToken)).Problems)))
            {
                return;
            }

            var plain = await Databases.TryAsync(encrypted with { IsEncrypted = false }, null, cancellationToken);
            _report.Check("and not without, which is said", plain.Problems is [{ Code: ProblemCodes.DatabaseServerHungUp }], Describe(plain.Problems));

            await Connections.SaveAsync(encrypted, cancellationToken);
            var server = (await Databases.ServerAsync(encrypted.PackageId, encrypted.Id, cancellationToken))!;
            await FillAsync(server, "shop", cancellationToken);
            await CheckAsync("encrypted", server, cancellationToken);
        }
        finally
        {
            process.Kill();
            await process.WaitForExitAsync(CancellationToken.None);
        }
    }

    private async Task StartAsync(ServiceSubject subject, CancellationToken cancellationToken)
    {
        var started = await _control.StartAsync(new ServiceStartRequest { Subject = subject, RequestedBy = ServiceRequester.Person }, cancellationToken);
        Require(_report.Check("start", started.IsRunning, Describe(started.Problems)));
    }

    private async Task<DatabaseServer> ServerAsync(ServiceSubject subject, CancellationToken cancellationToken) =>
        (await Databases.ServerAsync(subject.Installation.PackageId, subject.Installation.Version, cancellationToken))!;

    private async Task FillAsync(DatabaseServer server, string database, CancellationToken cancellationToken)
    {
        await AskAsync(server, database, JsonSerializer.Serialize(new
        {
            insert = "notes",
            documents = Enumerable.Range(1, 500).Select(number => new { number, body = Words, more = new { list = new object?[] { 1.5, null, true, "x" } } }),
        }), cancellationToken);
        await AskAsync(server, database, """{"createIndexes":"notes","indexes":[{"key":{"number":1},"name":"by_number","unique":true}]}""", cancellationToken);
        await AskAsync(server, database, """{"create":"first","viewOn":"notes","pipeline":[{"$match":{"number":1}}]}""", cancellationToken);
    }

    private async Task<bool> IsWholeAsync(DatabaseServer server, string database, CancellationToken cancellationToken) =>
        await AskAsync(server, database, """{"count":"notes"}""", cancellationToken, "n") == "500" &&
        await AskAsync(server, database, """{"find":"first"}""", cancellationToken, "cursor.firstBatch.body") == Words &&
        (await AskAsync(server, database, """{"listIndexes":"notes"}""", cancellationToken, "cursor.firstBatch.name")).Contains("by_number", StringComparison.Ordinal) &&
        !(await AskAsync(server, database, """{"listCollections":1}""", cancellationToken, "cursor.firstBatch.name")).Contains("later", StringComparison.Ordinal);

    /// <summary>Any command, in the way the page asks its own.</summary>
    private async Task<string> AskAsync(DatabaseServer server, string database, string command, CancellationToken cancellationToken, string? answer = null)
    {
        var list = server.Declared.List;
        string[] arguments =
        [
            .. list.Arguments.Where(argument => !argument.StartsWith("--database=", StringComparison.Ordinal) && !argument.StartsWith("--command=", StringComparison.Ordinal) && !argument.StartsWith("--answer=", StringComparison.Ordinal)),
            $"--database={database}", $"--command={command}", .. answer is null ? Array.Empty<string>() : [$"--answer={answer}"],
        ];
        var said = await _services.GetRequiredService<IDatabaseCommands>()
            .RunAsync(new DatabaseCommandRequest(list with { Arguments = arguments }, server.Declared.Environment), cancellationToken);
        Require(said.IsSuccess || _report.Check("a command runs", false, Describe(said.Problems)));

        return said.Value!;
    }
}
