using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.ServiceManager;

namespace DevServer.Core.Capabilities;

/// <inheritdoc />
public sealed class SiteCheck : ISiteCheck
{
    /// <summary>A stack trace has a hundred lines, and what it is about is in the first of them.</summary>
    private const int MostLines = 400;

    /// <summary>What a program said before it ended.</summary>
    private const int LastWords = 60;

    /// <summary>How long a program of the Project's own may take until it listens. After that it is said that it does not yet.</summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(60);

    public TimeSpan Interval { get; init; } = TimeSpan.FromMilliseconds(500);

    private readonly IProjectOperations _projects;
    private readonly IProjectSites _sites;
    private readonly IProjectServiceResolver _resolver;
    private readonly IPackageIndexSource _catalog;
    private readonly IProjectLogs _projectLogs;
    private readonly IProjectProcesses _processes;
    private readonly ILogFiles _logs;
    private readonly IPortProbe _probe;
    private readonly IPageVisitor _visitor;
    private readonly IPageProblemSource _problems;
    private readonly SiteRemedies _remedies;

    public SiteCheck(
        IProjectOperations projects,
        IProjectSites sites,
        IProjectServiceResolver resolver,
        IPackageIndexSource catalog,
        IProjectTypeSource types,
        IProjectLogs projectLogs,
        IProjectProcesses processes,
        ILogFiles logs,
        IPortProbe probe,
        IPageVisitor visitor,
        IPageProblemSource problems,
        IProjectPreparation preparation,
        IProjectEnvironmentSetup setup,
        IProjectBuilder builder,
        IProjectFolder folder,
        IInstalledServices installed,
        IServiceOperations services,
        IDatabases databases,
        IPackageModules modules)
    {
        _projects = projects;
        _sites = sites;
        _resolver = resolver;
        _catalog = catalog;
        _projectLogs = projectLogs;
        _processes = processes;
        _logs = logs;
        _probe = probe;
        _visitor = visitor;
        _problems = problems;
        _remedies = new SiteRemedies(projects, types, preparation, setup, builder, folder, installed, services, databases, modules);
    }

    /// <inheritdoc />
    public async Task<SiteFinding?> CheckAsync(ProjectId projectId, CancellationToken cancellationToken = default)
    {
        var addresses = await _sites.AddressesAsync(cancellationToken).ConfigureAwait(false);

        if ((await _projects.GetAsync(projectId, cancellationToken).ConfigureAwait(false)).Value is not { } project ||
            !addresses.TryGetValue(projectId, out var home))
        {
            return null;
        }

        var program = await ProgramAsync(projectId, cancellationToken).ConfigureAwait(false);
        var programLog = program is null ? null : _logs.OfService(ServiceName.ForProject(projectId, program.Id)).Path;

        var port = await _processes.PortAsync(projectId, cancellationToken).ConfigureAwait(false);

        // Not asked before it listens: the web server would answer that nobody is there, while it is still being built.
        if (program is { IsRunning: true } && port is { } own && !await ListensAsync(projectId, own, cancellationToken).ConfigureAwait(false))
        {
            program = await ProgramAsync(projectId, cancellationToken).ConfigureAwait(false);

            if (program is { IsRunning: true })
            {
                return new SiteFinding { State = SiteState.NotYet, Log = programLog };
            }
        }

        var kinds = ((await _catalog.ReadAsync(cancellationToken).ConfigureAwait(false)).Value ?? []).ToDictionary(package => package.PackageId, package => package.Type);
        var servers = (await _resolver.ResolveAsync(projectId, cancellationToken).ConfigureAwait(false)).Value ?? [];

        var answer = await _visitor.VisitAsync(
            new PageRequest
            {
                Address = new Uri(home, "/"),

                // A database has its own things to say meanwhile, which are not about this page.
                Servers = [.. servers.Where(server => kinds.GetValueOrDefault(server.Installation.PackageId) != PackageType.DatabaseServer)],
                OwnLogs = async token =>
                [
                    .. (await _projectLogs.OfAsync(project, token).ConfigureAwait(false)).Where(log => log.IsThere).Select(log => log.Path),
                    .. programLog is null ? Array.Empty<string>() : [programLog],
                ],
                MostLines = MostLines,
            },
            cancellationToken).ConfigureAwait(false);

        var written = answer.NewIn;

        // It ended before the page was asked for, and why is in what it said then.
        if (program is { IsRunning: false, Command.Length: > 0 } && programLog is not null &&
            await _logs.ReadAsync(programLog, 0, cancellationToken).ConfigureAwait(false) is { } tail)
        {
            written = [new PageLog(programLog, [.. tail.Lines.Where(line => line.Length > 0).TakeLast(LastWords)]), .. written.Where(log => log.Path != programLog)];
        }

        var known = (await _problems.ReadAsync(cancellationToken).ConfigureAwait(false)).Value ?? new PageProblems { Causes = [] };
        var others = (await _projects.ListAsync(cancellationToken).ConfigureAwait(false)).Where(other => other.Id != projectId).ToList();
        var reading = new PageReading(
            known,
            answer,
            written,
            project.Location,
            [home.Host],
            [.. others.Select(other => other.Location), .. others.Select(other => addresses.GetValueOrDefault(other.Id)?.Host).OfType<string>()]);

        return await SayAsync(project, answer, reading, known.Causes, new SiteFacts(servers, kinds, program, programLog, port is not null), cancellationToken).ConfigureAwait(false);
    }

    private async Task<SiteFinding> SayAsync(
        Project project, PageAnswer answer, PageReading reading, IReadOnlyList<PageCause> causes, SiteFacts facts, CancellationToken cancellationToken)
    {
        var plain = new SiteFinding
        {
            State = answer.Status is null ? SiteState.Silent : reading.IsFailure ? SiteState.Fails : answer.Status >= 400 ? SiteState.Declines : SiteState.Answers,
            Status = answer.Status,
            Milliseconds = answer.Milliseconds,
            TookTooLong = answer.TookTooLong,
            LeadsTo = answer.RedirectsTo,
        };

        // The logs before the page: one that shows an error shows a lot of code and settings with it.
        foreach (var (cause, inPage) in causes.Select(cause => (cause, false)).Concat(causes.Select(cause => (cause, true))))
        {
            if (reading.Fits(cause, inPage, out var name, out var at) &&
                await _remedies.ForAsync(project, cause, name, facts, cancellationToken).ConfigureAwait(false) is { } found)
            {
                var place = reading.PlaceOf(at);
                var isProgram = cause.Remedy == PageRemedy.ShowProgramLog;

                return plain with
                {
                    Cause = cause.Id,
                    Name = found.Name,
                    In = found.In,
                    Remedy = found.Remedy,
                    File = place?.File,
                    Line = place?.Line,
                    Message = isProgram ? reading.Message().Message : null,
                    Log = isProgram ? facts.ProgramLog : reading.LogOf(at),
                };
            }
        }

        if (!reading.IsFailure)
        {
            return plain;
        }

        var (message, line) = reading.Message();
        var where = reading.PlaceOf(line);

        return plain with { Message = message, File = where?.File, Line = where?.Line, Log = reading.LogOf(line) };
    }

    private async Task<ProjectProcess?> ProgramAsync(ProjectId projectId, CancellationToken cancellationToken) =>
        (await _processes.ListAsync(projectId, cancellationToken).ConfigureAwait(false)).FirstOrDefault(process => process is { IsApp: true, IsOn: true });

    /// <summary>Waits until the Project's own program listens. False when it does not in time, or ends.</summary>
    private async Task<bool> ListensAsync(ProjectId projectId, int port, CancellationToken cancellationToken)
    {
        for (var waited = TimeSpan.Zero; ; waited += Interval)
        {
            if (await _probe.IsInUseAsync(port, cancellationToken).ConfigureAwait(false))
            {
                return true;
            }

            if (waited >= Patience || await ProgramAsync(projectId, cancellationToken).ConfigureAwait(false) is not { IsRunning: true })
            {
                return false;
            }

            await Task.Delay(Interval, cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <param name="Program">The one that DevServer starts to answer for the Project, or null.</param>
/// <param name="AnswersItself">Whether a program of its own answers, whoever starts it.</param>
internal sealed record SiteFacts(
    IReadOnlyList<ServiceSubject> Servers,
    IReadOnlyDictionary<PackageId, PackageType> Kinds,
    ProjectProcess? Program,
    string? ProgramLog,
    bool AnswersItself);
