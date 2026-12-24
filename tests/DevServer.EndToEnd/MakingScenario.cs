using System.ComponentModel;
using System.Diagnostics;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>
/// A project that is still being made is on the list and cannot be used yet, and the servers around it are not
/// taken for broken (CR-88). A PHP script that waits stands in for a compiler, so nothing but the packages is
/// downloaded and nobody waits for a quarter of an hour.
/// </summary>
internal sealed class MakingScenario(RunPaths paths, ProcessGroup processes, Report report)
    : Scenario(paths, processes, report, services => services.AddSingleton<IProjectTypeSource, SlowKind>())
{
    /// <summary>Writes the page, and goes on until somebody puts a file called <c>go</c> beside it.</summary>
    private const string Script =
        "file_put_contents('index.php', '<?php echo \"made \" . PHP_VERSION;'); " +
        "for ($i = 0; $i < 600 && !file_exists('go'); $i++) { echo \"working on $i\\n\"; usleep(100000); }";

    private IProjectCreator Creator => _services.GetRequiredService<IProjectCreator>();

    private IProjectOperations Projects => _services.GetRequiredService<IProjectOperations>();

    private IProjectActivity Activity => _services.GetRequiredService<IProjectActivity>();

    private string Parent => Path.Combine(_paths.DataDirectory, "my sites");

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        var ports = FreePorts(2).Select(port => port.ToString()).ToArray();
        var folder = Path.Combine(_paths.DataDirectory, "default");
        Directory.CreateDirectory(folder);

        var php = await InstallAsync("php", cancellationToken, changed: new Dictionary<string, string> { ["port"] = ports[0] });
        var nginx = await InstallAsync("nginx", cancellationToken, changed: new Dictionary<string, string>
        {
            ["port"] = ports[1], ["documentRoot"] = folder, ["runtimeAddress"] = $"127.0.0.1:{ports[0]}",
        });

        var first = await CheckMadeAsync("First", nginx, cancellationToken);
        await CheckStoppedAsync(cancellationToken);
        await CheckNoFalseAlarmAsync(nginx, php, cancellationToken);
        await CheckLookAsync(cancellationToken);
        await CheckRequirementAsync(first, nginx, php, cancellationToken);

        foreach (var project in await Projects.ListAsync(cancellationToken))
        {
            await Projects.StopAsync(project.Id, cancellationToken);
        }
    }

    /// <summary>What was wrong: it could be started long before there was anything to start.</summary>
    private async Task<ProjectId> CheckMadeAsync(string name, ServiceSubject nginx, CancellationToken cancellationToken)
    {
        var (making, id) = await BeginAsync(name, cancellationToken);
        var job = Activity.Current.Single();
        _report.Check(
            "everybody can see how far it is",
            job is { IsMaking: true } && job.Name == name && job.Steps[^1].Step is ProjectJobStep.Files && job.Detail?.StartsWith("working on", StringComparison.Ordinal) == true,
            $"{job.Steps[^1].Step}: {job.Detail}");

        var early = await Projects.StartAsync(id, cancellationToken);
        _report.Check(
            "it is not started while it is being made",
            early.Problems is [{ Code: ProblemCodes.ProjectBeingMade }] && !(await _control.StatusAsync(nginx, cancellationToken)).IsRunning,
            Describe(early.Problems));

        // As the program that an AI tool talks to, or as this one after it was closed too early.
        await using (var other = Compose(_paths, replace: null))
        {
            await other.GetRequiredService<IOperationalStore>().InitializeAsync(cancellationToken);
            var elsewhere = await other.GetRequiredService<IProjectOperations>().StartAsync(id, cancellationToken);
            _report.Check("another program of DevServer does not start it either", elsewhere.Problems is [{ Code: ProblemCodes.ProjectUnfinished }], Describe(elsewhere.Problems));
        }

        var makers = Makers();
        _report.Check(
            "what makes it gives way to everything else",
            makers.Length > 0 && makers.All(maker => maker.Priority == ProcessPriorityClass.BelowNormal),
            string.Join(", ", makers.Select(maker => $"{maker.Name} {maker.Priority}")));

        await File.WriteAllTextAsync(Path.Combine(Parent, name.ToLowerInvariant(), "go"), string.Empty, cancellationToken);
        var made = await making;
        var written = await Projects.GetConfigurationAsync(id, cancellationToken);
        Require(_report.Check("it is finished", made.Value?.Project?.Id == id && Activity.Current.Count == 0 && written.Value is { IsUnfinished: false }, Describe(made.Problems)));

        var started = await Projects.StartAsync(id, cancellationToken);
        await CheckAnswersAsync(name, id, started, cancellationToken);
        return id;
    }

    private async Task CheckStoppedAsync(CancellationToken cancellationToken)
    {
        var (making, id) = await BeginAsync("Second", cancellationToken);
        var clock = Stopwatch.StartNew();
        Activity.Stop(Activity.Current.Single().Id);
        var result = await making;

        _report.Check(
            "one that is stopped from outside leaves nothing",
            result.IsCancelled && Makers().Length == 0 && Activity.Current.Count == 0 && !Directory.Exists(Path.Combine(Parent, "second")) &&
                (await Projects.ListAsync(cancellationToken)).All(project => project.Id != id),
            $"{Seconds(clock)} {result.Status}");
    }

    /// <summary>
    /// The web server is started again so that it reads the new site. Somebody who looks in between was told
    /// that it had crashed.
    /// </summary>
    private async Task CheckNoFalseAlarmAsync(ServiceSubject nginx, ServiceSubject php, CancellationToken cancellationToken)
    {
        var (looks, away, alarms) = (0, 0, 0);
        using var enough = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var looking = Task.Run(async () =>
        {
            while (!enough.IsCancellationRequested)
            {
                var report = (await _control.StatusAsync([nginx, php], CancellationToken.None))[0];
                looks++;
                away += report.IsRunning ? 0 : 1;
                alarms += report.TerminatedUnexpectedly ? 1 : 0;
                await Task.Delay(5, CancellationToken.None);
            }
        }, CancellationToken.None);

        foreach (var name in new[] { "Third", "Fourth" })
        {
            var (making, id) = await BeginAsync(name, cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(Parent, name.ToLowerInvariant(), "go"), string.Empty, cancellationToken);
            await making;
            await CheckAnswersAsync(name, id, await Projects.StartAsync(id, cancellationToken), cancellationToken);
        }

        await enough.CancelAsync();
        await looking;
        _report.Check("a web server that is started again for a new site is not called crashed", away > 0 && alarms == 0, $"{looks} looks, {away} while it was away, {alarms} alarms");
    }

    /// <summary>What the Projects page asks every five seconds while it is open.</summary>
    private async Task CheckLookAsync(CancellationToken cancellationToken)
    {
        const int Looks = 20;
        var clock = Stopwatch.StartNew();
        var count = 0;

        for (var look = 0; look < Looks; look++)
        {
            var projects = await Projects.ListAsync(cancellationToken);
            count = projects.Count;

            foreach (var project in projects)
            {
                await Projects.StatusAsync(project.Id, cancellationToken);
            }

            await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken);
        }

        var each = clock.Elapsed.TotalMilliseconds / Looks;
        _report.Check("looking at every project costs next to nothing", each < 250, $"{each:F0} ms for {count} projects");
    }

    /// <summary>A site without code needs no PHP, so nobody is told that it is missing.</summary>
    private async Task CheckRequirementAsync(ProjectId withCode, ServiceSubject nginx, ServiceSubject php, CancellationToken cancellationToken)
    {
        foreach (var project in await Projects.ListAsync(cancellationToken))
        {
            await Projects.StopAsync(project.Id, cancellationToken);
        }

        var pages = Path.Combine(Parent, "pages");
        Directory.CreateDirectory(pages);
        await File.WriteAllTextAsync(Path.Combine(pages, "index.html"), "made", cancellationToken);
        var environment = await _services.GetRequiredService<IEnvironmentOperations>().CreateAsync(
            new CreateEnvironmentRequest
            {
                Name = "Pages", Supplies = [new SuppliedPackage { PackageId = nginx.Installation.PackageId, Version = nginx.Installation.Version }],
            },
            cancellationToken);
        var registered = await Projects.RegisterAsync(
            new ProjectRegistrationRequest { Name = "Pages", Location = pages, Type = ProjectType.TryCreate("static", out var type) ? type.Value : default }, cancellationToken);
        await Projects.AssignEnvironmentAsync(registered.Value!.Id, environment.Value!.Id, cancellationToken);

        await CheckAnswersAsync("a site without PHP", registered.Value.Id, await Projects.StartAsync(registered.Value.Id, cancellationToken), cancellationToken);
        var without = await _control.StatusAsync([nginx, php], cancellationToken);
        _report.Check("nobody is told that PHP is missing where no site needs it", without is [{ IsRunning: true, RequirementNotRunning: false }, { IsRunning: false }], $"{without[0].State}, PHP {without[1].State}");

        await Projects.StartAsync(withCode, cancellationToken);
        await _control.StopAsync(php, cancellationToken);
        var with = await _control.StatusAsync([nginx, php], cancellationToken);
        _report.Check("they are where one does", with is [{ IsRunning: true, RequirementNotRunning: true }, { IsRunning: false }], $"{with[0].State}, PHP {with[1].State}");
    }

    /// <summary>Begins one, and comes back while its program is at work.</summary>
    private async Task<(Task<OperationResult<NewProject>> Making, ProjectId Id)> BeginAsync(string name, CancellationToken cancellationToken)
    {
        var making = Creator.CreateAsync(new NewProjectRequest { Name = name, Parent = Parent, Type = SlowKind.Type }, null, cancellationToken);
        var working = await WaitAsync(() => Task.FromResult(Activity.Current is [{ Project: not null, Detail.Length: > 0 }] || making.IsCompleted), seconds: 30);
        Require(working && !making.IsCompleted || _report.Check($"{name} is begun", false, making.IsCompleted ? Describe((await making).Problems) : "nothing happened"));
        return (making, Activity.Current[0].Project!.Value);
    }

    private async Task CheckAnswersAsync(string name, ProjectId id, OperationResult started, CancellationToken cancellationToken)
    {
        var address = (await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken)).GetValueOrDefault(id);
        var body = string.Empty;

        try
        {
            body = address is null ? "no address" : await _http.GetStringAsync(address, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            body = ex.Message;
        }

        _report.Check($"{name} answers", started.IsSuccess && body.StartsWith("made", StringComparison.Ordinal), $"{address} {body} {Describe(started.Problems)}");
    }

    /// <summary>The programs of the PHP that was installed here and that are no server.</summary>
    private (string Name, ProcessPriorityClass Priority)[] Makers()
    {
        var found = new List<(string, ProcessPriorityClass)>();

        foreach (var process in Process.GetProcessesByName("php"))
        {
            using (process)
            {
                try
                {
                    if (process.MainModule?.FileName.StartsWith(_paths.PackagesDirectory, StringComparison.OrdinalIgnoreCase) == true)
                    {
                        found.Add((process.ProcessName, process.PriorityClass));
                    }
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    // Somebody else's, or over.
                }
            }
        }

        return [.. found];
    }

    private sealed class SlowKind : IProjectTypeSource
    {
        public static ProjectType Type { get; } = ProjectType.TryCreate("slow", out var type) ? type.Value : default;

        public Task<OperationResult<IReadOnlyList<ProjectTypeMarks>>> ReadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<IReadOnlyList<ProjectTypeMarks>>.Success(
            [
                new ProjectTypeMarks
                {
                    Type = Type,
                    Name = "Slow",
                    Needs = [[Id("php")], [Id("nginx")]],
                    Create = new ProjectRecipe { Fetch = [new ProjectWork { Run = "php", Arguments = ["-r", Script] }] },
                },
            ]));
    }
}
