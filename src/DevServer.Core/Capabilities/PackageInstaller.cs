using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.RepositoryManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <summary>Installs Packages with suggested settings, what they need first.</summary>
public sealed class PackageInstaller : IPackageInstaller
{
    /// <summary>The folder a web server gives out when no Project answers.</summary>
    private const string RootFolder = "www";

    private readonly IPackageOperations _packages;
    private readonly IPackageOperationPlanner _planner;
    private readonly IRepositoryOperations _repositories;
    private readonly IVersionManager _versions;
    private readonly IPackageIndexSource _catalog;
    private readonly IDeclaredRuntimeAddressSource _runtimeAddresses;
    private readonly IRuntimeAddresses _runtimes;
    private readonly IFreePorts _ports;
    private readonly IProjectBuilder _folders;
    private readonly IAppPaths _paths;
    private readonly IApprovalService _approval;

    public PackageInstaller(
        IPackageOperations packages,
        IPackageOperationPlanner planner,
        IRepositoryOperations repositories,
        IVersionManager versions,
        IPackageIndexSource catalog,
        IDeclaredRuntimeAddressSource runtimeAddresses,
        IRuntimeAddresses runtimes,
        IFreePorts ports,
        IProjectBuilder folders,
        IAppPaths paths,
        IApprovalService approval)
    {
        _packages = packages;
        _planner = planner;
        _repositories = repositories;
        _versions = versions;
        _catalog = catalog;
        _runtimeAddresses = runtimeAddresses;
        _runtimes = runtimes;
        _ports = ports;
        _folders = folders;
        _paths = paths;
        _approval = approval;
    }

    /// <inheritdoc />
    public async Task<OperationResult<IReadOnlyList<InstallationRecord>>> InstallAsync(
        IReadOnlyList<WantedPackage> wanted,
        IProgress<InstallProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wanted);

        // Known before anything is changed: one that cannot be had is no reason to install the others first.
        var preview = await PreviewAsync(wanted, cancellationToken).ConfigureAwait(false);

        if (preview.Value is not { } items)
        {
            return preview.IsCancelled
                ? OperationResult<IReadOnlyList<InstallationRecord>>.Cancelled()
                : OperationResult<IReadOnlyList<InstallationRecord>>.Failure([.. preview.Problems]);
        }

        if (items.Count == 0)
        {
            return OperationResult<IReadOnlyList<InstallationRecord>>.Success([]);
        }

        // One question for the whole list. Whoever asked for these and has asked the user already is not asked again.
        using var approved = await _approval
            .RequestTogetherAsync(new ApprovalBundle { PurposeCode = "Install", Items = items }, cancellationToken)
            .ConfigureAwait(false);

        if (approved is null)
        {
            return OperationResult<IReadOnlyList<InstallationRecord>>.Cancelled();
        }

        var done = new List<InstallationRecord>();

        foreach (var package in wanted)
        {
            var result = await InstallOneAsync(package, null, null, done, [], progress, cancellationToken).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                return result.IsCancelled
                    ? OperationResult<IReadOnlyList<InstallationRecord>>.Cancelled()
                    : OperationResult<IReadOnlyList<InstallationRecord>>.Failure([.. result.Problems]);
            }
        }

        return OperationResult<IReadOnlyList<InstallationRecord>>.Success(done);
    }

    /// <inheritdoc />
    public async Task<OperationResult<IReadOnlyList<ApprovalItem>>> PreviewAsync(
        IReadOnlyList<WantedPackage> wanted, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wanted);

        var items = new List<ApprovalItem>();
        var seen = new HashSet<PackageId>();

        foreach (var package in wanted)
        {
            var result = await PreviewOneAsync(package, null, null, items, seen, cancellationToken).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                return result.IsCancelled
                    ? OperationResult<IReadOnlyList<ApprovalItem>>.Cancelled()
                    : OperationResult<IReadOnlyList<ApprovalItem>>.Failure([.. result.Problems]);
            }
        }

        return OperationResult<IReadOnlyList<ApprovalItem>>.Success(items);
    }

    /// <summary>Goes the way of <see cref="InstallOneAsync"/>, and installs nothing.</summary>
    /// <param name="seen">What is on the list already, or on its way there.</param>
    private async Task<OperationResult> PreviewOneAsync(
        WantedPackage wanted,
        string? minimum,
        string? maximum,
        List<ApprovalItem> items,
        HashSet<PackageId> seen,
        CancellationToken cancellationToken)
    {
        var installed = await _versions.InstalledAsync(wanted.PackageId, cancellationToken).ConfigureAwait(false);

        if (installed.Any(record => IsWanted(wanted, record.Version, minimum, maximum) || IsNearlyWanted(wanted, record.Version)) ||
            !seen.Add(wanted.PackageId))
        {
            return OperationResult.Success();
        }

        var needs = await _packages.VerifyOwnDependenciesAsync(wanted.PackageId, cancellationToken).ConfigureAwait(false);

        if (needs.Value is not { } report)
        {
            return OperationResult.Failure([.. needs.Problems]);
        }

        foreach (var unmet in report.Unmet)
        {
            var before = await PreviewOneAsync(
                new WantedPackage(unmet.Requirement.PackageId), unmet.Requirement.Minimum, unmet.Requirement.Maximum,
                items, seen, cancellationToken).ConfigureAwait(false);

            if (!before.IsSuccess)
            {
                return before;
            }
        }

        var planned = await PlanAsync(wanted, minimum, maximum, coming: seen, cancellationToken).ConfigureAwait(false);

        if (planned.Value is not { } plan)
        {
            return planned.IsCancelled ? OperationResult.Cancelled() : OperationResult.Failure([.. planned.Problems]);
        }

        items.Add(new ApprovalItem(plan.Name, _packages.DescribeInstall(plan.Request), plan.Version.InLocalCache ? 0 : plan.Version.SizeInBytes));

        return OperationResult.Success();
    }

    /// <summary>Which version it would be, and with what settings.</summary>
    /// <param name="coming">What will be there by then, for a preview, which makes nothing. Null for the installation itself.</param>
    private async Task<OperationResult<Planned>> PlanAsync(
        WantedPackage wanted, string? minimum, string? maximum, IReadOnlyCollection<PackageId>? coming, CancellationToken cancellationToken)
    {
        // Listed newest first.
        var listing = await _repositories.VersionsAsync(wanted.PackageId, cancellationToken).ConfigureAwait(false);
        var offered = listing.Versions
            .Where(entry => entry.Availability is VersionAvailability.Obtainable or VersionAvailability.Cached)
            .ToList();
        var version = offered.FirstOrDefault(entry => IsWanted(wanted, entry.Version, minimum, maximum))
            ?? offered.FirstOrDefault(entry => IsNearlyWanted(wanted, entry.Version));

        if (version is null)
        {
            return OperationResult<Planned>.Failure(listing.Problems.Count > 0 && listing.Versions.Count == 0
                ? [.. listing.Problems]
                : [Problem.Error(ProblemCodes.VersionNotObtainable, wanted.PackageId.Value, wanted.Version)]);
        }

        var catalog = await _catalog.ReadAsync(cancellationToken).ConfigureAwait(false);
        var name = $"{catalog.Value?.FirstOrDefault(entry => entry.PackageId == wanted.PackageId)?.Name ?? wanted.PackageId.Value} {version.Version}";
        var values = await SuggestAsync(wanted.PackageId, version.Version, coming, cancellationToken).ConfigureAwait(false);

        if (values.Value is not { } suggested)
        {
            return OperationResult<Planned>.Failure([.. values.Problems]);
        }

        var planned = _planner.PlanInstall(new InstallPlanRequest
        {
            PackageId = wanted.PackageId,
            Version = version.Version,
            PackagesRoot = _paths.PackagesDirectory,
            SharedProgramsRoot = _paths.SharedProgramsDirectory,
            SuppliedValues = suggested.Values,
            DataDirectory = suggested.DataDirectory,
        });

        return planned.Value is { } request
            ? OperationResult<Planned>.Success(new Planned(name, version, request))
            : OperationResult<Planned>.Failure([.. planned.Problems]);
    }

    private sealed record Planned(string Name, AvailableVersion Version, InstallRequest Request);

    private static bool IsWanted(WantedPackage wanted, string candidate, string? minimum, string? maximum) => wanted.Version is { } exact
        ? candidate == exact
        : PackageVersion.Satisfies(candidate, minimum, maximum);

    private static bool IsNearlyWanted(WantedPackage wanted, string candidate) =>
        wanted is { OrSameLine: true, Version: { } exact } && ProjectBlueprints.IsSameLine(candidate, exact);

    /// <param name="going">What is being installed around this one, so that two that need each other end.</param>
    private async Task<OperationResult> InstallOneAsync(
        WantedPackage wanted,
        string? minimum,
        string? maximum,
        List<InstallationRecord> done,
        HashSet<PackageId> going,
        IProgress<InstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        var installed = await _versions.InstalledAsync(wanted.PackageId, cancellationToken).ConfigureAwait(false);

        if (installed.Any(record => IsWanted(wanted, record.Version, minimum, maximum) || IsNearlyWanted(wanted, record.Version)))
        {
            return OperationResult.Success();
        }

        if (!going.Add(wanted.PackageId))
        {
            return OperationResult.Failure(Problem.Error(ProblemCodes.VersionNotObtainable, wanted.PackageId.Value));
        }

        var needs = await _packages.VerifyOwnDependenciesAsync(wanted.PackageId, cancellationToken).ConfigureAwait(false);

        if (needs.Value is not { } report)
        {
            return OperationResult.Failure([.. needs.Problems]);
        }

        foreach (var unmet in report.Unmet)
        {
            var before = await InstallOneAsync(
                new WantedPackage(unmet.Requirement.PackageId), unmet.Requirement.Minimum, unmet.Requirement.Maximum,
                done, going, progress, cancellationToken).ConfigureAwait(false);

            if (!before.IsSuccess)
            {
                return before;
            }
        }

        var plan = await PlanAsync(wanted, minimum, maximum, coming: null, cancellationToken).ConfigureAwait(false);

        if (plan.Value is not { } planned)
        {
            return plan.IsCancelled ? OperationResult.Cancelled() : OperationResult.Failure([.. plan.Problems]);
        }

        var name = planned.Name;
        progress?.Report(new InstallProgress(name));

        var result = await _packages
            .InstallAsync(planned.Request, progress is null ? null : new Download(name, progress), cancellationToken)
            .ConfigureAwait(false);

        if (result.Record is { } record && result.Result.IsSuccess)
        {
            done.Add(record);
        }

        // Asked for from a page at the same time, and that one was first. It is there, which is what was wanted.
        return result.Result.Problems.Any(problem => problem.Code == ProblemCodes.PackageVersionAlreadyInstalled)
            ? OperationResult.Success()
            : result.Result;
    }

    private async Task<OperationResult<Suggested>> SuggestAsync(
        PackageId package,
        string version,
        IReadOnlyCollection<PackageId>? coming,
        CancellationToken cancellationToken)
    {
        var required = _planner.RequiredValues(package, PackageOperation.Install);

        if (required.Value is not { } declared)
        {
            return OperationResult<Suggested>.Failure([.. required.Problems]);
        }

        var there = (await _versions.AllInstalledAsync(cancellationToken).ConfigureAwait(false))
            .Select(record => record.PackageId)
            .Concat(coming ?? [])
            .Distinct()
            .ToList();

        // The address the declarations suggest, and then the one the installed runtime really has.
        var offered = new Dictionary<string, string>(_runtimeAddresses.Offered(package, there), StringComparer.Ordinal);

        if (offered.Count > 0 && (await _runtimes.ForAsync(package, cancellationToken).ConfigureAwait(false)).FirstOrDefault() is { } runtime)
        {
            foreach (var name in offered.Keys.ToArray())
            {
                offered[name] = runtime.Address;
            }
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        var wanted = declared.Values
            .Where(value => value.Setting.Kind == DeclaredValueKind.Port)
            .Select(value => (value.Name, IsNumber: int.TryParse(value.DefaultValue, NumberStyles.None, CultureInfo.InvariantCulture, out var port), Port: port))
            .Where(value => value.IsNumber)
            .ToArray();
        var chosen = await _ports
            .ChooseAsync([.. wanted.Select(value => new WantedPort(value.Port))], cancellationToken)
            .ConfigureAwait(false);
        var ports = wanted.Zip(chosen).ToDictionary(pair => pair.First.Name, pair => pair.Second, StringComparer.Ordinal);

        foreach (var value in declared.Values)
        {
            var text = offered.GetValueOrDefault(value.Name) ?? value.DefaultValue;

            if (ports.TryGetValue(value.Name, out var free))
            {
                text = free.ToString(CultureInfo.InvariantCulture);
            }
            else if (text is null && value.Setting.Kind == DeclaredValueKind.Folder)
            {
                text = Path.Combine(_paths.DataDirectory, RootFolder);
                var made = coming is not null ? OperationResult.Success() : await _folders.EnsureFolderAsync(text, cancellationToken).ConfigureAwait(false);

                if (!made.IsSuccess)
                {
                    return OperationResult<Suggested>.Failure([.. made.Problems]);
                }
            }

            if (text is not null)
            {
                values[value.Name] = text;
            }
        }

        return OperationResult<Suggested>.Success(new Suggested(
            values,
            declared.RequiresDataDirectory ? _versions.DataRoot(_paths.PackageDataDirectory, package) : null));
    }

    private sealed record Suggested(IReadOnlyDictionary<string, string> Values, string? DataDirectory);

    private sealed class Download(string name, IProgress<InstallProgress> progress) : IProgress<RetrievalProgress>
    {
        public void Report(RetrievalProgress value) => progress.Report(new InstallProgress(name, value));
    }
}
