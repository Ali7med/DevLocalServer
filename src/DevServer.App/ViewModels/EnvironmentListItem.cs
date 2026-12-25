using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ServiceManager;

namespace DevServer.App.ViewModels;

/// <summary>One defined Environment, as a row on the Environments screen.</summary>
/// <remarks>
/// A presentation type rather than <see cref="DevelopmentEnvironment"/> bound directly
/// (`14` §7.2 rule 6): every word here is already resolved, and a report is applied onto the row
/// rather than replacing it, so a refresh does not move the selection out from under the user.
/// </remarks>
public sealed partial class EnvironmentListItem : ObservableObject
{
    public EnvironmentListItem(DevelopmentEnvironment environment, IReadOnlyDictionary<PackageId, string> names)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(names);

        Id = environment.Id;
        Name = NewName = environment.Name;
        Definition = environment;
        CreatedAt = environment.CreatedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
        Packages =
        [
            .. environment.Supplies.Select(supply => new EnvironmentPackageItem(
                supply.PackageId,
                supply.Version,
                $"{names.GetValueOrDefault(supply.PackageId, supply.PackageId.Value)} {supply.Version}")),
        ];
        SuppliesSummary = string.Join(", ", Packages.Select(package => package.Display));
    }

    /// <summary>What it is made of, to be kept when only its name changes.</summary>
    internal DevelopmentEnvironment Definition { get; }

    public EnvironmentId Id { get; }

    public string Name { get; }

    public string CreatedAt { get; }

    /// <summary>What it supplies, one line per Package, each with what its service is doing.</summary>
    public IReadOnlyList<EnvironmentPackageItem> Packages { get; }

    /// <summary>The same list on one line. Machine-readable, left unmirrored.</summary>
    public string SuppliesSummary { get; }

    /// <summary>What it is doing, or what is being done to it right now.</summary>
    [ObservableProperty]
    private string status = string.Empty;

    [ObservableProperty]
    private ServiceIndicator indicator;

    /// <summary>Why the last thing asked of it was not done.</summary>
    [ObservableProperty]
    private string failure = string.Empty;

    /// <summary>What can be done about <see cref="Failure"/>, or null.</summary>
    [ObservableProperty]
    private FixItem? fix;

    /// <summary>The Projects that run on it, which stop with it.</summary>
    [ObservableProperty]
    private string usedBy = string.Empty;

    [ObservableProperty]
    private bool isReady;

    [ObservableProperty]
    private bool isIncomplete;

    /// <summary>Every supplied service was observed running (T-309).</summary>
    [ObservableProperty]
    private bool isRunning;

    /// <summary>
    /// Some of it is running. Stop is offered then, and Start as well until all of it is.
    /// </summary>
    [ObservableProperty]
    private bool hasRunning;

    /// <summary>Supplied services were observed, and not every one of them was running.</summary>
    /// <remarks>
    /// Not <c>!IsRunning</c>. An Environment that is Ready and one that is Stopped differ by
    /// whether anything was observed at all, and only the second is a statement about services
    /// — which is the distinction <c>EnvironmentStatusRequest.ServiceStates</c> is written to
    /// preserve, and it would be lost again by a screen that negated a flag.
    /// </remarks>
    [ObservableProperty]
    private bool isStopped;

    [ObservableProperty]
    private IReadOnlyList<string> unmet = [];

    /// <summary>Applies what was found out. Never replaces the row.</summary>
    public void Apply(EnvironmentReport report, IReadOnlyList<ServiceState> states)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(states);

        var running = states.Count(state => state.IsRunning);

        IsReady = report.Status is EnvironmentStatus.Ready or EnvironmentStatus.Running;
        IsIncomplete = report.Status == EnvironmentStatus.Incomplete;
        IsRunning = report.Status == EnvironmentStatus.Running;
        IsStopped = report.Status == EnvironmentStatus.Stopped;
        HasRunning = IsRunning || running > 0;
        Unmet = [.. report.Unmet.Select(UnmetText.Describe)];

        // Exactly what it was made of. Another version would be another environment.
        var missing = Packages.Where(package => report.Unmet.Any(unmet => unmet.Requirement.PackageId == package.PackageId)).ToList();
        Fix = IsIncomplete && missing.Count > 0
            ? Fixes.Describe(new ProblemFix.Install(
                [.. missing.Select(package => new WantedPackage(package.PackageId, package.Version))],
                [.. missing.Select(package => package.Display)]))
            : null;

        (Status, Indicator) = report.Status switch
        {
            EnvironmentStatus.Running => (ServiceText.State(ServiceRunState.Running), ServiceIndicator.Running),
            EnvironmentStatus.Stopped when running > 0 => (
                Strings.Format(nameof(Strings.Services_Summary), running, states.Count), ServiceIndicator.Impaired),
            EnvironmentStatus.Stopped => (ServiceText.State(ServiceRunState.Stopped), ServiceIndicator.Stopped),
            EnvironmentStatus.Incomplete => (EnvironmentText.Status(report.Status), ServiceIndicator.NotRegistered),
            EnvironmentStatus.Invalid => (EnvironmentText.Status(report.Status), ServiceIndicator.Terminated),
            _ => (EnvironmentText.Status(report.Status), ServiceIndicator.Unestablished),
        };

        foreach (var package in Packages)
        {
            package.Apply(states.FirstOrDefault(state => state.PackageId == package.PackageId));
        }
    }

    /// <summary>The name the user is giving it. Theirs once it is kept, and then nothing deletes it by itself.</summary>
    [ObservableProperty]
    private string newName = string.Empty;

    /// <summary>Whether no Project uses it, so that it can be deleted.</summary>
    [ObservableProperty]
    private bool isUnused;

    public void ApplyUsers(IReadOnlyList<string> projects)
    {
        IsUnused = projects.Count == 0;
        UsedBy = projects.Count == 0
            ? Strings.Environments_Unused
            : Strings.Format(nameof(Strings.Environments_UsedBy), string.Join(", ", projects));
    }

    /// <summary>
    /// Says on the row what is being done until the result is disposed. The state it ends in is read
    /// again and never assumed.
    /// </summary>
    internal IDisposable Showing(string activity)
    {
        var before = (Status, Indicator);
        (Status, Indicator) = (activity, ServiceIndicator.Settling);
        return new Activity(() => (Status, Indicator) = before);
    }

    /// <summary>What a screen reader says of the row.</summary>
    public override string ToString() => Name;

    private sealed class Activity(Action end) : IDisposable
    {
        public void Dispose() => end();
    }
}

/// <summary>One Package an Environment supplies, and what its service is doing.</summary>
public sealed partial class EnvironmentPackageItem(PackageId packageId, string version, string display) : ObservableObject
{
    public PackageId PackageId { get; } = packageId;

    public string Version { get; } = version;

    public string Display { get; } = display;

    /// <summary>Empty for a Package without a service, such as a command line tool.</summary>
    [ObservableProperty]
    private string state = string.Empty;

    [ObservableProperty]
    private ServiceIndicator indicator;

    [ObservableProperty]
    private bool hasService;

    internal void Apply(ServiceState? observed)
    {
        HasService = observed is not null;
        State = observed is null ? string.Empty
            : ServiceText.State(observed.IsRunning ? ServiceRunState.Running : ServiceRunState.Stopped);
        Indicator = observed is null ? ServiceIndicator.Unestablished
            : observed.IsRunning ? ServiceIndicator.Running
            : ServiceIndicator.Stopped;
    }
}
