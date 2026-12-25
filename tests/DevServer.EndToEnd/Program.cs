using System.Diagnostics;
using System.Runtime.InteropServices;
using DevServer.EndToEnd;
using DevServer.EndToEnd.Windowed;
using Serilog;

const int Usage = 2;
const int Interrupted = 130;

if (RunOptions.Parse(args, out var error) is not { } options)
{
    Console.Error.WriteLine(error);
    Console.Error.WriteLine(RunOptions.Usage);
    return Usage;
}

RunFolder folder;

try
{
    folder = RunFolder.Create(options.Root);
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(ex.Message);
    return Usage;
}

var report = new Report();
var clock = Stopwatch.StartNew();
using var interrupt = new CancellationTokenSource();

// Every time, not only the first: ending the program here would skip the cleanup below.
Console.CancelKeyPress += (_, pressed) =>
{
    pressed.Cancel = true;
    interrupt.Cancel();
};

// Kept, because with --window the application puts a log of its own in its place and closes only that.
Serilog.Core.Logger? log = null;

StandardHandles.HideFromChildren();
report.Note($"folder: {folder.Path}");

try
{
    var processes = ProcessGroup.Enter();
    var paths = new RunPaths(folder.Path, options.Cache);
    paths.EnsureDirectories();

    Log.Logger = log = new LoggerConfiguration()
        .MinimumLevel.Debug()
        .WriteTo.File(Path.Combine(paths.LogDirectory, "application.log"))
        .CreateLogger();

    Scenario.PhpLine = options.Php;

    await using Scenario run = options switch
    {
        { NewProjects: { } database } => new NewProjectScenario(paths, processes, report, database),
        { Rust: { } database } => new RustScenario(paths, processes, report, database),
        { Blueprint: true } => new BlueprintScenario(paths, processes, report),
        { Data: true } => new DataServersScenario(paths, processes, report),
        { Storage: true } => new SearchAndFilesScenario(paths, processes, report),
        { Dumps: true } => new DumpsScenario(paths, processes, report),
        { Share: true } => new ShareScenario(paths, processes, report),
        { Mcp: true } => new McpScenario(paths, processes, report, folder.Path),
        { Apps: true } => new AppsScenario(paths, processes, report),
        { Update: true } => new UpdateScenario(paths, processes, report),
        { Fixes: true } => new FixesScenario(paths, processes, report),
        { Making: true } => new MakingScenario(paths, processes, report),
        { Prepare: true } => new PrepareScenario(paths, processes, report, folder.Path),
        { Check: true } => new SiteCheckScenario(paths, processes, report),
        { Window: true } => new WindowScenario(paths, processes, report, folder.Path),
        { Import: { } original } => new ImportScenario(paths, processes, report, original),
        { Databases: true } => new DatabasesScenario(paths, processes, report),
        { Mongo: true } => new MongoScenario(paths, processes, report),
        { Connections: { } database } => new ConnectionsScenario(paths, processes, report, database),
        { Rescue: { } database } => new RescueScenario(paths, processes, report, database),
        { SqlServer: true } => new OutsideServerScenario(paths, processes, report, withLaravel: false),
        { SqlServerLaravel: true } => new OutsideServerScenario(paths, processes, report, withLaravel: true),
        { DatabaseFiles: true } => new DatabaseFilesScenario(paths, processes, report),
        { Sites: true } => new SitesScenario(paths, processes, report),
        _ => new Scenario(paths, processes, report),
    };

    try
    {
        await run.ExecuteAsync(interrupt.Token);
    }
    catch (OperationCanceledException) when (interrupt.IsCancellationRequested)
    {
        report.Note("interrupted; cleaning up");
    }
    catch (CannotContinueException)
    {
        report.Note("stopping here; the remaining checks need the one that failed");
    }
    catch (Exception ex)
    {
        report.Check("run without an unexpected error", false, ex.ToString());
    }
    finally
    {
        if (report.Failed > 0)
        {
            run.PrintLogs();
        }

        await run.CleanUpAsync();
    }
}
catch (Exception ex)
{
    report.Check("run without an unexpected error", false, ex.ToString());
}
finally
{
    await Log.CloseAndFlushAsync();
    log?.Dispose();

    if (options.Keep)
    {
        folder.Release();
        report.Note($"kept: {folder.Path}");
    }
    else
    {
        var refusal = await folder.DeleteAsync();
        report.Check("the run's folder is deleted", refusal is null, refusal ?? folder.Path);
    }
}

var outcome = interrupt.IsCancellationRequested ? "INTERRUPTED" : report.Failed > 0 ? "FAILED" : "PASSED";
Console.WriteLine($"{outcome}: {report.Passed} passed, {report.Failed} failed, {report.Skipped} skipped in {clock.Elapsed.TotalSeconds:F0} s");

return report.Failed > 0 ? 1 : interrupt.IsCancellationRequested ? Interrupted : 0;

/// <summary>
/// Gives child processes no output of ours to inherit, which is what they get from the real
/// application: it has no console. Otherwise the service hosts would write into this report.
/// </summary>
internal static class StandardHandles
{
    public static void HideFromChildren()
    {
        // Opened first, so this process keeps writing to the handles it already holds.
        Console.Out.Flush();
        Console.Error.Flush();

        foreach (var handle in new[] { -10, -11, -12 })
        {
            SetStdHandle(handle, IntPtr.Zero);
        }
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetStdHandle(int which, IntPtr handle);
}
