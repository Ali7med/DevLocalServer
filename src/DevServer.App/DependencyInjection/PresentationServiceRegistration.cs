using System.Windows;
using System.Windows.Threading;
using DevServer.App.Services;
using DevServer.App.Startup;
using DevServer.App.ViewModels;
using DevServer.App.Views;
using DevServer.Core.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace DevServer.App.DependencyInjection;

/// <summary>
/// The Presentation registration group.
/// </summary>
/// <remarks>
/// Lifetimes follow 14-SOLUTION_ARCHITECTURE.md §8.3: services that own one
/// application-wide concern are singletons; view models are created per view, because a
/// view model must not outlive its view nor be shared between two of them.
/// </remarks>
public static class PresentationServiceRegistration
{
    public static IServiceCollection AddPresentation(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // One per application: they own the active language, the active theme, the
        // current destination, and the record of how startup went.
        services.TryAddSingleton<ILocalizationService, LocalizationService>();
        services.TryAddSingleton<IThemeService, ThemeService>();
        services.TryAddSingleton<INavigationService, NavigationService>();
        services.TryAddSingleton<IDialogService, DialogService>();
        services.TryAddSingleton<ITerminalService, TerminalService>();
        services.TryAddSingleton<IFixes, Fixes>();
        services.TryAddSingleton<StartupReport>();

        // The approval contract is declared in DevServer.Core and realized here
        // (14-SOLUTION_ARCHITECTURE.md §5.5, §6.12). This registration is the whole point
        // of that arrangement: a workflow depends on the contract, the composition root
        // supplies the presentation realization, and a test supplies one that refuses.
        services.TryAddSingleton<IApprovalService, ApprovalService>();

        // The dispatcher an approval marshals onto. Registered as an instance because it
        // belongs to the user-interface thread rather than to the container, and resolving
        // it any other way would give a background thread a dispatcher of its own.
        services.TryAddSingleton(Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher);

        // Task #33: the live status icon. One health watcher, one tray/taskbar owner, both
        // singletons — TrayIconService starts and stops the watcher itself, so there is
        // exactly one poll loop no matter how many places resolve either interface.
        services.TryAddSingleton<IServiceHealthWatcher, ServiceHealthWatcher>();
        services.TryAddSingleton<IBackupScheduler, BackupScheduler>();
        services.TryAddSingleton<ProjectEditor>();
        services.TryAddSingleton<LatestProjects>();
        services.TryAddSingleton<TrayProjects>();
        services.TryAddSingleton<ITrayIconService, TrayIconService>();

        // One, because it is the application that closes and not one of its windows.
        services.TryAddSingleton<Leaving>();
        services.TryAddSingleton<UnfinishedRestores>();

        // One, because what is running is the same for every page, and goes on between them (CR-87).
        services.TryAddSingleton(provider => new LiveWork(
            provider.GetRequiredService<IDownloads>(),
            provider.GetRequiredService<IPackageActivity>(),
            provider.GetRequiredService<IPackageIndexSource>(),
            provider.GetRequiredService<INavigationService>(),
            new DispatcherSynchronizationContext(provider.GetRequiredService<Dispatcher>())));

        // One for the same reason, about Projects (CR-88).
        services.TryAddSingleton(provider => new LiveProjects(
            provider.GetRequiredService<IProjectActivity>(),
            new DispatcherSynchronizationContext(provider.GetRequiredService<Dispatcher>())));

        // One, because the mark in the menu outlives the page that found what is wrong.
        services.TryAddSingleton(provider => new ProblemsWatch(
            provider.GetRequiredService<IServiceHealthWatcher>(),
            new DispatcherSynchronizationContext(provider.GetRequiredService<Dispatcher>())));
        services.TryAddSingleton<MailCatcher>();

        services.TryAddSingleton(provider => new SiteChecks(
            provider.GetRequiredService<ISiteCheck>(),
            provider.GetRequiredService<IApplicationSettingsService>(),
            provider.GetRequiredService<ILogger<SiteChecks>>(),
            new DispatcherSynchronizationContext(provider.GetRequiredService<Dispatcher>())));

        // One, so that both pages that list the catalog know what the other has found.
        services.TryAddSingleton<CopiesElsewhere>();

        // Per view. The shell is resolved again whenever the language changes and the
        // window is rebuilt, so each instance is short-lived by design.
        services.TryAddTransient<ShellViewModel>();
        services.TryAddTransient<UpdateViewModel>();
        services.TryAddTransient<HomeViewModel>();
        services.TryAddTransient<ServersViewModel>();

        // Transient like the rest, and it matters more here: the package list is read when
        // the view appears, so a shared instance would go on showing the catalog as it stood
        // the first time the screen was opened.
        services.TryAddTransient<PackagesViewModel>();

        // The two parts it is made of, and nobody else's.
        services.TryAddTransient<PackageList>();
        services.TryAddTransient<PackageSettingsForm>();

        // Transient for the same reason, and doubly so: it is navigated to and away from
        // repeatedly within one session, and a shared instance would go on showing which
        // Packages were installed the first time it was opened.
        services.TryAddTransient<PackageBrowserViewModel>();

        // Transient, and for the reason the two above are: it reads what is installed and
        // what each service is doing when the view appears, and a shared instance would go
        // on showing the state the machine was in the first time the screen was opened —
        // which for a screen whose whole subject is a changing state would be the one defect
        // it cannot have.
        services.TryAddTransient<ServicesViewModel>();

        // Transient for the same reason: it reads the defined Environments and the
        // Packages actually installed when the view appears.
        services.TryAddTransient<EnvironmentsViewModel>();

        // Transient for the same reason again: it reads the registered Projects, each
        // one's assigned Environment and its verification result when the view appears.
        services.TryAddTransient<ProjectsViewModel>();
        services.TryAddTransient<NewProjectViewModel>();
        services.TryAddTransient<ImportViewModel>();
        services.TryAddTransient<ProjectProcessesViewModel>();

        // Transient, and for the strongest form of the same reason: it runs a diagnostic
        // pass across the machine the moment the view appears (T-501/T-503), which a
        // singleton would make stale the instant anything else on the machine changed.
        services.TryAddTransient<DiagnosticsViewModel>();
        services.TryAddTransient<LogsViewModel>();
        services.TryAddTransient<DumpsViewModel>();
        services.TryAddTransient<DownloadsViewModel>();
        services.TryAddTransient<DatabasesViewModel>();

        services.TryAddTransient<MailViewModel>();

        // One for all of them: an import goes on when its page was left.
        services.TryAddSingleton<DatabaseJobs>();

        services.TryAddTransient<SettingsViewModel>();
        services.TryAddTransient<StorageViewModel>();
        services.TryAddTransient<KeptDownloadsViewModel>();
        services.TryAddTransient<ShellWindow>();

        return services;
    }
}
