using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;
using System.Xml.Linq;
using DevServer.App.Resources;
using Xunit;

namespace DevServer.Tests.Support;

/// <summary>Tests that need the one application a process can have. They run alone, after all others.</summary>
/// <remarks>
/// The application, the language and WPF's trace belong to the whole process: another test at the same time would
/// be shown in this one's language, and have its own binding errors counted here.
/// </remarks>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WpfApplicationCollection : ICollectionFixture<WpfApplication>
{
    public const string Name = "The WPF application";
}

/// <summary>
/// An application with the resources of DevServer, on a thread of its own.
/// </summary>
/// <remarks>
/// Never DevServer's own <c>App</c>: WPF starts an application that is only constructed as soon as its thread is
/// idle, and that would open the real settings and the real store of whoever runs the tests.
/// </remarks>
public sealed class WpfApplication : IDisposable
{
    private const string Assembly = "/DevServer;component/";

    private readonly Thread _thread;
    private readonly CultureInfo _language = Strings.Display;
    private readonly (CultureInfo? Text, CultureInfo? Format) _cultures =
        (CultureInfo.DefaultThreadCurrentUICulture, CultureInfo.DefaultThreadCurrentCulture);

    private readonly ComplaintListener _listener = new();
    private Dispatcher _dispatcher = null!;

    public WpfApplication()
    {
        using var ready = new ManualResetEventSlim();
        ExceptionDispatchInfo? failure = null;

        _thread = new Thread(() =>
        {
            try
            {
                Prepare();
            }
            catch (Exception exception)
            {
                failure = ExceptionDispatchInfo.Capture(exception);
            }

            _dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        })
        { IsBackground = true, Name = "WPF application" };

        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait();
        failure?.Throw();
    }

    /// <summary>What WPF complained about since this was last asked: bindings, and resources that are not there.</summary>
    internal IReadOnlyList<string> Complaints()
    {
        var found = new List<string>();

        while (_listener.Heard.TryDequeue(out var complaint))
        {
            found.Add(complaint);
        }

        return found;
    }

    /// <summary>Runs a test where windows live, and waits for it.</summary>
    public void Run(Func<Task> test) => _dispatcher.InvokeAsync(() =>
    {
        Listen();
        return test();
    }).Task.Unwrap().GetAwaiter().GetResult();

    /// <summary>Lets everything that was put off happen: loading, layout, and what a page reads when it is shown.</summary>
    public static async Task SettleAsync() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

    public void Dispose()
    {
        _dispatcher.Invoke(() => Application.Current?.Shutdown());
        _dispatcher.InvokeShutdown();
        _thread.Join(TimeSpan.FromSeconds(10));

        Strings.Display = _language;
        (CultureInfo.DefaultThreadCurrentUICulture, CultureInfo.DefaultThreadCurrentCulture) = _cultures;
        _listener.Dispose();
    }

    private void Prepare()
    {
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        // Without this WPF says nothing at all, unless a debugger is attached.
        PresentationTraceSources.Refresh();
        Listen();

        // The theme first, as when DevServer starts. The others in the order App.xaml has them in, which matters.
        application.Resources.MergedDictionaries.Add(Dictionary("Resources/Themes/Dark.xaml"));

        foreach (var dictionary in DictionariesOfTheApplication())
        {
            application.Resources.MergedDictionaries.Add(Dictionary(dictionary));
        }
    }

    /// <summary>For every test again: a refresh, which the application's own listener asks for, turns the levels back.</summary>
    private void Listen()
    {
        foreach (var source in new[] { PresentationTraceSources.DataBindingSource, PresentationTraceSources.ResourceDictionarySource })
        {
            source.Switch.Level = SourceLevels.Warning;
            source.Listeners.Remove(_listener);
            source.Listeners.Add(_listener);
        }
    }

    private static ResourceDictionary Dictionary(string path) => new() { Source = new Uri(Assembly + path, UriKind.Relative) };

    /// <summary>Read from App.xaml itself, so that one that is added there is here as well.</summary>
    private static IReadOnlyList<string> DictionariesOfTheApplication()
    {
        var sources = XDocument
            .Load(RepositoryFiles.Path("src", "DevServer.App", "App.xaml"))
            .Descendants()
            .Where(element => element.Name.LocalName == nameof(ResourceDictionary))
            .Select(element => element.Attribute("Source")?.Value)
            .OfType<string>()
            .ToArray();

        return sources.Length > 0 ? sources : throw new InvalidOperationException("App.xaml names no dictionaries any more.");
    }

    private sealed class ComplaintListener : TraceListener
    {
        public ConcurrentQueue<string> Heard { get; } = [];

        public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? message) =>
            Heard.Enqueue($"{eventType} {id}: {message}");

        public override void TraceEvent(
            TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? format, params object?[]? args) =>
            Heard.Enqueue($"{eventType} {id}: {(args is null ? format : string.Format(CultureInfo.InvariantCulture, format!, args))}");

        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message)
        {
        }
    }
}
