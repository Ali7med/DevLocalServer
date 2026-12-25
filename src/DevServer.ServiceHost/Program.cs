using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DevServer.ServiceHost;

/// <summary>
/// The entry point: read the arguments, build a host, run the child under it.
/// </summary>
/// <remarks>
/// <para>
/// CR-34. This image runs somebody else's executable as a child, so every controllable tool in the
/// catalog is started in one shape — Apache the same way as nginx — and no workflow above ever
/// learns they differ. Nothing here may vary per tool; the moment it does, "this one is like that
/// and that one is like this" has re-entered the solution by the route CR-34 closed.
/// </para>
/// <para>
/// <b>The host is built with the framework's defaults switched off, on purpose.</b> The
/// default builder adds <c>appsettings.json</c>, environment variables and command-line
/// configuration providers. Any one of them would mean this process could be aimed
/// somewhere else by something other than its arguments — a file beside the
/// executable, or a variable in the environment — and the whole
/// argument for a host with no configuration surface (see <see cref="ServiceHostArguments"/>)
/// would be false while continuing to be written down. Off is not a preference here; it is
/// the property.
/// </para>
/// <para>
/// <b>No network client, ever.</b> The same rule as <c>DevServer.Elevation</c> and for the
/// same reason: it downloads nothing and resolves nothing.
/// </para>
/// </remarks>
internal static class Program
{
    /// <summary>
    /// The category the entry point logs under. Everything else logs under its own type;
    /// this exists because the failures below happen before there is a type to log from.
    /// </summary>
    private const string EntryPointCategory = "DevServer.ServiceHost";

    /// <summary>Kept here so that nothing closes it while this process runs.</summary>
    private static EventWaitHandle? _stop;

    private static async Task<int> Main(string[] args)
    {
        // Built before the host, because the first thing that can go wrong goes wrong
        // before a host can be built — and a start that fails with nothing written anywhere
        // is undiagnosable. That is the whole reason this exists twice.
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

        // Started by the application it has no console anyone can see, so it is given a file.
        builder.Services.AddLogging(logging =>
        {
            Configure(logging);

            if (file is not null)
            {
                logging.AddProvider(file);
            }
        });

        // What the host allows itself for shutdown. It has to outlast the stop relay; see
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
            // that can fail here is the child failing to run, and the application needs to be
            // told the service did not start rather than that it started and stopped.
            await host.StartAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "This service did not start.");
            return ServiceHostExitCode.ChildNotStarted;
        }

        // CR-49. Created once the child is up and held until this process ends, so its existence
        // is the answer to "is it running" and Windows withdraws that answer if this host dies.
        // Setting it is the request to stop. Never closed here: Windows does that when this process
        // is gone, and not a moment before, so that "stopped" is said of nothing that still runs.
        var created = true;

        var stop = _stop = arguments!.StopEvent is { } name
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

        // Zero unless the supervisor set it because the child died unasked.
        return Environment.ExitCode;
    }

    /// <summary>
    /// The account of what happened. The log file says it too when the application started this.
    /// </summary>
    /// <remarks>
    /// The console is for a run by hand, without which none of this behaviour could be watched. No
    /// logging product is taken as a dependency: Serilog is the solution's choice (CR-11) and is
    /// deliberately not here, because it would be a configuration file as well.
    /// </remarks>
    private static void Configure(ILoggingBuilder logging)
    {
        logging.SetMinimumLevel(LogLevel.Information);

        logging.AddConsole();
    }
}
