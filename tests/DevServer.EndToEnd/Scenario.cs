using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Principal;
using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Core.DependencyInjection;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.RepositoryManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;
using DevServer.Infrastructure.DependencyInjection;
using DevServer.Infrastructure.Discovery;
using DevServer.Packages.Declarations;
using DevServer.Packages.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>The run itself: install, start, use, stop, restart, repair, remove.</summary>
internal class Scenario : IAsyncDisposable
{
    private const string Database = "mariadb";
    private const string Runtime = "php";
    private const string WebServer = "nginx";

    private const string TrustedAddress = "https://www.php.net/";
    private const int CurlCertificateRefused = 60;

    /// <summary>In start order. The web server depends on the runtime, so it is installed after it.</summary>
    private static readonly string[] Packages = [Database, Runtime, WebServer];

    protected readonly RunPaths _paths;
    private readonly ProcessGroup _processes;

    /// <summary>The PHP to use where a run does not name one, or null for the newest.</summary>
    public static string? PhpLine { get; set; }

    protected readonly Report _report;
    protected readonly ServiceProvider _services;
    protected readonly IPackageOperationPlanner _planner;
    protected readonly IPackageOperations _operations;
    protected readonly IServiceOperations _control;
    private readonly Dictionary<string, int> _ports;
    private readonly string _site;
    protected readonly List<ServiceSubject> _installed = [];
    protected readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(60) };

    public Scenario(RunPaths paths, ProcessGroup processes, Report report, Action<IServiceCollection>? replace = null)
    {
        _paths = paths;
        _processes = processes;
        _report = report;
        _services = Compose(paths, replace);
        _planner = _services.GetRequiredService<IPackageOperationPlanner>();
        _operations = _services.GetRequiredService<IPackageOperations>();
        _control = _services.GetRequiredService<IServiceOperations>();
        _ports = Packages.Zip(FreePorts(Packages.Length)).ToDictionary(pair => pair.First, pair => pair.Second);
        _site = Path.Combine(paths.DataDirectory, "site");
    }

    public virtual async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        var registry = _services.GetRequiredService<IServiceRegistry>().GetType();
        Require(_report.Check("services use the production registry", registry == typeof(DevServer.Core.Capabilities.OutsideServiceRegistry), registry.Name));

        await LoadAsync(cancellationToken);
        Site.Write(_site, _ports[Database]);
        _report.Note("ports: " + string.Join(", ", _ports.Select(port => $"{port.Key} {port.Value}")));

        foreach (var package in Packages)
        {
            await InstallAsync(package, cancellationToken);
        }

        await StartAllAsync("start", cancellationToken);

        // A host and a tool for each. Without this, "no process left" could pass by seeing nothing.
        var running = await _processes.RemainingAsync(TimeSpan.Zero);
        _report.Check("their processes are visible to this program", running.Count >= 2 * Packages.Length, ProcessGroup.Describe(running));

        await CheckPageAsync("first page", rows: 1, checkUser: true, cancellationToken);
        await CheckHttpsAsync(cancellationToken);
        await StopAllAsync("stop", cancellationToken);

        await StartAllAsync("restart", cancellationToken);
        await CheckPageAsync("page after restart, first row still there", rows: 2, checkUser: false, cancellationToken);
        await StopAllAsync("stop again", cancellationToken);

        await RepairRuntimeAsync(cancellationToken);
        await StartAllAsync("start after repair", cancellationToken);
        await CheckPageAsync("page after repair", rows: 3, checkUser: false, cancellationToken);
        await StopAllAsync("stop after repair", cancellationToken);
    }

    /// <summary>Removes everything installed, whatever happened before, and checks nothing is left.</summary>
    public virtual async Task CleanUpAsync()
    {
        foreach (var subject in Enumerable.Reverse(_installed))
        {
            var package = subject.Installation.PackageId.Value;

            try
            {
                await RemoveAsync(subject);
            }
            catch (Exception ex)
            {
                _report.Check($"{package}: remove", false, ex.ToString());
            }
        }

        var left = await _processes.RemainingAsync(TimeSpan.FromSeconds(10));
        _report.Check("no process left behind", left.Count == 0, ProcessGroup.Describe(left));
        _processes.Kill(left);
    }

    /// <summary>
    /// Prints the end of every log, before the folders holding them are removed. In a database's
    /// data folder only .err is one; its .log files are binary.
    /// </summary>
    public void PrintLogs()
    {
        foreach (var file in Directory.EnumerateFiles(_paths.DataDirectory, "*.*", SearchOption.AllDirectories)
            .Where(file => Path.GetExtension(file) == ".err" ||
                (Path.GetExtension(file) == ".log" && !file.StartsWith(_paths.PackageDataDirectory, StringComparison.OrdinalIgnoreCase))))
        {
            try
            {
                using var reader = new StreamReader(new FileStream(
                    file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));

                _report.Note($"--- {Path.GetRelativePath(_paths.DataDirectory, file)}");

                foreach (var line in reader.ReadToEnd().Split('\n').TakeLast(15))
                {
                    _report.Note(line.TrimEnd());
                }
            }
            catch (IOException ex)
            {
                _report.Note($"--- {file}: {ex.Message}");
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        await _services.DisposeAsync();

        // The operational store pools its connections, and a pooled one holds the file open.
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }

    /// <summary>The application's composition. Only the approval prompt and PATH are replaced.</summary>
    protected static ServiceProvider Compose(IAppPaths paths, Action<IServiceCollection>? replace)
    {
        var services = new ServiceCollection();

        services.AddSingleton(paths);
        services.AddSingleton<IApprovalService, ApproveEverything>();
        services.AddSingleton<IUserPathRegistry, UntouchedUserPath>();
        services.AddSingleton<IMachinePathRegistry, UntouchedMachinePath>();
        services.AddSingleton<ICertificateTrust, UntouchedTrust>();
        services.AddSingleton<IWindowsServices, NoWindowsServices>();
        replace?.Invoke(services);

        services.AddInfrastructure();
        services.AddPackageDefinitions();
        services.AddModules();

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        });
    }

    /// <summary>What the application does at startup before its first screen.</summary>
    protected async Task LoadAsync(CancellationToken cancellationToken)
    {
        var catalog = await LoadAsync(_services, cancellationToken);
        Require(_report.Check("the shipped catalogue loads", catalog.Problems.Count == 0, Describe(catalog.Problems)));
    }

    /// <summary>What a process of this application does before anything else.</summary>
    protected static async Task<PackageCatalog> LoadAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await services.GetRequiredService<IApplicationSettingsService>().LoadAsync(cancellationToken);
        await services.GetRequiredService<IOperationalStore>().InitializeAsync(cancellationToken);

        var catalog = PackageCatalog.Load(await services.GetRequiredService<IDeclarationSource>().ReadAllAsync(cancellationToken));
        services.GetRequiredService<PackageCatalogProvider>().Set(catalog);

        return catalog;
    }

    /// <summary>Installs the newest version, or the newest one that starts with <paramref name="branch"/>.</summary>
    protected async Task<ServiceSubject> InstallAsync(
        string package,
        CancellationToken cancellationToken,
        string branch = "",
        IReadOnlyDictionary<string, string>? changed = null,
        bool hasService = true)
    {
        if (package == Runtime && branch.Length == 0 && PhpLine is { } line)
        {
            branch = line;
        }

        var id = Id(package);
        var listing = await _services.GetRequiredService<IRepositoryOperations>().VersionsAsync(id, cancellationToken);

        // Listed newest first.
        var version = listing.Versions
            .FirstOrDefault(entry => entry.Version.StartsWith(branch, StringComparison.Ordinal) && entry.Availability is VersionAvailability.Obtainable or VersionAvailability.Cached)
            ?.Version;

        if (version is null)
        {
            _report.Check($"{package}: an installable version is listed", false, Describe(listing.Problems));
            throw new CannotContinueException();
        }

        var dependencies = await _operations.VerifyOwnDependenciesAsync(id, cancellationToken);
        Require(dependencies.Value is { IsSatisfied: true } ||
            _report.Check($"{package}: dependencies are met", false, Describe(dependencies.Problems)));

        var values = Values(package, PackageOperation.Install, out var needsDataDirectory);

        foreach (var (name, value) in changed ?? new Dictionary<string, string>())
        {
            values[name] = value;
        }

        var plan = _planner.PlanInstall(new InstallPlanRequest
        {
            PackageId = id,
            Version = version,
            PackagesRoot = _paths.PackagesDirectory,
            SharedProgramsRoot = _paths.SharedProgramsDirectory,
            SuppliedValues = values,
            DataDirectory = needsDataDirectory ? Path.Combine(_paths.PackageDataDirectory, package, version) : null,
        });

        if (plan.Value is not { } request)
        {
            _report.Check($"{package} {version}: install", false, Describe(plan.Problems));
            throw new CannotContinueException();
        }

        var clock = Stopwatch.StartNew();
        var result = await _operations.InstallAsync(request, new DownloadProgress(_report, package), cancellationToken);

        // Recorded before anything can throw, so that it is always removed.
        var subject = result.Record is { } record
            ? new ServiceSubject { Installation = record, ConfigurationValues = request.ConfigurationDefaults }
            : null;

        if (subject is not null)
        {
            _installed.Add(subject);
        }

        cancellationToken.ThrowIfCancellationRequested();

        Require(_report.Check(
            $"{package} {version}: install",
            result.Result.Status == OperationStatus.Succeeded && subject is not null,
            $"{Seconds(clock)}{(subject is null ? "" : result.FromCache ? ", from the cache" : ", downloaded")} {Describe(result.Result.Problems)}"));

        if (!hasService)
        {
            return subject!;
        }

        var status = await _control.StatusAsync(subject!, cancellationToken);
        Require(_report.Check(
            $"{package}: registered",
            status.IsRegistered && status.State == ServiceRunState.Stopped,
            $"{status.Name.Value} {status.State}"));

        return subject!;
    }

    private async Task StartAllAsync(string stage, CancellationToken cancellationToken)
    {
        foreach (var subject in _installed)
        {
            var clock = Stopwatch.StartNew();
            var status = await _control.StartAsync(
                new ServiceStartRequest { Subject = subject, RequestedBy = ServiceRequester.Person },
                cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            Require(_report.Check(
                $"{stage}: {subject.Installation.PackageId.Value}",
                status.State == ServiceRunState.Running && status.Problems.Count == 0,
                $"{status.State} in {Seconds(clock)} {Describe(status.Problems)}"));
        }
    }

    private async Task StopAllAsync(string stage, CancellationToken cancellationToken)
    {
        var stopped = true;

        foreach (var subject in Enumerable.Reverse(_installed))
        {
            var clock = Stopwatch.StartNew();
            var status = await _control.StopAsync(subject, cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            stopped &= _report.Check(
                $"{stage}: {subject.Installation.PackageId.Value}",
                status.State == ServiceRunState.Stopped && status.Problems.Count == 0,
                $"{status.State} in {Seconds(clock)} {Describe(status.Problems)}");
        }

        var left = await _processes.RemainingAsync(TimeSpan.FromSeconds(10));
        Require(_report.Check($"{stage}: their processes ended", left.Count == 0, ProcessGroup.Describe(left)) && stopped);
    }

    private async Task CheckPageAsync(string name, int rows, bool checkUser, CancellationToken cancellationToken)
    {
        var page = await GetJsonAsync(name, "", cancellationToken);
        var php = page.GetProperty("php").GetString();
        var database = page.GetProperty("database").GetString() ?? "";
        var written = page.GetProperty("rows").GetInt32();

        _report.Check(
            name,
            written == rows && php == VersionOf(Runtime) && page.GetProperty("missing").GetString() == "" && database.StartsWith(VersionOf(Database), StringComparison.Ordinal),
            $"200, PHP {php}, {database}, rows {written} (expected {rows}), missing: {page.GetProperty("missing").GetString()}");

        if (!checkUser)
        {
            return;
        }

        using var identity = WindowsIdentity.GetCurrent();
        var user = page.GetProperty("user").GetString();

        // The SID identifies a person, so it is compared and not printed.
        _report.Check(
            "PHP runs as the current user, not SYSTEM",
            user == identity.User?.Value && !identity.IsSystem,
            user == identity.User?.Value ? identity.IsSystem ? "this program itself runs as SYSTEM" : "same SID" :
            user == "S-1-5-18" ? "SYSTEM" : "a different user, or none reported");
    }

    private async Task CheckHttpsAsync(CancellationToken cancellationToken)
    {
        const string trusted = "HTTPS from PHP opens a trusted site";
        const string untrusted = "HTTPS from PHP refuses an untrusted certificate";

        var good = await OpenFromPhpAsync(trusted, TrustedAddress, cancellationToken);

        if (!good.Opened && await IsUnreachableAsync(cancellationToken))
        {
            _report.Skip(trusted, $"{TrustedAddress} cannot be reached from this machine either");
        }
        else
        {
            _report.Check(trusted, good.Opened, $"{TrustedAddress} {good.Detail}");
        }

        // Served from here, so this half needs no network. The error must name the certificate:
        // any other failure would say nothing about whether PHP checks it.
        using var server = new UntrustedHttpsServer();
        var bad = await OpenFromPhpAsync(untrusted, server.Address, cancellationToken);
        _report.Check(untrusted, bad.Refused, $"self-signed, {bad.Detail}");
    }

    private async Task<(bool Opened, bool Refused, string Detail)> OpenFromPhpAsync(
        string name,
        string address,
        CancellationToken cancellationToken)
    {
        var answer = await GetJsonAsync(name, "https.php?url=" + Uri.EscapeDataString(address), cancellationToken);
        var curl = answer.GetProperty("curl").GetInt32();
        var stream = answer.GetProperty("stream").GetBoolean();
        var streamText = answer.GetProperty("streamText").GetString() ?? "";
        var streamRefused = !stream && streamText.Contains("certificate verify failed", StringComparison.OrdinalIgnoreCase);

        var detail = $"curl {(curl == 0 ? "ok" : $"error {curl}: {answer.GetProperty("curlText").GetString()}")}; " +
            $"streams {(stream ? "ok" : streamRefused ? "certificate verify failed" : streamText)}";

        return (curl == 0 && stream, curl == CurlCertificateRefused && streamRefused, detail);
    }

    /// <summary>Whether this program cannot open the trusted site either, which makes it the network and not PHP.</summary>
    private async Task<bool> IsUnreachableAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, TrustedAddress);
            using var response = await _http.SendAsync(request, cancellationToken);
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException ||
            (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return true;
        }
    }

    private async Task<JsonElement> GetJsonAsync(string name, string page, CancellationToken cancellationToken)
    {
        string detail;

        try
        {
            using var response = await _http.GetAsync($"http://127.0.0.1:{_ports[WebServer]}/{page}", cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (response.StatusCode == HttpStatusCode.OK && TryParse(body) is { } json)
            {
                return json;
            }

            detail = $"{(int)response.StatusCode} {body[..Math.Min(body.Length, 400)]}";
        }
        catch (Exception ex) when (ex is HttpRequestException ||
            (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            detail = ex.Message;
        }

        _report.Check(name, false, detail);
        throw new CannotContinueException();
    }

    /// <summary>Deletes two files the page cannot work without, then repairs.</summary>
    private async Task RepairRuntimeAsync(CancellationToken cancellationToken)
    {
        var subject = _installed.Single(entry => entry.Installation.PackageId.Value == Runtime);
        var root = subject.Installation.InstallRoot;
        string[] damaged = [Path.Combine(root, "php-cgi.exe"), Path.Combine(root, "ext", "php_pdo_mysql.dll")];

        foreach (var file in damaged)
        {
            if (!File.Exists(file))
            {
                _report.Check($"repair: {Runtime}", false, $"{file} was not there to begin with");
                throw new CannotContinueException();
            }

            File.Delete(file);
        }

        var plan = _planner.PlanRepair(new RepairPlanRequest
        {
            InstallationRecord = subject.Installation,
            SuppliedValues = Values(Runtime, PackageOperation.Repair, out _),
        });

        if (plan.Value is not { } request)
        {
            _report.Check($"repair: {Runtime}", false, Describe(plan.Problems));
            throw new CannotContinueException();
        }

        var clock = Stopwatch.StartNew();
        var result = await _operations.RepairAsync(request, cancellationToken);
        var status = await _control.StatusAsync(subject, cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        Require(_report.Check(
            $"repair: {Runtime}",
            result.IsVerified && result.Result.Problems.Count == 0 && damaged.All(File.Exists) && status.IsRegistered,
            $"{damaged.Count(File.Exists)} of {damaged.Length} deleted files are back in {Seconds(clock)}, " +
            $"{(status.IsRegistered ? "registered" : "not registered")} {Describe(result.Result.Problems)}"));
    }

    /// <summary>What a command answers in the terminal of a Project.</summary>
    protected async Task<string> TypeAsync(ProjectId project, string command, CancellationToken cancellationToken)
    {
        var tools = (await _services.GetRequiredService<IProjectTools>().ForAsync(project, cancellationToken)).Value!;
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            Arguments = $"/D /C {command}",
            WorkingDirectory = tools.Location,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
        };

        start.Environment["PATH"] = string.Join(
            Path.PathSeparator, tools.Tools.Select(tool => tool.Directory).Append(Environment.GetEnvironmentVariable("PATH")));

        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return (output + await error).Trim();
    }

    protected async Task<(int Status, string Body)> GetAsync(Uri address, CancellationToken cancellationToken)
    {
        try
        {
            using var answer = await _http.GetAsync(address, cancellationToken);
            return ((int)answer.StatusCode, await answer.Content.ReadAsStringAsync(cancellationToken));
        }
        catch (HttpRequestException ex)
        {
            return (0, ex.Message);
        }
    }

    protected static async Task<bool> WaitAsync(Func<Task<bool>> condition, int seconds)
    {
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < TimeSpan.FromSeconds(seconds);)
        {
            if (await condition())
            {
                return true;
            }

            await Task.Delay(200);
        }

        return false;
    }

    protected async Task RemoveAsync(ServiceSubject subject)
    {
        var installation = subject.Installation;
        var package = installation.PackageId.Value;

        // Already stopped unless the run was cut short.
        if ((await _control.StatusAsync(subject)).IsRunning)
        {
            await _control.StopAsync(subject);
        }

        var plan = _planner.PlanRemoval(new RemovalPlanRequest
        {
            InstallationRecord = installation,
            SuppliedValues = Values(package, PackageOperation.Remove, out _),
        });

        if (plan.Value is not { } request)
        {
            _report.Check($"{package}: remove", false, Describe(plan.Problems));
            return;
        }

        var result = await _operations.RemoveAsync(request);
        var folder = Directory.Exists(installation.InstallRoot);
        var registered = (await _control.StatusAsync(subject)).IsRegistered;
        var recorded = (await _services.GetRequiredService<IVersionManager>().InstalledAsync(installation.PackageId))
            .Where(record => record.Version == installation.Version).ToArray();

        _report.Check(
            $"{package}: remove",
            result.Result.Status == OperationStatus.Succeeded && !folder && !registered && recorded.Length == 0,
            $"{(folder ? "install folder still there" : "no install folder")}, " +
            $"{(registered ? "still registered" : "no registration")}, " +
            $"{(recorded.Length > 0 ? "still recorded" : "no record")} {Describe(result.Result.Problems)}");
    }

    private Dictionary<string, string> Values(string package, PackageOperation operation, out bool needsDataDirectory)
    {
        needsDataDirectory = false;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        // An operation the package does not declare, which removal usually is not, needs nothing.
        if (_planner.RequiredValues(Id(package), operation).Value is not { } required)
        {
            return values;
        }

        needsDataDirectory = required.RequiresDataDirectory;

        foreach (var value in required.Values)
        {
            values[value.Name] = value.Name switch
            {
                "port" => _ports.TryGetValue(package, out var port) ? port.ToString() : value.DefaultValue!,
                "documentRoot" => _site,
                "runtimeAddress" => $"127.0.0.1:{_ports[Runtime]}",
                _ => value.DefaultValue ??
                    throw new InvalidOperationException($"{package} now asks for '{value.Name}', which this program does not know how to answer."),
            };
        }

        return values;
    }

    private string VersionOf(string package) =>
        _installed.Single(entry => entry.Installation.PackageId.Value == package).Installation.Version;

    /// <summary>
    /// Ports free right now. All held at once, so they differ, then released for the services. The one
    /// HTTPS would take beside each is tried too: Windows keeps blocks of ports back, and refuses them.
    /// </summary>
    protected static int[] FreePorts(int count)
    {
        const int ToHttps = 443 - 80;
        var listeners = new List<TcpListener>();
        var ports = new List<int>();

        try
        {
            while (ports.Count < count)
            {
                var port = Listen(0);

                try
                {
                    Listen(port + ToHttps);
                    ports.Add(port);
                }
                catch (Exception ex) when (ex is SocketException or ArgumentOutOfRangeException)
                {
                }
            }

            return [.. ports];

            int Listen(int wanted)
            {
                var listener = new TcpListener(IPAddress.Loopback, wanted);
                listeners.Add(listener);
                listener.Start();
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            }
        }
        finally
        {
            foreach (var listener in listeners)
            {
                listener.Dispose();
            }
        }
    }

    private static JsonElement? TryParse(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    protected static void Require(bool passed)
    {
        if (!passed)
        {
            throw new CannotContinueException();
        }
    }

    protected static PackageId Id(string value) =>
        PackageId.TryCreate(value, out var id) ? id.Value : throw new ArgumentException(value);

    protected static string Seconds(Stopwatch clock) => $"{clock.Elapsed.TotalSeconds:F1} s";

    protected static string Describe(IEnumerable<Problem> problems) =>
        string.Join("; ", problems.Select(problem => $"{problem.Code} {problem.Component} {problem.Detail}".Trim()));

    /// <summary>A line per quarter downloaded, so a slow network does not look like a hang.</summary>
    protected sealed class DownloadProgress(Report report, string package) : IProgress<RetrievalProgress>
    {
        private long _quarter;

        public void Report(RetrievalProgress value)
        {
            if (value.Verifying || value.TotalBytes is not > 0)
            {
                return;
            }

            var quarter = value.BytesReceived * 4 / value.TotalBytes.Value;

            if (quarter > _quarter)
            {
                _quarter = quarter;
                report.Note($"{package}: {quarter * 25}% of {value.TotalBytes.Value / 1_000_000.0:F0} MB");
            }
        }
    }
}
