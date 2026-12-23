using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.VersionManager;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>What is not PHP: each project on the Node.js version it asks for (CR-77).</summary>
internal sealed class AppsScenario(RunPaths paths, ProcessGroup processes, Report report)
    : Scenario(paths, processes, report)
{
    private const string Older = "22.23.2";
    private const string Newer = "24.18.1";

    private IProjectEnvironmentSetup Setup => _services.GetRequiredService<IProjectEnvironmentSetup>();

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        await InstallAsync("node", cancellationToken, Older, hasService: false);
        await InstallAsync("node", cancellationToken, Newer, hasService: false);
        _report.Check("both versions are there", (await _services.GetRequiredService<IVersionManager>().InstalledAsync(Id("node"), cancellationToken)).Count == 2);

        var old = await AddAsync("old shop", cancellationToken, (".nvmrc", "v22\n"));
        var current = await AddAsync("متجر جديد", cancellationToken);
        await CheckAsync("the version a project asks for in .nvmrc is used", old, Older, cancellationToken);
        await CheckAsync("the newest where it asks for none", current, Newer, cancellationToken);

        var moved = await Setup.UseRuntimeAsync(current, Id("node"), Older, cancellationToken);
        _report.Check("a project is moved to the other version", moved.IsSuccess, Describe(moved.Problems));
        await CheckAsync("and its terminal follows", current, Older, cancellationToken);
    }

    private async Task<ProjectId> AddAsync(string name, CancellationToken cancellationToken, params (string File, string Text)[] files)
    {
        var folder = Path.Combine(_paths.DataDirectory, "sites", name);
        Directory.CreateDirectory(folder);

        foreach (var (file, text) in files.Append(("package.json", """{ "name": "app", "version": "1.0.0", "private": true }""")))
        {
            await File.WriteAllTextAsync(Path.Combine(folder, file), text, cancellationToken);
        }

        var projects = _services.GetRequiredService<IProjectOperations>();
        var kind = await projects.IdentifyTypeAsync(folder, cancellationToken);
        var project = (await projects.RegisterAsync(new ProjectRegistrationRequest { Name = name, Location = folder, Type = kind.Type!.Value }, cancellationToken)).Value!;
        var given = await Setup.SetUpAsync(project.Id, cancellationToken);
        Require(given.IsSuccess || _report.Check($"{name}: is given what it runs on", false, Describe(given.Problems)));

        return project.Id;
    }

    private async Task CheckAsync(string name, ProjectId project, string version, CancellationToken cancellationToken)
    {
        var node = await TypeAsync(project, "node -v", cancellationToken);
        var npm = await TypeAsync(project, "npm version --json", cancellationToken);
        var shown = await Setup.RuntimesAsync(project, cancellationToken);
        _report.Check(name, node == $"v{version}" && npm.Contains($"\"node\": \"{version}\"", StringComparison.Ordinal) && shown is [{ Version: { } now }] && now == version, $"{node}, npm on it {npm.Contains(version, StringComparison.Ordinal)}, shown {shown.FirstOrDefault()?.Version}");
    }
}
