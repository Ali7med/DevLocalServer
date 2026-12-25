using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;

namespace DevServer.App.ViewModels;

/// <summary>One log that can be read.</summary>
public sealed record LogSourceItem(string Owner, LogFile File)
{
    /// <summary>The Project it is about, or null for a server's and this application's own.</summary>
    public Project? Project { get; init; }

    /// <summary>What is known of it when the Project's own code writes it.</summary>
    public ProjectLog? Log { get; init; }

    /// <summary>The installation that writes it, or null.</summary>
    public SuppliedPackage? Supplied { get; init; }

    /// <summary>Isolated, so that an Arabic sentence around it does not reorder the version.</summary>
    public string Title => $"\u2066{Owner}\u2069";

    public string KindText => Log is { Name: var name } ? $"\u200E{WithoutMarks(name)}\u200E" : File.Kind switch
    {
        LogKind.Errors => Strings.Logs_Kind_Errors,
        LogKind.Requests => Strings.Logs_Kind_Requests,
        _ => Strings.Logs_Kind_Service,
    };

    /// <summary>The file may be a stranger's, and such a sign in its name makes it read as another one.</summary>
    private static string WithoutMarks(string name) =>
        string.Concat(name.Where(letter => char.GetUnicodeCategory(letter) is not (UnicodeCategory.Format or UnicodeCategory.Control)));

    /// <summary>What a screen reader says for the row.</summary>
    public override string ToString() => $"{Owner}, {KindText}";
}

/// <summary>One line of a log, with the stack trace that belongs to it.</summary>
public sealed partial class LogLineItem(string text, LogLineLevel level) : ObservableObject
{
    private readonly List<LogLineItem> _trace = [];

    public string Text { get; } = text;

    public LogLineLevel Level { get; } = level;

    /// <summary>The line whose stack trace this one is part of, or null.</summary>
    internal LogLineItem? Entry { get; private set; }

    /// <summary>Its stack trace, which is shown when it is opened.</summary>
    internal IReadOnlyList<LogLineItem> Trace => _trace;

    public bool HasTrace => _trace.Count > 0;

    /// <summary>Whether it stands under another line.</summary>
    public bool IsInTrace => Entry is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TraceText))]
    private bool isOpen;

    public string TraceText => IsOpen ? Strings.Logs_Trace_Hide : Strings.Format(nameof(Strings.Logs_Trace_Show), _trace.Count);

    internal void Take(LogLineItem line)
    {
        line.Entry = this;
        _trace.Add(line);
        TellTrace();
    }

    /// <summary>Forgets the last line of its stack trace, which was not finished.</summary>
    internal void LetGo(LogLineItem line)
    {
        _trace.Remove(line);
        TellTrace();
    }

    private void TellTrace()
    {
        OnPropertyChanged(nameof(HasTrace));
        OnPropertyChanged(nameof(TraceText));
    }

    public override string ToString() => Text;
}

/// <summary>Which lines are shown.</summary>
public enum LogFilter
{
    All = 0,
    Problems = 1,
    Errors = 2,
}
