using DevServer.App.Services;
using DevServer.App.Startup;
using DevServer.Core.Abstractions;
using DevServer.Core.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd.Windowed;

/// <summary>
/// The application itself: its own start, its own window and its own end, over the folder of this run. Replaced is only
/// what would change this computer or show something on it.
/// </summary>
internal sealed class WindowApplication(RunPaths paths, WindowsStandIn windows)
{
    /// <summary>Everything the application is made of, once it is composed.</summary>
    public IServiceProvider? Services { get; private set; }

    public App.App Create()
    {
        var application = new App.App
        {
            Around = new Surroundings
            {
                // Never the name of the installed one, which may be open and would be brought to the front instead.
                RunsAs = $"DevServer.EndToEnd.{Environment.ProcessId}",
                CreatePaths = () => paths,
                Replace = Replace,
            },
        };

        application.InitializeComponent();
        return application;
    }

    private void Replace(IServiceCollection services)
    {
        services.AddSingleton<IUserPathRegistry, UntouchedUserPath>();
        services.AddSingleton<IMachinePathRegistry, UntouchedMachinePath>();
        services.AddSingleton<ICertificateTrust, UntouchedTrust>();
        services.AddSingleton<IHostNames, UntouchedHostNames>();
        services.AddSingleton<IPortProbe>(new HighPorts());
        services.AddSingleton<IEnvironmentProbe, NothingElsewhere>();
        services.AddSingleton<IWindowsPreferences, EnglishAndDark>();
        services.AddSingleton<IStartWithWindows, UntouchedStartup>();
        services.AddSingleton<IWindowsServices, NoWindowsServices>();
        services.AddSingleton<IRecycleBin>(windows);
        services.AddSingleton<IEditors>(windows);
        services.AddSingleton<ITerminalService>(windows);
        services.AddSingleton<IDialogService>(provider => windows.Over(ActivatorUtilities.CreateInstance<DialogService>(provider)));
        services.AddSingleton<ITrayIconService>(provider =>
        {
            Services = provider;
            return new ShownTray(ActivatorUtilities.CreateInstance<TrayIconService>(provider));
        });
    }

    /// <summary>
    /// The real one, on a desktop without a taskbar. It listens and makes its menu, and is said to be there, because
    /// what closing the window does depends on that.
    /// </summary>
    private sealed class ShownTray(ITrayIconService tray) : ITrayIconService
    {
        public bool IsShown { get; private set; }

        public void Start()
        {
            tray.Start();

            if (tray.IsShown)
            {
                tray.Stop();
                throw new InvalidOperationException("An icon was put beside the real clock.");
            }

            IsShown = true;
        }

        public void Refresh() => tray.Refresh();

        public void Stop()
        {
            tray.Stop();
            IsShown = false;
        }
    }

    private sealed class UntouchedHostNames : IHostNames
    {
        public IReadOnlyList<string> Missing(IReadOnlyCollection<string> names) => [];

        public bool HasAny() => false;

        public Task<Core.Results.OperationResult> SetAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken = default) =>
            Task.FromResult(Core.Results.OperationResult.Success());
    }

    /// <summary>What other programs left on this computer is not this run's business.</summary>
    private sealed class NothingElsewhere : IEnvironmentProbe
    {
        public Task<IReadOnlyList<LocatedCandidate>> LocateAsync(DiscoveryPlan plan, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LocatedCandidate>>([]);

        public Task<string?> ProbeVersionAsync(LocatedCandidate candidate, VersionProbe probe, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);
    }

    /// <summary>What Windows starts at sign-in is the user's, and never this run's to change.</summary>
    private sealed class UntouchedStartup : IStartWithWindows
    {
        public bool IsOn { get; private set; }

        public Core.Results.OperationResult Set(bool isOn)
        {
            IsOn = isOn;
            return Core.Results.OperationResult.Success();
        }
    }

    private sealed class EnglishAndDark : IWindowsPreferences
    {
        public AppLanguage Language => AppLanguage.English;

        public AppTheme Theme => AppTheme.Dark;
    }
}
