using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.EventLog;

namespace DevServer.ServiceHost;

/// <summary>
/// The entry point: read the service arguments, build a host that answers the Service
/// Control Manager, run the child under it.
/// </summary>
/// <remarks>
/// <para>
/// CR-34. The Service Control Manager terminates any program that does not answer its
/// control protocol inside its timeout, and <c>nginx.exe</c> and <c>php-cgi.exe</c> never
/// will. This image answers it and runs somebody else's executable as a child, so every
/// controllable tool in the catalog is registered in one shape — Apache the same way as
/// nginx — and no workflow above ever learns they differ. Nothing here may vary per tool;
/// the moment it does, "this one is like that and that one is like this" has re-entered
/// the solution by the route CR-34 closed.
/// </para>
/// <para>
/// <b>The host is built with the framework's defaults switched off, on purpose.</b> The
/// default builder adds <c>appsettings.json</c>, environment variables and command-line
/// configuration providers. Any one of them would mean this process could be aimed
/// somewhere else by something other than its service registration — a file beside the
/// executable, or a variable in the service account's environment — and the whole
/// argument for a host with no configuration surface (see <see cref="ServiceHostArguments"/>)
/// would be false while continuing to be written down. Off is not a preference here; it is
/// the property.
/// </para>
/// <para>
/// <b>No network client, ever.</b> The same rule as <c>DevServer.Elevation</c> and for the
/// same reason: this runs with whatever privilege the service was registered under. It
/// downloads nothing and resolves nothing.
/// </para>
/// </remarks>
internal static class Program
{
    /// <summary>
    /// The category the entry point logs under. Everything else logs under its own type;
    /// this exists because the failures below happen before there is a type to log from.
    /// </summary>
    private const string EntryPointCategory = "DevServer.ServiceHost";

    private static async Task<int> Main(string[] args)
    {
        // Built before the host, because the first thing that can go wrong goes wrong
        // before a host can be built — and a service that fails at boot with nothing
        // written anywhere is undiagnosable. That is the whole reason this exists twice.
        using var startupLogging = LoggerFactory.Create(Configure);
        var logger = startupLogging.CreateLogger(EntryPointCategory);

        if (!ServiceHostArguments.TryParse(args, out var arguments, out var error))
        {
            logger.LogCritical(
                "This service cannot start: {Reason} Its image path must read: {Usage}",
                error,
                ServiceHostArguments.Usage);

            return ServiceHostExitCode.ArgumentsNotUsable;
        }

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
        });

        var file = arguments!.LogFile is { } path ? new FileLoggerProvider(path) : null;

        // A log file is named only by a start under the user's own account (CR-49), where there
        // is no event log to write to and no console anyone can see.
        builder.Services.AddLogging(logging =>
        {
            Configure(logging);

            if (file is not null)
            {
                logging.AddProvider(file);
            }
        });

        // Answers the SCM when this image is running as a service, and does nothing at all
        // when it is not — which is what makes it runnable by hand.
        builder.Services.AddWindowsService();

        // What the host allows itself for shutdown, and what the service lifetime reports
        // to the SCM as the time it needs. It has to outlast the stop relay; see
        // ChildProcessSupervisor.ShutdownTimeout.
        builder.Services.Configure<HostOptions>(options =>
        {
            options.ShutdownTimeout = ChildProcessSupervisor.ShutdownTimeout;
        });

        builder.Services.AddSingleton(arguments!);
        if (file is not null)
        {
            builder.Services.AddSingleton(file);
        }

        builder.Services.AddHostedService<ChildProcessSupervisor>();

        using var host = builder.Build();

        try
        {
            // Started separately from the wait, rather than through RunAsync, so that a
            // failure to start is distinguishable from a failure later. The only thing
            // that can fail here is the child failing to run, and the SCM needs to be told
            // the service did not start rather than that it started and stopped.
            await host.StartAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "This service did not start.");
            return ServiceHostExitCode.ChildNotStarted;
        }

        // CR-49. Created once the child is up and held until this process ends, so its existence
        // is the answer to "is it running" and Windows withdraws that answer if this host dies.
        // Setting it is the request to stop.
        var created = true;

        using var stop = arguments!.StopEvent is { } name
            ? new EventWaitHandle(false, EventResetMode.ManualReset, name, out created)
            : null;

        if (!created)
        {
            logger.LogError("'{Executable}' is already being supervised by another host.", arguments.ChildExecutablePath);
            await host.StopAsync().ConfigureAwait(false);
            return ServiceHostExitCode.AlreadyRunning;
        }

        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        var waiting = stop is null
            ? null
            : ThreadPool.RegisterWaitForSingleObject(
                stop, (_, _) => lifetime.StopApplication(), null, Timeout.Infinite, executeOnlyOnce: true);

        await host.WaitForShutdownAsync().ConfigureAwait(false);
        waiting?.Unregister(null);

        // Zero unless the supervisor set it because the child died unasked. The exit code
        // is what the SCM sees, and therefore what a configured recovery action reacts to.
        return Environment.ExitCode;
    }

    /// <summary>
    /// The account of what happened, written where a human can find it afterwards.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The Windows event log, because this is a service.</b> It exists before this
    /// process does, survives it, needs no writable directory, no rollover policy and no
    /// path that a service account might not be able to reach — and it is the first place
    /// anyone looks when a service failed at boot. A file sink would need all of those and
    /// would fail exactly when it was needed most.
    /// </para>
    /// <para>
    /// <b>The event source is left at the platform default</b> (".NET Runtime" in the
    /// Application log). A dedicated source would read better, and it would have to be
    /// created by an elevated process before the first write; a service whose own log
    /// source was never registered cannot report that it could not report, which is the
    /// silent-at-boot failure this is here to prevent. If the registration verb (CR-3)
    /// ever creates a source, this is the one line that changes.
    /// </para>
    /// <para>
    /// <b>The console instead, when run by hand.</b> That is not a convenience: without it
    /// none of this behaviour could be observed before the image is registered on a real
    /// machine.
    /// </para>
    /// <para>
    /// No logging product is taken as a dependency. Serilog is the solution's choice
    /// (CR-11) and is deliberately not here — see the project file.
    /// </para>
    /// </remarks>
    private static void Configure(ILoggingBuilder logging)
    {
        logging.SetMinimumLevel(LogLevel.Information);

        if (WindowsServiceHelpers.IsWindowsService())
        {
            // The threshold is stated rather than inherited. The event log sink's own
            // default is stricter than the host's, and a start that was never recorded is
            // the entry a reader most wants when a service is not running and nobody knows
            // whether it ever was.
            logging.AddEventLog(new EventLogSettings
            {
                Filter = (_, level) => level >= LogLevel.Information,
            });
        }
        else
        {
            logging.AddConsole();
        }
    }
}
