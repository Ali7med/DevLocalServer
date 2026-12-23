using System.Net;
using System.Net.Sockets;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>Things are broken as they break for people, and the button beside the failure mends them (CR-68).</summary>
internal sealed class FixesScenario(RunPaths paths, ProcessGroup processes, Report report)
    : Scenario(paths, processes, report)
{
    private IProblemFixes Fixes => _services.GetRequiredService<IProblemFixes>();

    private IProjectOperations Projects => _services.GetRequiredService<IProjectOperations>();

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);

        // Nothing is installed. A project of its own kind says what it needs, and one press installs it.
        var folder = Path.Combine(_paths.DataDirectory, "my sites", "shop");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "index.php"), "<?php echo 'PHP ', PHP_VERSION, ' for shop';", cancellationToken);
        var kind = await Projects.IdentifyTypeAsync(folder, cancellationToken);
        var project = (await Projects.RegisterAsync(
            new ProjectRegistrationRequest { Name = "Shop", Location = folder, Type = kind.Type!.Value }, cancellationToken)).Value!;
        var setup = _services.GetRequiredService<IProjectEnvironmentSetup>();
        var missing = (await setup.SetUpAsync(project.Id, cancellationToken)).Value!.Missing;
        var install = await Fixes.InstallingAsync(missing, cancellationToken);
        var installed = await Fixes.ApplyAsync(install!, null, cancellationToken);
        await AdoptAsync(cancellationToken);
        Require(_report.Check("what a project needs is installed with one press, in the right order",
            installed.IsSuccess && _installed.Select(entry => entry.Installation.PackageId.Value).Order().SequenceEqual(["nginx", "php"]),
            $"{(install as ProblemFix.Install)?.Names is { } names} {string.Join(", ", _installed.Select(entry => $"{entry.Installation.PackageId.Value} {entry.Installation.Version} on {entry.ConfigurationValues["port"]}"))} {Describe(installed.Problems)}"));

        await setup.SetUpAsync(project.Id, cancellationToken);
        await CheckAnswersAsync("and the project answers", project, cancellationToken);
        await Projects.StopAsync(project.Id, cancellationToken);

        // Another program has taken the web server's port, and then PHP's.
        await CheckPortAsync("nginx", project, cancellationToken);
        await CheckPortAsync("php", project, cancellationToken);

        // A file of PHP is gone, as after an over-eager virus scanner.
        var php = _installed.Single(entry => entry.Installation.PackageId.Value == "php");
        File.Delete(Directory.EnumerateFiles(php.Installation.InstallRoot, "php8*.dll").First());
        var broken = await Projects.StartAsync(project.Id, cancellationToken);
        var fix = await Fixes.FindAsync(broken.Problems, new ProblemContext { Project = project.Id }, cancellationToken);
        var mended = fix is null ? null : await Fixes.ApplyAsync(fix, null, cancellationToken);
        _report.Check("a missing file of PHP: repair is offered and works",
            !broken.IsSuccess && fix is ProblemFix.Repair && mended is { IsSuccess: true }, $"{Describe(broken.Problems)} -> {fix?.GetType().Name} {Describe(mended?.Problems ?? [])}");
        await CheckAnswersAsync("and the project answers again", project, cancellationToken);

        // PHP is stopped behind the web server's back.
        await AdoptAsync(cancellationToken);
        await _control.StopAsync(Of("php"), cancellationToken);
        var nginx = (await _control.StatusAsync([Of("nginx"), Of("php")], cancellationToken))[0];
        fix = await Fixes.FindAsync(
            [Problem.Warning(ProblemCodes.ServiceRequirementNotRunning, nginx.Name.Value)], new ProblemContext(), cancellationToken);
        await Fixes.ApplyAsync(fix!, null, cancellationToken);
        _report.Check("a web server without PHP: starting PHP is offered and works",
            nginx.RequirementNotRunning && fix is ProblemFix.StartOther && (await _control.StatusAsync(Of("php"), cancellationToken)).IsRunning);
        await Projects.StopAsync(project.Id, cancellationToken);
    }

    private ServiceSubject Of(string package) => _installed.Single(entry => entry.Installation.PackageId.Value == package);

    private async Task CheckPortAsync(string package, Project project, CancellationToken cancellationToken)
    {
        var port = int.Parse(Of(package).ConfigurationValues["port"]);
        using var other = new TcpListener(IPAddress.Loopback, port);
        other.Start();

        var refused = await Projects.StartAsync(project.Id, cancellationToken);
        var fix = await Fixes.FindAsync(refused.Problems, new ProblemContext { Project = project.Id }, cancellationToken);
        var applied = fix is null ? null : await Fixes.ApplyAsync(fix, null, cancellationToken);
        await AdoptAsync(cancellationToken);

        _report.Check($"{package}: its port is taken, another one is offered and set",
            !refused.IsSuccess && fix is ProblemFix.ChangePort change && change.From == port && applied is { IsSuccess: true } && Of(package).ConfigurationValues["port"] == change.To.ToString(),
            $"{port} -> {(fix as ProblemFix.ChangePort)?.To} {Describe(applied?.Problems ?? refused.Problems)}");
        await CheckAnswersAsync($"{package}: the project answers while the other program keeps the old port", project, cancellationToken);
        await Projects.StopAsync(project.Id, cancellationToken);
        other.Stop();
    }

    private async Task CheckAnswersAsync(string name, Project project, CancellationToken cancellationToken)
    {
        var started = await Projects.StartAsync(project.Id, cancellationToken);
        var address = (await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken))[project.Id];
        using var answer = await _http.GetAsync(address, cancellationToken);
        var body = await answer.Content.ReadAsStringAsync(cancellationToken);
        Require(_report.Check(name, started.IsSuccess && body.Contains("for shop", StringComparison.Ordinal), $"{address} {(int)answer.StatusCode} {Describe(started.Problems)}"));
    }

    /// <summary>What this application installed by itself, with the settings it has now, so that it is removed at the end.</summary>
    private async Task AdoptAsync(CancellationToken cancellationToken)
    {
        _installed.Clear();

        foreach (var package in new[] { "php", "nginx" })
        {
            foreach (var record in await _services.GetRequiredService<IVersionManager>().InstalledAsync(Id(package), cancellationToken))
            {
                var values = await _services.GetRequiredService<IPackageConfigurationStore>().ReadAsync(record.PackageId, record.Version, record.InstallRoot, cancellationToken);
                _installed.Add(new ServiceSubject { Installation = record, ConfigurationValues = values.Value!.Values });
            }
        }
    }
}
