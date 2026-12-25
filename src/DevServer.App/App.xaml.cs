using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using DevServer.App.DependencyInjection;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.Startup;
using DevServer.App.ViewModels;
using DevServer.App.Views;
using DevServer.Core.Abstractions;
using DevServer.Core.Configuration;
using DevServer.Core.DependencyInjection;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Results;
using DevServer.Infrastructure.DependencyInjection;
using DevServer.Infrastructure.Discovery;
using DevServer.Infrastructure.Logging;
using DevServer.Infrastructure.Paths;
using DevServer.Packages.Declarations;
using DevServer.Packages.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Serilog;

namespace DevServer.App;

/// <summary>
/// The composition root and the application's startup and shutdown sequence.
/// </summary>
/// <remarks>
/// <para>
/// This is the only type in the solution that names concrete implementations, decides
/// lifetimes, and knows the whole graph (14-SOLUTION_ARCHITECTURE.md §5.8).
/// </para>
/// <para>
/// <b>Stage order</b> follows 14-SOLUTION_ARCHITECTURE.md §14.2:
/// error handlers → path resolution → logging → directory creation → container →
/// configuration → language and theme → storage → shell.
/// The container precedes every stage that resolves from it, because building
/// configuration or storage beforehand would construct them twice — a second settings
/// instance and a second connection to the operational store, which Rule 12 forbids
/// (§14.3, rule 6).
/// </para>
/// <para>
/// <b>Serilog's static logger</b> is referenced here and in
/// <see cref="LoggingBootstrapper"/> only. Every other type logs through
/// <c>ILogger&lt;T&gt;</c>.
/// </para>
/// </remarks>
public partial class App : Application
{
    /// <summary>Closes the running instance and its services instead of starting one.</summary>
    private const string ShutdownArgument = "--shutdown";

    /// <summary>
    /// Removes the local HTTPS certificate instead of starting. The uninstaller's, because the
    /// certificate would otherwise outlive the application (CR-55).
    /// </summary>
    private const string RemoveHttpsArgument = "--remove-https";

    /// <summary>With the argument above: nobody is there to answer Windows' question.</summary>
    private const string UnattendedArgument = "--unattended";

    /// <summary>Whether the first window waits behind the icon until it is asked for (CR-105).</summary>
    private bool _isQuiet;

    /// <summary>
    /// How long shutdown waits for any one stage before reporting it and moving on
    /// (14-SOLUTION_ARCHITECTURE.md §15.3 rule 4 — bounded, never hanging).
    /// </summary>
    private static readonly TimeSpan ShutdownStageTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long work may take to end while Windows is signing out. Windows calls a program that does not answer for
    /// five seconds hung, and then ends it.
    /// </summary>
    private static readonly TimeSpan SessionEndLimit = TimeSpan.FromSeconds(4);

    private ServiceProvider? _services;
    private IApplicationSettingsService? _settings;
    private AppLanguage _appliedLanguage;
    private SingleInstanceGuard? _instance;
    private Leaving? _leaving;
    private bool _shutdownRan;

    /// <summary>The installed application's, unless a run beside it brings its own.</summary>
    internal Surroundings Around { get; init; } = new();

    protected override async void OnStartup(StartupEventArgs e)
    {
        // Stage 0 — a theme floor, before anything that can fail and therefore before
        // anything that can need to report failing.
        //
        // Every colour in this application is a DynamicResource, which resolves to nothing
        // until a theme dictionary is merged; ThemeService does that once settings have been
        // read, which is several stages and several failure points away. A fatal error
        // raised before then used to be shown by MessageBox precisely because the
        // application's own dialog would have rendered as unstyled text on an unpainted
        // surface — an invisible report of the thing that went wrong.
        //
        // Dark is the floor because it is the primary theme; ThemeService replaces this
        // dictionary rather than adding to it, so the user's stored choice still wins and
        // is still the first one they see.
        ApplyThemeFloor();

        // Stage 2, before anything that can fail. An exception raised earlier than its
        // handler leaves no trace at all.
        RegisterGlobalErrorHandlers();

        base.OnStartup(e);

        if (e.Args.Contains(ShutdownArgument, StringComparer.OrdinalIgnoreCase))
        {
            Shutdown(await CloseEverythingAsync().ConfigureAwait(true) ? 0 : 1);
            return;
        }

        if (e.Args.Contains(RemoveHttpsArgument, StringComparer.OrdinalIgnoreCase))
        {
            Shutdown(await RemoveHttpsAsync(
                mayAsk: !e.Args.Contains(UnattendedArgument, StringComparer.OrdinalIgnoreCase)).ConfigureAwait(true) ? 0 : 1);
            return;
        }

        // Stage 1 — one instance per user (CR-18). Checked before the store is opened and
        // before any window exists, so a second process releases nothing because it
        // acquired nothing. Two instances would share one operational store and control
        // the same child processes, breaking C21, C22 and Rule 12.
        _instance = SingleInstanceGuard.Acquire(Around.RunsAs);

        // Windows starts it, and nobody asked to see a window.
        _isQuiet = e.Args.Contains(StartWithWindows.QuietArgument, StringComparer.OrdinalIgnoreCase);

        if (!_instance.IsPrimary)
        {
            if (!_isQuiet)
            {
                _instance.SignalPrimary();
            }

            Shutdown(0);
            return;
        }

        _instance.ListenForActivation(
            () => Dispatcher.InvokeAsync(BringToFront));
        _instance.ListenForExit(
            () => Dispatcher.InvokeAsync(CloseForInstaller));

        try
        {
            await StartAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // OnStartup is async void: an escaping exception would terminate the process
            // with no report and no log entry.
            Log.Fatal(ex, "Startup failed");
            StopWithFatalError(Strings.Error_Unexpected_Message);
        }
    }

    /// <summary>
    /// Brings the existing window forward when a second launch signals this instance.
    /// </summary>
    /// <remarks>
    /// Restoring before activating matters: a minimized window ignores Activate, so
    /// without this the second launch would appear to do nothing at all — which reads to
    /// the user as the application being broken rather than already running.
    /// </remarks>
    private void BringToFront()
    {
        if (MainWindow is not { } window)
        {
            return;
        }

        TrayIconService.ShowWindow(window);
    }

    /// <summary>
    /// The installer, or an update of this application, wants the files. What runs is stopped or waited for first,
    /// and nobody is asked: whoever started that has already decided.
    /// </summary>
    private void CloseForInstaller()
    {
        if (_leaving is { } leaving)
        {
            _ = leaving.DemandAsync();
        }
        else
        {
            // Nothing can be running before the window is there.
            Shutdown();
        }
    }

    /// <summary>Follows whether the application is about to close, until it does.</summary>
    private void Watch(Leaving leaving)
    {
        leaving.Ready += (_, _) => Shutdown();

        leaving.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(Leaving.IsWaiting) && _instance is { } instance)
            {
                instance.IsBusy = leaving.IsWaiting;
            }

            if (change.PropertyName == nameof(Leaving.IsStopping) && leaving.IsStopping)
            {
                // Work that waits for an answer would never end. Closing a question answers it with no.
                foreach (var question in Windows.OfType<DialogWindow>().ToArray())
                {
                    question.Close();
                }
            }
        };

        _leaving = leaving;
    }

    /// <summary>Removes the local HTTPS certificate and its key. True also when there was none.</summary>
    private static async Task<bool> RemoveHttpsAsync(bool mayAsk)
    {
        var paths = new AppPaths();
        LoggingBootstrapper.Initialize(paths.LogDirectory);

        try
        {
            await using var services = new ServiceCollection()
                .AddSingleton<IAppPaths>(paths)
                .AddInfrastructure()
                .BuildServiceProvider();

            // The names Windows was told go with it (CR-70). Without somebody to ask they stay, and lead
            // to this computer only.
            if (mayAsk && services.GetRequiredService<IHostNames>() is { } names && names.HasAny())
            {
                await names.SetAsync([]).ConfigureAwait(true);
            }

            return (await services.GetRequiredService<ILocalHttps>().TurnOffAsync(mayAsk).ConfigureAwait(true)).IsSuccess;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The local HTTPS certificate could not be removed");
            return false;
        }
        finally
        {
            await Log.CloseAndFlushAsync().ConfigureAwait(true);
        }
    }

    /// <summary>
    /// Closes the running window and stops every service, so that DevServer's files can be
    /// replaced or removed. The installer runs this before an update and an uninstallation.
    /// </summary>
    /// <returns>False when something is still running, which the installer reports.</returns>
    private async Task<bool> CloseEverythingAsync()
    {
        var paths = Around.CreatePaths();
        LoggingBootstrapper.Initialize(paths.LogDirectory);

        try
        {
            _instance = await SingleInstanceGuard
                .CloseRunningAsync(Around.RunsAs, TimeSpan.FromSeconds(15), TimeSpan.FromMilliseconds(200))
                .ConfigureAwait(true);

            if (_instance is null)
            {
                Log.Warning("The running DevServer window did not close");
                return false;
            }

            // Held until this process ends, so nothing is started again behind the installer.
            await using var services = BuildServices(paths);

            // The programs it started itself, and not the servers Windows runs.
            var stopped = await services.GetRequiredService<UserServiceRegistry>().StopAllAsync().ConfigureAwait(true);
            var ended = await AiProgram.EndAsync().ConfigureAwait(true);
            Log.Information("Shutdown requested; services stopped: {Stopped}, AI program ended: {Ended}", stopped.IsSuccess, ended);

            return stopped.IsSuccess && ended;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Shutdown was requested and did not complete");
            return false;
        }
    }

    private async Task StartAsync()
    {
        // Stage 3 — resolve locations. Pure string work; nothing touches the disk yet,
        // which is what allows logging to be configured from the result.
        var paths = Around.CreatePaths();

        // Stage 4 — logging, so every later stage has somewhere to report.
        var logging = LoggingBootstrapper.Initialize(paths.LogDirectory);

        // Stage 5 — create the writable directories. Fatal: an application that cannot
        // write cannot record what went wrong.
        var directories = paths.EnsureDirectories();
        if (!directories.IsSuccess)
        {
            Log.Fatal("Application directories could not be prepared");
            StopWithFatalError(Strings.Error_Fatal_Paths);
            return;
        }

        // Stage 6 — compose. ValidateOnBuild turns a missing registration into a startup
        // failure with a clear message instead of a crash on first navigation.
        _services = BuildServices(paths);

        var report = _services.GetRequiredService<StartupReport>();
        report.LoggingReady = logging.IsSuccess;
        if (!logging.IsSuccess)
        {
            report.Add(logging.Problems);
        }

        var log = _services.GetRequiredService<ILogger<App>>();
        log.LogInformation("DevServer starting");

#if DEBUG
        // Before the first window, which is when WPF decides whether to keep this trace at all.
        BindingErrorLog.Start(log);
#endif

        // Stage 7 — Application Configuration. Never fatal: a settings file must not be
        // able to stop the application (05-CONFIGURATION_SYSTEM.md).
        _settings = _services.GetRequiredService<IApplicationSettingsService>();
        var settings = await _settings.LoadAsync().ConfigureAwait(true);

        report.ConfigurationReady = settings.Problems.Count == 0;
        report.Add(settings.Problems);
        _settings.Changed += OnSettingsChanged;

        // Stage 8 — language and theme, applied before anything else is shown so no other
        // language or theme is ever briefly visible, and so any later failure is reported
        // in the user's own language.
        ApplyLanguage(_settings.Current.Language);
        _services.GetRequiredService<IThemeService>().Apply(_settings.Current.Theme);

        SystemEvents.UserPreferenceChanged += OnWindowsChanged;

        // Stage 9 — operational storage. Fatal: the application cannot function without it.
        var store = _services.GetRequiredService<IOperationalStore>();
        var storage = await store.InitializeAsync().ConfigureAwait(true);
        if (!storage.IsSuccess)
        {
            log.LogCritical("Operational store unavailable; shutting down");
            StopWithFatalError(Strings.Error_Fatal_Storage);
            return;
        }

        report.StorageReady = store.IsInitialized;
        report.StorageSchemaVersion = store.SchemaVersion;

        // Stage 9a — history retention (CR-12). Here, once the store is open, and
        // deliberately nowhere near a write: a write path that also deletes is a write
        // path that can fail while deleting, and the record reported as unwritten would
        // then be the one the user just asked for, for a reason that had nothing to do
        // with it.
        //
        // Not fatal, and the contrast with stage 9 immediately above is the point. §14.2
        // makes a storage-open failure fatal because an application that cannot open its
        // store cannot record anything it goes on to do. An over-long history is bounded
        // waste of disk and nothing else, so refusing to start over it would deny the user
        // the application in exchange for some housekeeping. Reported and continued, never
        // swallowed (§14.3 rule 4).
        //
        // On the thread pool because IRestorePointService.ListAsync enumerates directories
        // synchronously before its first await: called from here it would run that
        // enumeration on the user-interface thread, and the window would be unresponsive
        // for as long as the disk took.
        var pruning = await Task
            .Run(() => HistoryPruning.PruneOperationHistoryAsync(_services, CancellationToken.None))
            .ConfigureAwait(true);

        if (!pruning.IsSuccess)
        {
            log.LogWarning("Operation history retention could not be enforced; startup continues");
            report.Add(pruning.Problems);
        }

        // Both records are bounded, not only the one CR-12's title names. §16.5 raises
        // CR-12 over the history data in a paragraph that names Diagnostics History
        // alongside Operation History, and §16.3 rule 4 makes either of them growing
        // without bound a defect — so a stage that bounded one and not the other would
        // leave the defect it was written to close.
        //
        // Sequential rather than concurrent: two writers against one SQLite file is a lock
        // contest, not parallelism. Separately awaited and separately reported, so the
        // first failing neither hides the second nor skips it — the two prune different
        // records for different reasons and neither is the other's precondition.
        //
        // Off the dispatcher for the reason above and one more: IDiagnosticsHistory says
        // nothing about which thread a realization does its work on, and the responsiveness
        // of the window must not rest on a realization's private choice.
        var diagnosticsPruning = await Task
            .Run(() => HistoryPruning.PruneDiagnosticsHistoryAsync(_services, CancellationToken.None))
            .ConfigureAwait(true);

        if (!diagnosticsPruning.IsSuccess)
        {
            log.LogWarning("Diagnostics history retention could not be enforced; startup continues");
            report.Add(diagnosticsPruning.Problems);
        }

        // Stage 10 — the declarative catalog. Not fatal, by §14.2 and CR-10: an invalid
        // declaration is excluded and reported while the rest stay usable, because a typo
        // in one file must not turn into an application that can manage nothing.
        //
        // Off the dispatcher for the same reason as stage 9a: the shipped-content reader
        // enumerates a directory synchronously before its first await, so calling it from
        // here would run that on the UI thread.
        var catalog = await Task
            .Run(() => LoadCatalogAsync(_services))
            .ConfigureAwait(true);

        _services.GetRequiredService<PackageCatalogProvider>().Set(catalog);

        // Versions the providers had published when they were last asked (CR-54). From this
        // machine only: asking again belongs to the screen that shows them.
        await _services.GetRequiredService<IProviderReleases>().LoadAsync().ConfigureAwait(true);

        if (catalog.Problems.Count > 0)
        {
            log.LogWarning("{Count} declaration(s) were excluded from the catalog", catalog.Problems.Count);
            report.Add(catalog.Problems);
        }

        log.LogInformation("Catalog loaded with {Count} package(s)", catalog.Count);

        // Before the menu, which shows two pages more to whoever uses them.
        await AdvancedDefault
            .DecideAsync(_settings, _services.GetRequiredService<IEnvironmentOperations>())
            .ConfigureAwait(true);

        // Stage 11 — show the shell.
        Watch(_services.GetRequiredService<Leaving>());
        ShowShell();

        // Stage 11a — the tray icon and the live health watcher behind it (task #33).
        // After the shell, which gets the same icon. Not fatal on failure — Shell_NotifyIcon
        // can decline (no explorer.exe shell, a locked down session) and an application that
        // could not put an icon in a notification area nobody may even have is not an
        // application that failed to start.
        _services.GetRequiredService<ITrayIconService>().Start();

        if (_isQuiet)
        {
            _isQuiet = false;

            // Without an icon there would be no way to it.
            if (!_services.GetRequiredService<ITrayIconService>().IsShown)
            {
                MainWindow?.Show();
            }
        }

        // CR-66. Backups that are due, now and then.
        _services.GetRequiredService<IBackupScheduler>().Start();

        // CR-72. Goes on catching what pages show, if it did the last time.
        await _services.GetRequiredService<IDumps>().RestoreAsync().ConfigureAwait(true);

        // Stage 12 — deferred load. Each screen reads what it shows when it is opened.
        log.LogInformation("DevServer started");

        // Before anybody starts that server. It asks nothing: the files go back where they were.
        await _services.GetRequiredService<IDatabaseRescue>().UndoUnfinishedAsync().ConfigureAwait(true);

        // Last, because it asks the user something and can take as long as a restore does.
        await _services.GetRequiredService<UnfinishedRestores>().OfferAsync().ConfigureAwait(true);
    }

    /// <summary>Reads the shipped declarations and builds the catalog from them.</summary>
    /// <remarks>
    /// The two halves meet here and nowhere else: Infrastructure reads the files, the
    /// Package Definition layer interprets them, and neither knows about the other (§5.6).
    /// That is why this lives in the composition root rather than in either of them.
    /// </remarks>
    private static async Task<PackageCatalog> LoadCatalogAsync(IServiceProvider services)
    {
        var documents = await services
            .GetRequiredService<IDeclarationSource>()
            .ReadAllAsync()
            .ConfigureAwait(false);

        return PackageCatalog.Load(documents);
    }

    private ServiceProvider BuildServices(IAppPaths paths)
    {
        var services = new ServiceCollection();
        Around.Replace(services);

        // Registered as an instance because it was needed before the container existed.
        // AddInfrastructure uses TryAdd, so this registration is the one that stands.
        services.AddSingleton(paths);

        services.AddInfrastructure();

        // §9.2: one group per project, composed here. The composition root names the
        // groups and never their contents — a module's constructor changes with almost
        // every slice, and this file has nothing to do with that work.
        services.AddPackageDefinitions();
        services.AddModules();

        services.AddPresentation();

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        });
    }

    private void ApplyLanguage(AppLanguage language)
    {
        _services!.GetRequiredService<ILocalizationService>().Apply(language);
        _appliedLanguage = language;
    }

    /// <summary>
    /// Creates the shell window and makes it the main window, replacing any existing one.
    /// </summary>
    /// <remarks>
    /// Rebuilding rather than mutating is what makes a language change take effect: the
    /// XAML is parsed again, so every localized value and the mirrored layout are produced
    /// fresh from the new culture.
    /// </remarks>
    private void ShowShell()
    {
        var previous = MainWindow;

        var window = InPlaceOf(previous, _services!.GetRequiredService<ShellWindow>);
        MainWindow = window;

        KeepWhileWorking(window, _services!.GetRequiredService<Leaving>(), () => MainWindow, GoesBehindIcon);

        if (!_isQuiet)
        {
            window.Show();
        }

        // Replace only after the new window exists, so the application is never
        // momentarily without one — which would end the session under the default
        // shutdown mode.
        previous?.Close();
        _services!.GetRequiredService<ITrayIconService>().Refresh();

        // Never awaited: it runs for as long as this window does, and reports nothing.
        if (window.DataContext is ShellViewModel shell)
        {
            window.Closed += (_, _) => shell.Update.Dispose();
            _ = shell.Update.WatchAsync();
        }
    }

    /// <summary>Makes a window that takes the place of another.</summary>
    /// <remarks>
    /// It opens its first page as soon as it is made, and everybody who follows the navigation hears of that. The one that goes
    /// would show that page too, and take leave of it when it closes: the page would no longer hear what goes on.
    /// </remarks>
    internal static ShellWindow InPlaceOf(Window? previous, Func<ShellWindow> create)
    {
        (previous?.DataContext as ShellViewModel)?.Dispose();
        return create();
    }

    /// <summary>The user wants it, and there is an icon to come back from.</summary>
    private bool GoesBehindIcon() =>
        _settings?.Current.KeepInTray == true && _services?.GetService<ITrayIconService>()?.IsShown == true;

    /// <summary>
    /// Lets the window close only when nothing is cut off by it, whichever way it is closed. Otherwise the user is asked.
    /// </summary>
    /// <param name="current">The main window. Another one means that this one was replaced.</param>
    /// <param name="goesBehindIcon">
    /// Whether closing it only puts it behind the tray icon. What is running goes on there, so nobody is asked about it.
    /// </param>
    internal static void KeepWhileWorking(Window window, Leaving leaving, Func<Window?> current, Func<bool>? goesBehindIcon = null) => window.Closing += (_, closing) =>
    {
        if (current() == window && !leaving.IsDecided && goesBehindIcon?.Invoke() == true)
        {
            closing.Cancel = true;
            window.Hide();
            return;
        }

        if (!leaving.Holds(isReplaced: current() != window))
        {
            return;
        }

        closing.Cancel = true;

        // Afterwards, because a window that is just closing can neither own a question nor be closed again.
        window.Dispatcher.BeginInvoke(() =>
        {
            TrayIconService.ShowWindow(window);
            leaving.Ask();
        });
    };

    /// <summary>
    /// Applies a settings change to the running shell, on the thread that owns it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Marshalled, because the event is not raised on the user-interface thread.</b>
    /// <c>ApplicationSettingsService</c> raises <c>Changed</c> from the continuation of its
    /// own asynchronous write, which lands on a thread-pool thread. Everything below touches
    /// the shell: the theme swaps a resource dictionary, and rebuilding the window for a
    /// language change reads <c>Application.MainWindow</c>. Both throw
    /// <see cref="InvalidOperationException"/> off that thread.
    /// </para>
    /// <para>
    /// The symptom was specific and easy to misread: changing the display language wrote the
    /// setting, persisted it, logged success — and then failed to rebuild the shell, so the
    /// interface kept the old language until the next launch, where it appeared correct. The
    /// setting worked; the part that made it visible did not.
    /// </para>
    /// <para>
    /// <see cref="Dispatcher.Invoke(Action)"/> rather than <c>BeginInvoke</c>: the handler
    /// updates <c>_appliedLanguage</c>, and letting two changes interleave would leave the
    /// field describing a shell that was never built.
    /// </para>
    /// </remarks>
    private void OnSettingsChanged(object? sender, ApplicationSettings settings)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => OnSettingsChanged(sender, settings));
            return;
        }

        _services!.GetRequiredService<IThemeService>().Apply(settings.Theme);

        if (settings.Language != _appliedLanguage)
        {
            ApplyLanguage(settings.Language);
            ShowShell();
        }
    }

    /// <summary>The user changed something in Windows. Light or dark comes under "general", with much else.</summary>
    private void OnWindowsChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General)
        {
            Dispatcher.InvokeAsync(() => _services?.GetService<IThemeService>()?.FollowWindows());
        }
    }

    private void RegisterGlobalErrorHandlers()
    {
        // 1. Faults on the user-interface thread: bindings, event handlers, commands.
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        // 2. Faults on any other thread. The process is usually going down; the priority
        //    is getting the entry written before it does.
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log.Fatal(args.ExceptionObject as Exception, "Unhandled exception on a background thread");
            Log.CloseAndFlush();
        };

        // 3. Faulted tasks nobody awaited. Entries here mean a fire-and-forget defect
        //    exists somewhere; they are a bug report, not noise to be filtered.
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error(args.Exception, "Unobserved task exception");
            args.SetObserved();
        };
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error(e.Exception, "Unhandled exception on the UI thread");

        // The user gets a generic message and the fact that details were recorded.
        // Paths, stack traces and internals stay in the log
        // (11-NON_FUNCTIONAL_REQUIREMENTS.md, Security).
        var dialogs = _services?.GetService<IDialogService>();
        if (dialogs is not null)
        {
            dialogs.ShowError(Strings.Error_Unexpected_Title, Strings.Error_Unexpected_Message);
        }
        else
        {
            // No container, so no dialog service to resolve. The window itself needs
            // neither — only the resources, which the theme floor guarantees.
            ShowReport(Strings.Error_Unexpected_Title, Strings.Error_Unexpected_Message);
        }

        // Kept alive: a UI-level fault does not imply the application's state is unsound.
        e.Handled = true;
    }

    private void StopWithFatalError(string message)
    {
        ShowReport(Strings.Error_Fatal_Title, message);

        Shutdown(1);
    }

    /// <summary>
    /// Merges a theme dictionary so that nothing can render before one exists.
    /// </summary>
    /// <remarks>
    /// Idempotent by construction: ThemeService looks for a dictionary whose source names
    /// /Themes/ and replaces it, so this adds the only one there will ever be rather than
    /// the first of two.
    /// </remarks>
    private void ApplyThemeFloor()
    {
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            // With the name of the assembly, as ThemeService has it.
            Source = new Uri($"/DevServer;component/Resources/Themes/{AppTheme.Dark}.xaml", UriKind.Relative),
        });
    }

    /// <summary>
    /// Shows the application's own dialog for a failure that happened before, or instead
    /// of, the container that would normally provide one.
    /// </summary>
    /// <remarks>
    /// The same window <see cref="Services.DialogService"/> raises, constructed directly
    /// because there is nothing to resolve it from. Direction comes from the thread's own
    /// culture rather than from the localization service, for the same reason.
    /// </remarks>
    private static void ShowReport(string title, string message)
    {
        var window = new DialogWindow(
            new DialogContent(title, message, Strings.Common_Ok, DeclineLabel: null, IsDestructive: false))
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            FlowDirection = CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft
                ? FlowDirection.RightToLeft
                : FlowDirection.LeftToRight,
        };

        window.ShowDialog();
    }

    /// <summary>
    /// Ends what is running as far as the time allows, and removes the tray icon, before a Windows
    /// sign-off or shutdown ends the process outside <see cref="OnExit"/>'s own path.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Nobody is asked: Windows would not wait for the answer. A restore of a database that needs longer
    /// than this is cut off, and the next start says so and offers to put back what was there.
    /// </para>
    /// <para>
    /// A user closing the last window still reaches <see cref="OnExit"/>; a Windows session
    /// ending while this application is still running does not necessarily wait for it, so
    /// the same <c>NIM_DELETE</c> the task asked for at "OnExit/OnSessionEnding" is repeated
    /// here. <see cref="TrayIconService.Stop"/> is idempotent about its own state, so running
    /// it twice on an ordinary exit costs nothing.
    /// </para>
    /// </remarks>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        try
        {
            _leaving?.EndSession(SessionEndLimit);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "The work in progress could not be ended while the session was ending");
        }

        StopTrayIcon();

        base.OnSessionEnding(e);
    }

    /// <summary>
    /// Shutdown, in reverse order of startup: release what was created last, first
    /// (14-SOLUTION_ARCHITECTURE.md §15.2).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every stage is <b>bounded</b> and the sequence is <b>idempotent</b> (§15.3 rule 4):
    /// a stage that cannot finish is reported and the sequence continues, and a second
    /// shutdown request does not restart it. An exit path that can hang is an exit path
    /// the user resolves with Task Manager, which is the abrupt termination Rule 13 exists
    /// to make survivable rather than routine.
    /// </para>
    /// <para>
    /// Logging is closed last, so shutdown records itself.
    /// </para>
    /// </remarks>
    protected override void OnExit(ExitEventArgs e)
    {
        if (_shutdownRan)
        {
            base.OnExit(e);
            return;
        }

        _shutdownRan = true;

        try
        {
            Log.Information("DevServer exiting with code {ExitCode}", e.ApplicationExitCode);

            // Stages 2 and 3 — work in progress, and the user who may have to decide about it —
            // are over by now. The window does not close, and the installer does not get the
            // files, before Leaving says that nothing is running.

            // Stage 4 — services. Left running on purpose (CR-4 revision 2, CR-49): closing a
            // window is not a request to take somebody's database down, and the next run finds
            // them again.

            // Stage 5 — presentation. Unhooking before disposal, so nothing arrives at a
            // handler whose owner has already gone.
            if (_settings is not null)
            {
                _settings.Changed -= OnSettingsChanged;
            }

            // Held by Windows' side of it for as long as the process lives.
            SystemEvents.UserPreferenceChanged -= OnWindowsChanged;

            // The tray icon, removed explicitly rather than left to the container's
            // disposal order. Shell_NotifyIcon leaves a ghost entry in the notification
            // area overflow — one that outlives this process and only clears on the next
            // explorer.exe restart — if NIM_DELETE is never sent, so this runs on every
            // path out of the process, not only the graceful ones (see OnSessionEnding).
            // Here and not on another thread: the icon's window belongs to this one.
            StopTrayIcon();

            DispatcherUnhandledException -= OnDispatcherUnhandledException;

            // Stage 6 — persist pending application state. There is none, by design:
            // IApplicationSettingsService.UpdateAsync validates, applies and persists in
            // one call, so a setting is on disk the moment it is accepted. Nothing is held
            // to be flushed at exit, which is stronger than flushing here — state written
            // at the point of change also survives a crash, and a shutdown flush does not.
            //
            // Operation History and the installation record are written transactionally as
            // their operations complete, for the same reason.
            // If a future subsystem ever holds unwritten state, it is written here, before
            // the container that owns the writer is disposed (§15.3 rule 2).

            // Stages 7 and 8 — storage released and disposable services released. Both are
            // the container's disposal, in reverse construction order.
            RunBounded("services-disposal", () =>
            {
                _services?.Dispose();
                _services = null;
            });

            _instance?.Dispose();
            _instance = null;
        }
        finally
        {
            // Stage 9 — logging flushed and closed, last.
            LoggingBootstrapper.Shutdown();
            base.OnExit(e);
        }
    }

    private void StopTrayIcon()
    {
        try
        {
            _services?.GetService<ITrayIconService>()?.Stop();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The tray icon could not be removed");
        }
    }

    /// <summary>
    /// Runs one shutdown stage, bounded and non-throwing.
    /// </summary>
    /// <remarks>
    /// A stage that fails or overruns is recorded and the sequence continues (§15.3
    /// rule 4). Letting one stage abort shutdown would skip every stage after it —
    /// including flushing the log that would have explained why.
    /// </remarks>
    private static void RunBounded(string stage, Action work)
    {
        try
        {
            var task = Task.Run(work);

            if (!task.Wait(ShutdownStageTimeout))
            {
                Log.Warning("Shutdown stage {Stage} did not complete within {Timeout}", stage, ShutdownStageTimeout);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Shutdown stage {Stage} failed", stage);
        }
    }
}
