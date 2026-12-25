using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;

namespace DevServer.App.Presentation;

/// <summary>
/// Writes to the log what WPF could not bind. A mistyped name in a view is no error to the compiler and none to
/// the running program: the place where it should be shown stays empty, and a trace says so that nobody reads.
/// </summary>
/// <remarks>For whoever builds DevServer, so only a Debug build starts it.</remarks>
internal sealed class BindingErrorLog(ILogger log) : TraceListener
{
    public static BindingErrorLog Start(ILogger log)
    {
        // WPF keeps this trace only when it is asked for before the first binding is made.
        PresentationTraceSources.Refresh();

        var listener = new BindingErrorLog(log);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;
        PresentationTraceSources.DataBindingSource.Listeners.Add(listener);

        return listener;
    }

    public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? message) =>
        log.LogWarning("A view could not be bound: {Complaint}", message);

    public override void TraceEvent(
        TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? format, params object?[]? args) =>
        TraceEvent(eventCache, source, eventType, id, args is null ? format : string.Format(CultureInfo.InvariantCulture, format ?? string.Empty, args));

    public override void Write(string? message)
    {
    }

    public override void WriteLine(string? message)
    {
    }

    protected override void Dispose(bool disposing)
    {
        PresentationTraceSources.DataBindingSource.Listeners.Remove(this);
        base.Dispose(disposing);
    }
}
