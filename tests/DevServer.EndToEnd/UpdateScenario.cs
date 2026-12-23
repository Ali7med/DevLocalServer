using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>What a running site stands on is updated under it, one program after the other (CR-75).</summary>
internal sealed class UpdateScenario(RunPaths paths, ProcessGroup processes, Report report)
    : Scenario(paths, processes, report)
{
    private readonly Dictionary<string, string> _now = [];
    private int _visits;
    private Uri _address = null!;
    private Project _project = null!;

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);

        var ports = FreePorts(3).Select(port => port.ToString()).ToArray();
        var database = await InstallAsync("mariadb", cancellationToken, "11.8.8", new Dictionary<string, string> { ["port"] = ports[0] });
        var php = await InstallAsync("php", cancellationToken, "8.5.9", new Dictionary<string, string> { ["port"] = ports[1] });
        var nginx = await InstallAsync("nginx", cancellationToken, "1.31.3", new Dictionary<string, string>
        {
            ["port"] = ports[2], ["documentRoot"] = _paths.DataDirectory, ["runtimeAddress"] = $"127.0.0.1:{ports[1]}",
        });

        foreach (var subject in new[] { database, php, nginx })
        {
            _now[subject.Installation.PackageId.Value] = subject.Installation.Version;
        }

        var projects = _services.GetRequiredService<IProjectOperations>();
        var setup = _services.GetRequiredService<IProjectEnvironmentSetup>();
        var made = new List<Project>();

        foreach (var name in new[] { "Shop", "متجر العطور" })
        {
            var folder = Path.Combine(_paths.DataDirectory, "sites", name);
            Site.Write(folder, int.Parse(ports[0]));
            var kind = await projects.IdentifyTypeAsync(folder, cancellationToken);
            var project = (await projects.RegisterAsync(new ProjectRegistrationRequest { Name = name, Location = folder, Type = kind.Type!.Value }, cancellationToken)).Value!;
            await setup.SetUpAsync(project.Id, cancellationToken);
            made.Add(project);
        }

        _project = made[0];
        var started = await projects.StartAsync(_project.Id, cancellationToken);
        _address = (await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken))[_project.Id];
        Require(_report.Check("a project runs", started.IsSuccess, Describe(started.Problems)));
        await CheckAsync("its page answers", cancellationToken);

        var found = await _services.GetRequiredService<IProviderReleases>().CheckAsync(cancellationToken);
        _report.Note($"unread: {string.Join(", ", found.Unread)}");

        // The new PHP cannot start the first time.
        var (from, newer) = await UpdateAsync(php, cancellationToken);
        var program = Path.Combine(newer.Installation.InstallRoot, "php-cgi.exe");
        File.Move(program, program + ".away");
        var updates = _services.GetRequiredService<IProjectUpdates>();
        var clock = Stopwatch.StartNew();
        var refused = await updates.MoveAsync(Id("php"), from, newer.Installation.Version, cancellationToken);
        _report.Check("a PHP that does not start leaves the projects where they are",
            refused is { Moved.Count: 0, Staying.Count: 2, Problems.Count: > 0 }, $"{Seconds(clock)} {Describe(refused.Problems)}");
        await CheckAsync("and the page answers on the old one", cancellationToken);
        File.Move(program + ".away", program);

        await MoveAsync(php, newer, cancellationToken);
        await MoveAsync(nginx, (await UpdateAsync(nginx, cancellationToken)).Newer, cancellationToken);
        await MoveAsync(database, (await UpdateAsync(database, cancellationToken)).Newer, cancellationToken);

        var stopped = await projects.StopAsync(_project.Id, cancellationToken);
        var all = new List<bool>();

        foreach (var subject in _installed)
        {
            all.Add((await _control.StatusAsync(subject, cancellationToken)).State == ServiceRunState.Stopped);
        }

        _report.Check("the project stops, and nothing of either version stays", stopped.IsSuccess && all.TrueForAll(done => done), Describe(stopped.Problems));

        _project = made[1];
        started = await projects.StartAsync(_project.Id, cancellationToken);
        _address = (await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken))[_project.Id];
        _report.Check("the project that was not running starts on the new ones", started.IsSuccess, Describe(started.Problems));
        await CheckAsync("and answers", cancellationToken);
        await projects.StopAsync(_project.Id, cancellationToken);
    }

    /// <summary>What the Packages page does, up to the projects.</summary>
    private async Task<(string From, ServiceSubject Newer)> UpdateAsync(ServiceSubject old, CancellationToken cancellationToken)
    {
        var id = old.Installation.PackageId;
        var available = await _operations.AvailableUpdateAsync(id, cancellationToken);
        Require(available.SelectedVersion is not null || _report.Check($"{id.Value}: an update is found", false, Describe(available.Problems)));

        var plan = _planner.PlanUpdate(new UpdatePlanRequest
        {
            Current = old.Installation,
            TargetVersion = available.SelectedVersion!,
            PackagesRoot = _paths.PackagesDirectory,
            SharedProgramsRoot = _paths.SharedProgramsDirectory,
            SuppliedValues = old.ConfigurationValues,
            DataDirectory = old.Installation.DataDirectory,
        });
        var clock = Stopwatch.StartNew();
        var result = await _operations.UpdateAsync(plan.Value!, new DownloadProgress(_report, id.Value), cancellationToken);
        Require(_report.Check($"{id.Value}: update {old.Installation.Version} to {available.SelectedVersion}",
            result.Result.IsSuccess && result.Record is not null, $"{Seconds(clock)} {Describe(result.Result.Problems)}"));

        var values = await _services.GetRequiredService<IPackageConfigurationStore>()
            .ReadAsync(id, result.Record!.Version, result.Record.InstallRoot, cancellationToken);
        var newer = new ServiceSubject { Installation = result.Record, ConfigurationValues = values.Value!.Values };
        _installed.Add(newer);

        return (result.FromVersion, newer);
    }

    private async Task MoveAsync(ServiceSubject old, ServiceSubject newer, CancellationToken cancellationToken)
    {
        var package = old.Installation.PackageId;
        var updates = _services.GetRequiredService<IProjectUpdates>();
        var said = await updates.WouldMoveAsync(package, old.Installation.Version, newer.Installation.Version, cancellationToken);
        var clock = Stopwatch.StartNew();
        var moved = await updates.MoveAsync(package, old.Installation.Version, newer.Installation.Version, cancellationToken);
        var before = await _control.StatusAsync(old, cancellationToken);
        var after = await _control.StatusAsync(newer, cancellationToken);
        var project = await _services.GetRequiredService<IProjectOperations>().StatusAsync(_project.Id, cancellationToken);

        _report.Check($"{package.Value}: both projects move, and the running one goes on",
            said.Count == 2 && moved.Moved.SequenceEqual(said) && !before.IsRunning && after.IsRunning && project.Value!.Status == ProjectStatus.Running,
            $"{Seconds(clock)} said {said.Count}, moved {moved.Moved.Count}, old {before.State}, new {after.State}, project {project.Value?.Status} {Describe(moved.Problems)}");

        _now[package.Value] = newer.Installation.Version;
        await CheckAsync($"{package.Value}: its page is made by the new one, with what the database had", cancellationToken);
    }

    private async Task CheckAsync(string name, CancellationToken cancellationToken)
    {
        using var answer = await _http.GetAsync(_address, cancellationToken);
        var body = await answer.Content.ReadAsStringAsync(cancellationToken);
        var server = answer.Headers.Server.ToString();
        var right = false;
        _visits++;

        try
        {
            var page = JsonDocument.Parse(body).RootElement;
            right = page.GetProperty("php").GetString() == _now["php"] && page.GetProperty("rows").GetInt32() == _visits &&
                page.GetProperty("database").GetString()!.StartsWith(_now["mariadb"], StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException)
        {
        }

        // The page also says who runs it. That identifies a person, so it is not printed.
        var said = Regex.Replace(body, "S-1-[0-9-]+", "(user)");
        Require(_report.Check(name, right, $"{server} {said[..Math.Min(said.Length, 220)]}"));
    }
}
