using System.Diagnostics;
using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>A site keeps things in the Redis-compatible server and in the document database (CR-71).</summary>
internal sealed class DataServersScenario(RunPaths paths, ProcessGroup processes, Report report)
    : Scenario(paths, processes, report)
{
    private const string Page =
        """
        <?php
        $redis = new Redis();
        $redis->connect('127.0.0.1', (int) $_GET['redis']);
        $visit = $redis->incr('visits');
        $redis->rPush('queue', "مرحبا $visit");
        // What Laravel's queues and locks are made of.
        $queued = $redis->eval("return redis.call('llen', KEYS[1])", ['queue'], 1);
        $mongo = new MongoDB\Driver\Manager('mongodb://127.0.0.1:' . (int) $_GET['mongo']);
        $write = new MongoDB\Driver\BulkWrite();
        $write->insert(['visit' => $visit, 'text' => 'مرحبا']);
        $mongo->executeBulkWrite('shop.visits', $write);
        $rows = $mongo->executeQuery('shop.visits', new MongoDB\Driver\Query([]))->toArray();
        echo json_encode(['visits' => $visit, 'queued' => $queued, 'last' => $redis->lIndex('queue', -1), 'documents' => count($rows), 'text' => end($rows)->text]);
        """;

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);

        var clock = Stopwatch.StartNew();
        var one = await _services.GetRequiredService<IPackageInstaller>().InstallAsync([new WantedPackage(Id("garnet"))], null, cancellationToken);
        var dotnet = await AdoptAsync("dotnet", cancellationToken);
        var garnet = await AdoptAsync("garnet", cancellationToken);
        Require(_report.Check("the Redis-compatible server brings what it runs on",
            one.IsSuccess && dotnet is not null && garnet is not null,
            $"{Seconds(clock)} {string.Join(", ", (one.Value ?? []).Select(record => $"{record.PackageId.Value} {record.Version}"))} {Describe(one.Problems)}"));

        var ports = FreePorts(3).Select(port => port.ToString()).ToArray();
        var mongo = await InstallAsync("mongodb", cancellationToken, changed: new Dictionary<string, string> { ["port"] = ports[0] });

        // The version this application shipped with is older than what the drivers are made for now.
        var old = await InstallAsync("php", cancellationToken, "8.5.9", new Dictionary<string, string> { ["port"] = FreePorts(1)[0].ToString() });
        var values = old.ConfigurationValues.ToDictionary(value => value.Key, value => value.Value);
        values["extensions"] += ",redis";
        var refused = await _operations.RepairAsync(
            _planner.PlanRepair(new RepairPlanRequest { InstallationRecord = old.Installation, SuppliedValues = values, SettingsOnly = true, ModulesToFetch = ["redis"] }).Value!, cancellationToken);
        _report.Check("a driver made for a newer PHP is refused, and says so",
            refused.Result.Problems.Any(problem => problem.Code == ProblemCodes.StepLibraryNeedsNewer) && !File.Exists(Path.Combine(old.Installation.InstallRoot, "ext", "php_redis.dll")),
            Describe(refused.Result.Problems));

        var found = await _services.GetRequiredService<IProviderReleases>().CheckAsync(cancellationToken);
        _report.Check("their providers name newer versions", found.Added.Any(release => release.PackageId == Id("php")),
            $"{string.Join(", ", found.Added.Select(release => $"{release.PackageId.Value} {release.Version}"))}; unread {string.Join(", ", found.Unread)}");

        var on = _planner.RequiredValues(Id("php"), PackageOperation.Install).Value!.Values.Single(value => value.Name == "extensions").DefaultValue;
        var php = await InstallAsync("php", cancellationToken, changed: new Dictionary<string, string> { ["port"] = ports[1], ["extensions"] = $"{on},redis,mongodb" });
        _report.Check("both drivers of PHP are where PHP looks for them",
            File.Exists(Path.Combine(php.Installation.InstallRoot, "ext", "php_redis.dll")) && File.Exists(Path.Combine(php.Installation.InstallRoot, "ext", "php_mongodb.dll")));

        var folder = Path.Combine(_paths.DataDirectory, "my site");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "index.php"), Page, cancellationToken);
        var nginx = await InstallAsync("nginx", cancellationToken, changed: new Dictionary<string, string>
        {
            ["port"] = ports[2], ["documentRoot"] = folder, ["runtimeAddress"] = $"127.0.0.1:{ports[1]}",
        });

        var data = new[] { garnet!, mongo };

        foreach (var subject in data.Concat([php, nginx]))
        {
            await StartAsync(subject, cancellationToken);
        }

        var address = new Uri($"http://127.0.0.1:{ports[2]}/?redis={garnet!.ConfigurationValues["port"]}&mongo={ports[0]}");
        await CheckAsync("a page uses both", address, 1, cancellationToken);
        await CheckAsync("and finds what it kept", address, 2, cancellationToken);

        using (var process = Running(garnet))
        {
            var host = process.Modules.Cast<ProcessModule>().First(module => module.ModuleName.Equals("hostfxr.dll", StringComparison.OrdinalIgnoreCase)).FileName;
            _report.Check("it runs on the .NET that was installed for it, not on this computer's", host.StartsWith(dotnet!.Installation.InstallRoot, StringComparison.OrdinalIgnoreCase), host);
        }

        foreach (var subject in data)
        {
            await _control.StopAsync(subject, cancellationToken);
            await StartAsync(subject, cancellationToken);
        }

        await CheckAsync("everything is there after a stop and a start", address, 3, cancellationToken);

        foreach (var subject in data)
        {
            using var process = Running(subject);
            process.Kill();
            await process.WaitForExitAsync(cancellationToken);
            await _control.StopAsync(subject, cancellationToken);
            await StartAsync(subject, cancellationToken);
        }

        await CheckAsync("and after a crash", address, 4, cancellationToken);

        // The same through the file that describes a project: PHP is gone, and comes back with both drivers.
        var projects = _services.GetRequiredService<IProjectOperations>();
        var blueprints = _services.GetRequiredService<IProjectBlueprints>();
        var kind = await projects.IdentifyTypeAsync(folder, cancellationToken);
        var project = (await projects.RegisterAsync(new ProjectRegistrationRequest { Name = "Visits", Location = folder, Type = kind.Type!.Value }, cancellationToken)).Value!;
        await _services.GetRequiredService<IProjectEnvironmentSetup>().SetUpAsync(project.Id, cancellationToken);
        var file = await blueprints.WriteAsync(project.Id, cancellationToken);
        await _control.StopAsync(php, cancellationToken);
        await RemoveAsync(php);
        _installed.Remove(php);
        clock.Restart();
        var built = await blueprints.BuildAsync(project.Id, null, cancellationToken);
        var again = await AdoptAsync("php", cancellationToken);
        _report.Check("the file of a project brings the drivers back",
            (await File.ReadAllTextAsync(file.Value!, cancellationToken)).Contains("\"redis\"", StringComparison.Ordinal) && built.IsSuccess &&
                again!.Installation.Version == php.Installation.Version && File.Exists(Path.Combine(again.Installation.InstallRoot, "ext", "php_redis.dll")),
            $"{Seconds(clock)} PHP {again?.Installation.Version} {Describe(built.Problems)}");
        await projects.StartAsync(project.Id, cancellationToken);
        var own = (await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken))[project.Id];
        await CheckAsync("and the project answers", new Uri(own, address.Query), 5, cancellationToken);
        await projects.StopAsync(project.Id, cancellationToken);
    }

    /// <summary>The server's own process. Only one of this run, never one the user has open.</summary>
    private static Process Running(ServiceSubject subject) => Process.GetProcesses().First(process =>
    {
        try
        {
            return process.ProcessName is "GarnetServer" or "mongod" &&
                process.MainModule!.FileName.StartsWith(subject.Installation.InstallRoot, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    });

    private async Task StartAsync(ServiceSubject subject, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var started = await _control.StartAsync(new ServiceStartRequest { Subject = subject, RequestedBy = ServiceRequester.Person }, cancellationToken);
        Require(_report.Check($"{subject.Installation.PackageId.Value} {subject.Installation.Version}: start",
            started.IsRunning && !started.RequirementNotRunning && started.Problems.Count == 0, $"{Seconds(clock)} {Describe(started.Problems)}"));
    }

    private async Task CheckAsync(string name, Uri address, int expected, CancellationToken cancellationToken)
    {
        using var answer = await _http.GetAsync(address, cancellationToken);
        var body = await answer.Content.ReadAsStringAsync(cancellationToken);
        var right = false;

        try
        {
            var page = JsonDocument.Parse(body).RootElement;
            right = page.GetProperty("visits").GetInt32() == expected && page.GetProperty("queued").GetInt32() == expected &&
                page.GetProperty("documents").GetInt32() == expected && page.GetProperty("last").GetString() == $"مرحبا {expected}" &&
                page.GetProperty("text").GetString() == "مرحبا";
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException)
        {
        }

        Require(_report.Check(name, right, body[..Math.Min(body.Length, 400)]));
    }

    private async Task<ServiceSubject?> AdoptAsync(string package, CancellationToken cancellationToken)
    {
        if ((await _services.GetRequiredService<IVersionManager>().InstalledAsync(Id(package), cancellationToken)) is not [{ } record, ..])
        {
            return null;
        }

        var values = await _services.GetRequiredService<IPackageConfigurationStore>().ReadAsync(record.PackageId, record.Version, record.InstallRoot, cancellationToken);
        var subject = new ServiceSubject { Installation = record, ConfigurationValues = values.Value!.Values };
        _installed.Add(subject);

        return subject;
    }
}
