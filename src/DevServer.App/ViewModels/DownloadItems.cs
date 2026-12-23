using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;

namespace DevServer.App.ViewModels;

/// <summary>What both kinds of row say about a download.</summary>
public abstract class DownloadItem(DownloadSubject subject, string name, DateTimeOffset startedAt) : ObservableObject
{
    public string Name { get; } = name;

    public string Version { get; } = subject.Version ?? string.Empty;

    public string IconKey { get; } = subject.Package?.Value ?? string.Empty;

    public string Started { get; } = $"{DatabaseItem.Day(startedAt)} {DatabaseItem.Time(startedAt)}";

    protected static string FileOf(Uri? address) => address is null ? string.Empty : Path.GetFileName(address.LocalPath);
}

/// <summary>A download that is running.</summary>
public sealed partial class CurrentDownloadItem : DownloadItem
{
    public CurrentDownloadItem(DownloadState state, string name)
        : base(state.Subject, name, state.StartedAt)
    {
        Id = state.Id;
        Show(state);
    }

    public Guid Id { get; }

    [ObservableProperty]
    private string address = string.Empty;

    [ObservableProperty]
    private string host = string.Empty;

    [ObservableProperty]
    private string file = string.Empty;

    /// <summary>How fast it is now, or what else it is doing.</summary>
    [ObservableProperty]
    private string speed = string.Empty;

    [ObservableProperty]
    private string progress = string.Empty;

    [ObservableProperty]
    private double percent;

    [ObservableProperty]
    private bool isIndeterminate;

    [ObservableProperty]
    private string left = string.Empty;

    [ObservableProperty]
    private string average = string.Empty;

    [ObservableProperty]
    private string highest = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<long> rates = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PauseText))]
    private bool isPaused;

    /// <summary>Whether it can be paused, or resumed.</summary>
    [ObservableProperty]
    private bool canPause;

    public string PauseText => IsPaused ? Strings.Downloads_Resume : Strings.Downloads_Pause;

    /// <summary>What a pause means, or what became of one. Empty while there was none.</summary>
    [ObservableProperty]
    private string note = string.Empty;

    internal void Show(DownloadState state)
    {
        Address = state.Address?.AbsoluteUri ?? string.Empty;
        Host = state.Address?.Host ?? string.Empty;
        File = FileOf(state.Address);
        Rates = state.Rates;
        Average = RateChart.PerSecond(state.AverageRate);
        Highest = RateChart.PerSecond(state.HighestRate);

        var total = state.TotalBytes is > 0 and var known ? known : (long?)null;
        IsIndeterminate = total is null;
        Percent = total is { } whole ? Math.Clamp(state.BytesReceived * 100d / whole, 0, 100) : 0;
        Progress = total is { } size
            ? Strings.Format(nameof(Strings.Downloads_Progress), SizeText.Of(state.BytesReceived), SizeText.Of(size), (int)Percent)
            : SizeText.Of(state.BytesReceived);

        IsPaused = state.IsPaused;
        CanPause = state.CanPause || state.IsPaused;
        Note = state.IsUnreachable ? Strings.Downloads_Unreachable
            : state.IsPaused ? Strings.Downloads_Paused_Note
            : state.BeganAgain ? Strings.Downloads_BeganAgain
            : string.Empty;

        Speed = state.IsChecking ? Strings.Downloads_Checking
            : state.IsPaused ? Strings.Downloads_Paused
            : state.Address is null ? Strings.Downloads_Connecting
            : RateChart.PerSecond(state.Rate);
        Left = state is { IsChecking: false, Rate: > 0 } && total is { } end && end > state.BytesReceived
            ? Strings.Format(nameof(Strings.Downloads_Left), TimeText.Of(TimeSpan.FromSeconds((end - state.BytesReceived) / (double)state.Rate)))
            : string.Empty;
    }
}

/// <summary>A download that is over, as a row of the table.</summary>
public sealed partial class EarlierDownloadItem(DownloadRecord record, string name)
    : DownloadItem(record.Subject, name, record.StartedAt)
{
    public Guid Id { get; } = record.Id;

    public string Address { get; } = record.Address?.AbsoluteUri ?? string.Empty;

    public bool HasAddress { get; } = record.Address is not null;

    public string File { get; } = FileOf(record.Address);

    public string Size { get; } = record is { Outcome: not DownloadOutcome.Completed, TotalBytes: > 0 and var total }
        ? Strings.Format(nameof(Strings.Downloads_SizeOf), SizeText.Of(record.BytesReceived), SizeText.Of(total))
        : SizeText.Of(record.BytesReceived);

    /// <summary>On average. Nothing is said of what was over before it could be measured.</summary>
    public string Speed { get; } = record.BytesReceived > 0 && record.Took.TotalSeconds >= 0.5
        ? RateChart.PerSecond((long)(record.BytesReceived / record.Took.TotalSeconds))
        : Strings.Downloads_None;

    public string Took { get; } = record.BytesReceived > 0 ? TimeText.Of(record.Took) : Strings.Downloads_None;

    public string Result { get; } = record.Outcome switch
    {
        DownloadOutcome.Completed => Strings.Downloads_Completed,
        DownloadOutcome.Stopped => Strings.Downloads_Stopped,
        _ => Strings.Downloads_Failed,
    };

    public bool IsFailed { get; } = record.Outcome == DownloadOutcome.Failed;

    public string Reason { get; } = record is { Outcome: DownloadOutcome.Failed, ProblemCode: { } code }
        ? ProblemText.Describe(Core.Results.Problem.Error(code, name))
        : string.Empty;

    [ObservableProperty]
    private bool isOpen;
}
