using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;

namespace DevServer.App.ViewModels;

/// <summary>One log that can be read.</summary>
public sealed record LogSourceItem(string Owner, LogFile File)
{
    /// <summary>Isolated, so that an Arabic sentence around it does not reorder the version.</summary>
    public string Title => $"\u2066{Owner}\u2069";

    public string KindText => File.Kind switch
    {
        LogKind.Errors => Strings.Logs_Kind_Errors,
        LogKind.Requests => Strings.Logs_Kind_Requests,
        _ => Strings.Logs_Kind_Service,
    };

    /// <summary>What a screen reader says for the row.</summary>
    public override string ToString() => $"{Owner}, {KindText}";
}

/// <summary>One line of a log.</summary>
public sealed record LogLineItem(string Text, LogLineLevel Level)
{
    public override string ToString() => Text;
}

/// <summary>Which lines are shown.</summary>
public enum LogFilter
{
    All = 0,
    Problems = 1,
    Errors = 2,
}
