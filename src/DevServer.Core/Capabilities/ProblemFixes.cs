using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <summary>Finds and does the one thing that fixes a problem (CR-68).</summary>
public sealed class ProblemFixes : IProblemFixes
{
    private const string PortValue = "port";

    private const string Component = "ProblemFixes";

    private readonly IPackageIndexSource _catalog;
    private readonly IInstalledServices _installed;
    private readonly IServiceEndpointSource _endpoints;
    private readonly IDeclaredDependencySource _dependencies;
    private readonly IServiceOperations _services;
    private readonly IPackageOperations _packages;
    private readonly IPackageOperationPlanner _planner;
    private readonly IPackageInstaller _installer;
    private readonly IProjectEnvironmentSetup _setup;
    private readonly IProjectSettings _settings;
    private readonly IFreePorts _ports;
    private readonly IPackageModules? _modules;
    private readonly IDatabaseRescue? _rescue;

    public ProblemFixes(
        IPackageIndexSource catalog,
        IInstalledServices installed,
        IServiceEndpointSource endpoints,
        IDeclaredDependencySource dependencies,
        IServiceOperations services,
        IPackageOperations packages,
        IPackageOperationPlanner planner,
        IPackageInstaller installer,
        IProjectEnvironmentSetup setup,
        IProjectSettings settings,
        IFreePorts ports,
        IPackageModules? modules = null,
        IDatabaseRescue? rescue = null)
    {
        _rescue = rescue;
        _modules = modules;
        _catalog = catalog;
        _installed = installed;
        _endpoints = endpoints;
        _dependencies = dependencies;
        _services = services;
        _packages = packages;
        _planner = planner;
        _installer = installer;
        _setup = setup;
        _settings = settings;
        _ports = ports;
    }

    /// <inheritdoc />
    public async Task<ProblemFix?> FindAsync(
        IReadOnlyList<Problem> problems,
        ProblemContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(problems);
        ArgumentNullException.ThrowIfNull(context);

        IReadOnlyList<InstalledService>? installed = null;

        foreach (var problem in problems)
        {
            if (problem.Code is ProblemCodes.EnvironmentPackageNotInstalled or ProblemCodes.ProjectEnvironmentUnassigned or ProblemCodes.SiteRuntimeUnknown)
            {
                if (context.Project is { } project)
                {
                    return new ProblemFix.ChooseEnvironment(project);
                }

                continue;
            }

            if (!IsAboutAService(problem.Code))
            {
                continue;
            }

            installed ??= await _installed.ListAsync(cancellationToken).ConfigureAwait(false);

            // The problem names the service it is about. Where it does not, it is the one that was asked for.
            var about = await PickAsync(
                    [.. installed.Where(entry => NameOf(entry.Subject) == problem.Component || IsNamedBy(entry, problem.Component))],
                    problem.Code, cancellationToken).ConfigureAwait(false)
                ?? installed.FirstOrDefault(entry => context.Service is { } asked && IsSame(entry.Subject, asked));

            if (about is not null && await FixAsync(problem.Code, about, installed, cancellationToken).ConfigureAwait(false) is { } fix)
            {
                return fix;
            }
        }

        return null;
    }

    /// <inheritdoc />
    public async Task<ProblemFix?> InstallingAsync(
        IReadOnlyList<IReadOnlyList<string>> missing,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(missing);

        var listed = await _catalog.ReadAsync(cancellationToken).ConfigureAwait(false);
        var chosen = new List<PackageSummary>();

        foreach (var group in missing)
        {
            // The first is the one a kind of Project names first, which is the one it is best with.
            if (listed.Value?.FirstOrDefault(package => group.Count > 0 && package.Name == group[0]) is not { } package)
            {
                return null;
            }

            chosen.Add(package);
        }

        return chosen.Count == 0
            ? null
            : new ProblemFix.Install([.. chosen.Select(package => new WantedPackage(package.PackageId))], [.. chosen.Select(package => package.Name)]);
    }

    /// <inheritdoc />
    public async Task<OperationResult> ApplyAsync(
        ProblemFix fix,
        IProgress<InstallProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fix);

        switch (fix)
        {
            case ProblemFix.ChangePort port:
                return await ChangePortAsync(port, cancellationToken).ConfigureAwait(false);

            case ProblemFix.StopOther other:
                var stopped = await _services.StopAsync(other.Other, cancellationToken).ConfigureAwait(false);
                return ServiceOutcome.Stopped(stopped, ProblemCodes.ServiceStopFailed, Component);

            case ProblemFix.StartOther other:
                return await StartAsync(other.Other, cancellationToken).ConfigureAwait(false);

            case ProblemFix.Repair repair:
                var ran = (await _services.StatusAsync(repair.Service, cancellationToken).ConfigureAwait(false)).IsRunning;
                var repaired = await WriteAsync(repair.Service, repair.Service.ConfigurationValues, repair.SettingsOnly, cancellationToken).ConfigureAwait(false);

                // It read its settings when it started.
                return repaired.IsSuccess && ran
                    ? ServiceOutcome.Started(
                        await _services.RestartAsync(
                            new ServiceStartRequest { Subject = repair.Service, RequestedBy = ServiceRequester.Person }, CancellationToken.None).ConfigureAwait(false),
                        ProblemCodes.ServiceStartFailed, Component)
                    : repaired;

            case ProblemFix.Rescue rescue when _rescue is not null:
                var rescued = await _rescue.RescueAsync(rescue.Service, cancellationToken: cancellationToken).ConfigureAwait(false);
                return rescued.IsSuccess ? OperationResult.Success() : rescued.IsCancelled ? OperationResult.Cancelled() : OperationResult.Failure([.. rescued.Problems]);

            case ProblemFix.TurnOnModule module:
                return await TurnOnAsync(module, cancellationToken).ConfigureAwait(false);

            case ProblemFix.ChooseEnvironment choose:
                var chosen = await _setup.ChooseAgainAsync(choose.Project, cancellationToken).ConfigureAwait(false);
                return chosen.IsSuccess && chosen.Value?.Missing.Count is null or 0
                    ? OperationResult.Success()
                    : OperationResult.Failure([.. chosen.Problems, .. chosen.IsSuccess ? [Problem.Error(ProblemCodes.EnvironmentPackageNotInstalled)] : Array.Empty<Problem>()]);

            case ProblemFix.Install install:
                var installed = await _installer
                    .InstallAsync(install.Packages, progress, cancellationToken)
                    .ConfigureAwait(false);
                return installed.IsSuccess ? OperationResult.Success()
                    : installed.IsCancelled ? OperationResult.Cancelled()
                    : OperationResult.Failure([.. installed.Problems]);

            default:
                throw new ArgumentOutOfRangeException(nameof(fix));
        }
    }

    /// <summary>
    /// Of several versions of what the problem names: a running one lacks what it needs, and any other
    /// problem is one of a service that does not run.
    /// </summary>
    private async Task<InstalledService?> PickAsync(IReadOnlyList<InstalledService> named, string code, CancellationToken cancellationToken)
    {
        if (named.Count < 2)
        {
            return named.FirstOrDefault();
        }

        var running = code is ProblemCodes.ServiceRequirementNotRunning or ProblemCodes.DiagnosticServiceRequirementNotRunning;

        foreach (var entry in named)
        {
            if ((await _services.StatusAsync(entry.Subject, cancellationToken).ConfigureAwait(false)).IsRunning == running)
            {
                return entry;
            }
        }

        return named[0];
    }

    private static bool IsAboutAService(string code) => code
        is ProblemCodes.ServicePortInUse or ProblemCodes.DiagnosticPortInUse
        or ProblemCodes.ServiceRequirementNotRunning or ProblemCodes.DiagnosticServiceRequirementNotRunning
        or ProblemCodes.SitesNotIncluded
        or ProblemCodes.ServiceNotReady or ProblemCodes.ServiceStartFailed or ProblemCodes.ServiceNotRegistered
        or ProblemCodes.ServiceTerminatedUnexpectedly or ProblemCodes.DiagnosticServiceTerminatedUnexpectedly
        or ProblemCodes.DatabaseProgramMissing or ProblemCodes.DiagnosticInstallationFilesMissing;

    private async Task<ProblemFix?> FixAsync(
        string code,
        InstalledService about,
        IReadOnlyList<InstalledService> installed,
        CancellationToken cancellationToken)
    {
        switch (code)
        {
            case ProblemCodes.ServicePortInUse or ProblemCodes.DiagnosticPortInUse:
                return await FixPortAsync(about, installed, cancellationToken).ConfigureAwait(false);

            case ProblemCodes.ServiceRequirementNotRunning or ProblemCodes.DiagnosticServiceRequirementNotRunning:
                return RequirementOf(about, installed) is { } needed
                    ? new ProblemFix.StartOther(needed.Subject, needed.Title)
                    : null;

            case ProblemCodes.SitesNotIncluded:
                return new ProblemFix.Repair(about.Subject, about.Title, SettingsOnly: true);

            case ProblemCodes.DiagnosticServiceTerminatedUnexpectedly:
                return new ProblemFix.StartOther(about.Subject, about.Title);

            // A repair replaces the program and leaves the data alone, so it changes nothing about files that are damaged.
            case ProblemCodes.ServiceStartFailed or ProblemCodes.ServiceNotReady or ProblemCodes.ServiceTerminatedUnexpectedly
                when _rescue is not null && await _rescue.IsDamagedAsync(about.Subject, cancellationToken).ConfigureAwait(false):
                return new ProblemFix.Rescue(about.Subject, about.Title);

            default:
                return new ProblemFix.Repair(about.Subject, about.Title, SettingsOnly: false);
        }
    }

    private async Task<ProblemFix?> FixPortAsync(InstalledService about, IReadOnlyList<InstalledService> installed, CancellationToken cancellationToken)
    {
        if (PortOf(about) is not { } port)
        {
            return null;
        }

        // Two versions of one database share its data, so another port would not let both run.
        foreach (var other in installed.Where(entry =>
            entry.Subject.Installation.PackageId == about.Subject.Installation.PackageId && !ReferenceEquals(entry, about) &&
            entry.Subject.Installation.DataDirectory is { } data && data == about.Subject.Installation.DataDirectory))
        {
            if (PortOf(other) == port && (await _services.StatusAsync(other.Subject, cancellationToken).ConfigureAwait(false)).IsRunning)
            {
                return new ProblemFix.StopOther(other.Subject, other.Title);
            }
        }

        // Its own other ports count as free for it, and are not: a file store listens twice.
        var own = _ports.PortsOf(about.Subject)
            .Where(entry => entry.Key != PortValue)
            .Select(entry => entry.Value)
            .ToHashSet();
        var free = port;

        do
        {
            free = await _ports.NextAsync(FreePorts.After(free), about.Subject.Installation, cancellationToken).ConfigureAwait(false);
        }
        while (own.Contains(free));

        return new ProblemFix.ChangePort(about.Subject, about.Title, port, free);
    }

    /// <summary>The installation it hands work to: the one whose address it holds, or any that would do.</summary>
    private InstalledService? RequirementOf(InstalledService about, IReadOnlyList<InstalledService> installed)
    {
        var requires = _dependencies.Own(about.Subject.Installation.PackageId).Value?.Requires ?? [];
        var able = installed
            .Where(entry => requires.Any(requirement =>
                requirement.PackageId == entry.Subject.Installation.PackageId &&
                PackageVersion.Satisfies(entry.Subject.Installation.Version, requirement.Minimum, requirement.Maximum)))
            .Where(entry => PortOf(entry) is not null)
            .ToList();

        return able.FirstOrDefault(entry => about.Subject.ConfigurationValues.Values.Contains(AddressOf(PortOf(entry)!.Value)))
            ?? able.FirstOrDefault();
    }

    private async Task<OperationResult> ChangePortAsync(ProblemFix.ChangePort fix, CancellationToken cancellationToken)
    {
        var values = new Dictionary<string, string>(fix.Service.ConfigurationValues, StringComparer.Ordinal)
        {
            [PortValue] = fix.To.ToString(CultureInfo.InvariantCulture),
        };

        var changed = await WriteAsync(fix.Service, values, settingsOnly: true, cancellationToken).ConfigureAwait(false);

        if (!changed.IsSuccess)
        {
            return changed;
        }

        // The port has moved. Stopped here, half of what used it would still be told the old one.
        cancellationToken = CancellationToken.None;

        // Everything that was told the old address, or the site behind it would answer "bad gateway".
        var problems = new List<Problem>();

        foreach (var other in await _installed.ListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!other.Subject.ConfigurationValues.Values.Contains(AddressOf(fix.From)))
            {
                continue;
            }

            var running = (await _services.StatusAsync(other.Subject, cancellationToken).ConfigureAwait(false)).IsRunning;
            var told = other.Subject.ConfigurationValues.ToDictionary(
                value => value.Key, value => value.Value == AddressOf(fix.From) ? AddressOf(fix.To) : value.Value, StringComparer.Ordinal);
            var written = await WriteAsync(other.Subject, told, settingsOnly: true, cancellationToken).ConfigureAwait(false);
            problems.AddRange(written.Problems);

            if (written.IsSuccess && running)
            {
                var again = await _services
                    .RestartAsync(
                        new ServiceStartRequest { Subject = other.Subject with { ConfigurationValues = told }, RequestedBy = ServiceRequester.Person },
                        cancellationToken)
                    .ConfigureAwait(false);
                problems.AddRange(again.Problems.Where(problem => problem.Severity >= ProblemSeverity.Error));
            }
        }

        var projects = await _settings.MovePortAsync(fix.Service.Installation.PackageId, fix.From, fix.To, cancellationToken).ConfigureAwait(false);
        problems.AddRange(projects.Problems);

        return problems.Count == 0 ? OperationResult.Success() : OperationResult.SuccessWithProblems([.. problems]);
    }

    /// <summary>What is on is read again: the button may have been there for a while.</summary>
    private async Task<OperationResult> TurnOnAsync(ProblemFix.TurnOnModule fix, CancellationToken cancellationToken)
    {
        var record = fix.Service.Installation;
        var now = (await _installed.OfAsync(record.PackageId, cancellationToken).ConfigureAwait(false))
            .FirstOrDefault(entry => IsSame(entry.Subject, fix.Service))?.Subject;

        if (now is null || _modules is null || await _modules.ReadAsync(record, cancellationToken).ConfigureAwait(false) is not { } modules)
        {
            return OperationResult.Failure(Problem.Error(ProblemCodes.RequestedVersionNotInstalled, record.PackageId.Value, record.Version));
        }

        var on = ModuleList.Parse(now.ConfigurationValues.GetValueOrDefault(modules.Value));

        if (on.Contains(fix.Module, StringComparer.OrdinalIgnoreCase))
        {
            return OperationResult.Success();
        }

        var values = new Dictionary<string, string>(now.ConfigurationValues, StringComparer.Ordinal)
        {
            [modules.Value] = ModuleList.Format(on.Append(fix.Module)),
        };
        var ran = (await _services.StatusAsync(now, cancellationToken).ConfigureAwait(false)).IsRunning;
        var written = await WriteAsync(now, values, settingsOnly: true, cancellationToken, fix.IsFetched ? [fix.Module] : []).ConfigureAwait(false);

        // It read its settings when it started.
        return written.IsSuccess && ran
            ? ServiceOutcome.Started(
                await _services.RestartAsync(
                    new ServiceStartRequest { Subject = now with { ConfigurationValues = values }, RequestedBy = ServiceRequester.Person }, CancellationToken.None).ConfigureAwait(false),
                ProblemCodes.ServiceStartFailed, Component)
            : written;
    }

    /// <summary>The repair the Packages page does when settings are saved, or the whole one.</summary>
    private async Task<OperationResult> WriteAsync(
        ServiceSubject subject,
        IReadOnlyDictionary<string, string> values,
        bool settingsOnly,
        CancellationToken cancellationToken,
        IReadOnlyList<string>? fetched = null)
    {
        var planned = _planner.PlanRepair(new RepairPlanRequest
        {
            InstallationRecord = subject.Installation,
            SuppliedValues = values,
            SettingsOnly = settingsOnly,
            ModulesToFetch = fetched ?? [],
        });

        return planned.Value is { } request
            ? (await _packages.RepairAsync(request, cancellationToken).ConfigureAwait(false)).Result
            : OperationResult.Failure([.. planned.Problems]);
    }

    private async Task<OperationResult> StartAsync(ServiceSubject subject, CancellationToken cancellationToken)
    {
        var report = await _services
            .StartAsync(new ServiceStartRequest { Subject = subject, RequestedBy = ServiceRequester.Person }, cancellationToken)
            .ConfigureAwait(false);

        return ServiceOutcome.Started(report, ProblemCodes.ServiceStartFailed, Component);
    }

    private int? PortOf(InstalledService entry) =>
        _endpoints.Endpoints(entry.Subject.Installation.PackageId, entry.Subject.ConfigurationValues) is [{ } endpoint, ..] ? endpoint.Port : null;

    private static string AddressOf(int port) => string.Create(CultureInfo.InvariantCulture, $"127.0.0.1:{port}");

    private static string NameOf(ServiceSubject subject) =>
        ServiceName.Derive(subject.Installation.PackageId, subject.Installation.Version).Value;

    /// <summary>Diagnostics names the Package, and with a port after it when there is one.</summary>
    private bool IsNamedBy(InstalledService entry, string? component)
    {
        var parts = component?.Split(':') ?? [];

        return parts.Length > 0 && parts[0] == entry.Subject.Installation.PackageId.Value &&
            (parts.Length == 1 || PortOf(entry)?.ToString(CultureInfo.InvariantCulture) == parts[1]);
    }

    private static bool IsSame(ServiceSubject one, ServiceSubject other) =>
        one.Installation.PackageId == other.Installation.PackageId &&
        string.Equals(one.Installation.Version, other.Installation.Version, StringComparison.Ordinal);
}
