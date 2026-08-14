using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;

namespace DevServer.App.ViewModels;

/// <summary>One defined Environment, as a row on the Environments screen.</summary>
/// <remarks>
/// A presentation type rather than <see cref="DevelopmentEnvironment"/> bound directly
/// (`14` §7.2 rule 6): every word here is already resolved, and the report's
/// <see cref="EnvironmentStatus"/> is applied onto the row rather than replacing it, so a
/// refresh does not move the selection out from under the user.
/// </remarks>
public sealed partial class EnvironmentListItem : ObservableObject
{
    public EnvironmentListItem(DevelopmentEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);

        Id = environment.Id;
        Name = environment.Name;
        CreatedAt = environment.CreatedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

        SuppliesSummary = environment.Supplies.Count == 0
            ? string.Empty
            : string.Join(", ", environment.Supplies.Select(s => $"{s.PackageId.Value} {s.Version}"));

        Supplies = [.. environment.Supplies.Select(s => $"{s.PackageId.Value} {s.Version}")];
    }

    public EnvironmentId Id { get; }

    public string Name { get; }

    public string CreatedAt { get; }

    /// <summary>What it supplies, one line per Package. Machine-readable, left unmirrored.</summary>
    public IReadOnlyList<string> Supplies { get; }

    /// <summary>The same list, joined — for the row in the list, where one line fits.</summary>
    public string SuppliesSummary { get; }

    [ObservableProperty]
    private string status = string.Empty;

    [ObservableProperty]
    private bool isReady;

    [ObservableProperty]
    private bool isIncomplete;

    [ObservableProperty]
    private bool isInvalid;

    /// <summary>At least one supplied service was observed running (T-309).</summary>
    [ObservableProperty]
    private bool isRunning;

    /// <summary>Every supplied service was observed, and none of them was running.</summary>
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

    /// <summary>Whether validation has been asked for and answered at least once.</summary>
    [ObservableProperty]
    private bool hasBeenValidated;

    /// <summary>Applies a validation or status report. Never replaces the row.</summary>
    public void Apply(EnvironmentReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        Status = EnvironmentText.Status(report.Status);
        IsReady = report.Status is EnvironmentStatus.Ready or EnvironmentStatus.Running;
        IsIncomplete = report.Status == EnvironmentStatus.Incomplete;
        IsInvalid = report.Status == EnvironmentStatus.Invalid;
        IsRunning = report.Status == EnvironmentStatus.Running;
        IsStopped = report.Status == EnvironmentStatus.Stopped;
        Unmet = [.. report.Unmet.Select(UnmetText.Describe)];
        HasBeenValidated = true;
    }
}
