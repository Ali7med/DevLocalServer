using System.Diagnostics;
using System.Net;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>
/// A Laravel project is described in a file. Then everything is removed, and a copy as a repository
/// holds it is set up from the file alone (CR-69).
/// </summary>
internal sealed class BlueprintScenario(RunPaths paths, ProcessGroup processes, Report report)
    : Scenario(paths, processes, report)
{
    private static readonly string[] Everything = ["php", "nginx", "mariadb", "composer"];

    private IProjectOperations Projects => _services.GetRequiredService<IProjectOperations>();

    private IProjectBlueprints Blueprints => _services.GetRequiredService<IProjectBlueprints>();

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        var installer = _services.GetRequiredService<IPackageInstaller>();
        var first = await installer.InstallAsync([.. Everything.Select(package => new WantedPackage(Id(package)))], null, cancellationToken);
        await AdoptAsync(cancellationToken);
        Require(_report.Check("the first computer is ready", first.IsSuccess, Describe(first.Problems)));

        var creator = _services.GetRequiredService<IProjectCreator>();
        var laravel = (await creator.KindsAsync(cancellationToken)).Single(kind => kind.Name == "Laravel").Type;
        var made = (await creator.CreateAsync(
            new NewProjectRequest { Name = "Shop", Parent = Path.Combine(_paths.DataDirectory, "first"), Type = laravel }, null, cancellationToken)).Value!;
        var original = made.Project!;

        // Something that is not on in a fresh PHP, so that the file has to say it.
        var php = Of("php");
        var changed = php.ConfigurationValues.ToDictionary(value => value.Key, value => value.Value);
        changed["extensions"] += ",sodium";
        var plan = _services.GetRequiredService<IPackageOperationPlanner>().PlanRepair(
            new RepairPlanRequest { InstallationRecord = php.Installation, SuppliedValues = changed, SettingsOnly = true });
        await _services.GetRequiredService<IPackageOperations>().RepairAsync(plan.Value!, cancellationToken);

        var written = await Blueprints.WriteAsync(original.Id, cancellationToken);
        var text = written.IsSuccess ? await File.ReadAllTextAsync(written.Value!, cancellationToken) : Describe(written.Problems);
        var described = await Blueprints.ReadAsync(original.Location, cancellationToken);
        Require(_report.Check("the project is described in one file",
            described is { Packages.Count: 3, Database: "shop" } && described.Modules[Id("php")].Contains("sodium") &&
                await Blueprints.IsMetAsync(original.Id, described, cancellationToken),
            text.Replace("\r", "").Replace("\n", " ")));

        // What a repository holds: no libraries, no settings of this computer.
        var copy = Path.Combine(_paths.DataDirectory, "second", "shop");
        CopyAsRepository(original.Location, copy);
        await RemoveEverythingAsync(original, cancellationToken);
        _report.Check("the second computer has nothing", (await InstalledAsync(cancellationToken)).Count == 0 && !File.Exists(Path.Combine(copy, ".env")) && !Directory.Exists(Path.Combine(copy, "vendor")));

        // PHP 8.5.9 is asked for as a version nobody offers any more.
        var file = Path.Combine(copy, "devserver.json");
        await File.WriteAllTextAsync(file, (await File.ReadAllTextAsync(file, cancellationToken)).Replace($"\"php\": \"{php.Installation.Version}\"", "\"php\": \"8.5.1\""), cancellationToken);

        var clock = Stopwatch.StartNew();
        var project = (await Projects.RegisterAsync(new ProjectRegistrationRequest { Name = "Shop", Location = copy, Type = laravel }, cancellationToken)).Value!;
        var needed = !await Blueprints.IsMetAsync(project.Id, (await Blueprints.ReadAsync(copy, cancellationToken))!, cancellationToken);
        var built = await Blueprints.BuildAsync(project.Id, null, cancellationToken);
        await AdoptAsync(cancellationToken);
        Require(_report.Check("a copy is set up from the file alone",
            needed && built.Value is { Installed.Count: 4, DatabaseMade: "shop" },
            $"{Seconds(clock)}, {built.Value?.EnvironmentName}, installed {string.Join(", ", built.Value?.Installed ?? [])} {Describe(built.Problems)}"));
        _report.Check("a version that is gone is replaced by one of its line, and said",
            built.Value!.Replaced is [{ Name: "PHP", Wanted: "8.5.1" } replaced] && replaced.Used == php.Installation.Version, string.Join(", ", built.Value.Replaced));
        _report.Check("the extension is on there too", Of("php").ConfigurationValues["extensions"].Split(',').Contains("sodium"));

        var started = await Projects.StartAsync(project.Id, cancellationToken);
        var address = (await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken))[project.Id];
        using var answer = await _http.GetAsync(address, cancellationToken);
        var body = await answer.Content.ReadAsStringAsync(cancellationToken);
        _report.Check("the copy answers",
            started.IsSuccess && answer.StatusCode == HttpStatusCode.OK && body.Contains("<title>Shop</title>", StringComparison.Ordinal),
            $"{address} {(int)answer.StatusCode} {Describe(started.Problems)} {body[..Math.Min(body.Length, 120)].ReplaceLineEndings(" ")}");

        var settings = await File.ReadAllTextAsync(Path.Combine(copy, ".env"), cancellationToken);
        clock.Restart();
        var again = await Blueprints.BuildAsync(project.Id, null, cancellationToken);
        _report.Check("doing it again changes nothing",
            again.Value is { Installed.Count: 0, DatabaseMade: null or "" } && await File.ReadAllTextAsync(Path.Combine(copy, ".env"), cancellationToken) == settings &&
                await Blueprints.IsMetAsync(project.Id, (await Blueprints.ReadAsync(copy, cancellationToken))!, cancellationToken),
            $"{Seconds(clock)} {Describe(again.Problems)}");

        await Projects.StopAsync(project.Id, cancellationToken);
    }

    private ServiceSubject Of(string package) => _installed.Single(entry => entry.Installation.PackageId.Value == package);

    private async Task RemoveEverythingAsync(Project project, CancellationToken cancellationToken)
    {
        await Projects.StopAsync(project.Id, cancellationToken);
        await Projects.RemoveAsync(new RemoveProjectRequest { ProjectId = project.Id }, cancellationToken);

        foreach (var subject in Enumerable.Reverse(_installed).ToArray())
        {
            await RemoveAsync(subject);
        }

        _installed.Clear();
        Directory.Delete(_paths.PackageDataDirectory, recursive: true);
        Directory.CreateDirectory(_paths.PackageDataDirectory);
    }

    private static void CopyAsRepository(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(from, file);

            if (name.StartsWith("vendor\\", StringComparison.Ordinal) || name == ".env" || name.EndsWith(".sqlite", StringComparison.Ordinal))
            {
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(to, name))!);
            File.Copy(file, Path.Combine(to, name));
        }
    }

    private async Task<List<ServiceSubject>> InstalledAsync(CancellationToken cancellationToken)
    {
        var found = new List<ServiceSubject>();

        foreach (var package in Everything)
        {
            foreach (var record in await _services.GetRequiredService<IVersionManager>().InstalledAsync(Id(package), cancellationToken))
            {
                var values = await _services.GetRequiredService<IPackageConfigurationStore>().ReadAsync(record.PackageId, record.Version, record.InstallRoot, cancellationToken);
                found.Add(new ServiceSubject { Installation = record, ConfigurationValues = values.Value?.Values ?? new Dictionary<string, string>() });
            }
        }

        return found;
    }

    private async Task AdoptAsync(CancellationToken cancellationToken)
    {
        _installed.Clear();
        _installed.AddRange(await InstalledAsync(cancellationToken));
    }
}
