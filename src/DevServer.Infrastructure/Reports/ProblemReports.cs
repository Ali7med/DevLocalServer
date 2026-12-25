using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Storage;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Reports;

/// <inheritdoc />
/// <remarks>
/// Written in English whatever the language of the application: it is read by who helps, and the codes and logs in it
/// are English already.
/// </remarks>
internal sealed class ProblemReports : IProblemReports
{
    internal const string SummaryName = "report.txt";

    internal const int LinesOfALog = 100;

    /// <summary>One request can be a megabyte in one line.</summary>
    internal const int LettersOfALine = 2000;

    private const int MostLogs = 40;

    private const int MostOperations = 50;

    /// <summary>A settings file is small. Something else that has its name is not read whole.</summary>
    private const int MostSettings = 256 * 1024;

    private readonly IAppPaths _paths;
    private readonly IInstalledPackageStore _installed;
    private readonly IPackageConfigurationStore _configuration;
    private readonly IDeclaredValueSource _values;
    private readonly IServiceEndpointSource _endpoints;
    private readonly IServiceRegistry _services;
    private readonly IProjectStore _projects;
    private readonly IProjectTypeSource _types;
    private readonly IOperationHistory _operations;
    private readonly IDiagnosticsHistory _diagnostics;
    private readonly ILogFiles _logs;
    private readonly IClock _clock;
    private readonly ILogger<ProblemReports> _log;

    public ProblemReports(
        IAppPaths paths,
        IInstalledPackageStore installed,
        IPackageConfigurationStore configuration,
        IDeclaredValueSource values,
        IServiceEndpointSource endpoints,
        IServiceRegistry services,
        IProjectStore projects,
        IProjectTypeSource types,
        IOperationHistory operations,
        IDiagnosticsHistory diagnostics,
        ILogFiles logs,
        IClock clock,
        ILogger<ProblemReports> log)
    {
        _paths = paths;
        _installed = installed;
        _configuration = configuration;
        _values = values;
        _endpoints = endpoints;
        _services = services;
        _projects = projects;
        _types = types;
        _operations = operations;
        _diagnostics = diagnostics;
        _logs = logs;
        _clock = clock;
        _log = log;
    }

    /// <inheritdoc />
    public Task<ProblemReport> CollectAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => CollectHereAsync(cancellationToken), cancellationToken);

    /// <inheritdoc />
    public async Task<OperationResult<string>> SaveAsync(
        ProblemReport report, string folder, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);

        var path = Path.Combine(
            folder, string.Create(CultureInfo.InvariantCulture, $"DevServer-report-{report.At.ToLocalTime():yyyy-MM-dd-HHmmss}.zip"));

        try
        {
            using var content = new MemoryStream();

            using (var zip = new ZipArchive(content, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var part in report.Parts)
                {
                    using var entry = zip.CreateEntry(part.Name).Open();
                    entry.Write(Encoding.UTF8.GetBytes(part.Text));
                }
            }

            await WholeFile.WriteAsync(path, content.ToArray(), cancellationToken).ConfigureAwait(false);

            return OperationResult<string>.Success(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "The problem report could not be saved in {Folder}", folder);

            return OperationResult<string>.Failure(Problem.Error(ProblemCodes.ReportNotSaved, detail: ex.Message));
        }
    }

    private async Task<ProblemReport> CollectHereAsync(CancellationToken cancellationToken)
    {
        var installed = new List<(InstallationRecord Record, IReadOnlyDictionary<string, string> Values)>();
        var secrets = new List<string>();

        foreach (var record in await _installed.GetAllAsync(cancellationToken).ConfigureAwait(false))
        {
            var read = await _configuration
                .ReadAsync(record.PackageId, record.Version, record.InstallRoot, cancellationToken)
                .ConfigureAwait(false);
            var values = read.Value?.Values ?? new Dictionary<string, string>();

            installed.Add((record, values));
            secrets.AddRange(_values.Secrets(record.PackageId).Select(name => values.GetValueOrDefault(name, string.Empty)));
        }

        secrets.AddRange(await SecretsOfProjectsAsync(cancellationToken).ConfigureAwait(false));

        // Of everything that follows, so that nothing can be added later and forgotten here.
        var cleaner = new ReportCleaner(
            secrets,
            [Environment.UserName, Path.GetFileName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))],
            Environment.MachineName);
        var at = _clock.UtcNow;
        var parts = new List<ProblemReportPart>
        {
            Part(SummaryName, await SummaryAsync(at, installed, cancellationToken).ConfigureAwait(false), cleaner),
        };

        foreach (var (name, path) in await LogsAsync([.. installed.Select(entry => entry.Record)], cancellationToken).ConfigureAwait(false))
        {
            if (await _logs.ReadAsync(path, 0, cancellationToken).ConfigureAwait(false) is { Lines.Count: > 0 } tail)
            {
                parts.Add(Part($"logs/{name}.txt", tail.Lines.TakeLast(LinesOfALog), cleaner));
            }
        }

        return new ProblemReport(at, parts);
    }

    /// <summary>Cleaned before it is made shorter: what is cut off could be the half that shows it is a secret.</summary>
    private static ProblemReportPart Part(string name, IEnumerable<string> lines, ReportCleaner cleaner) => new(
        cleaner.Clean(name),
        string.Join(
            Environment.NewLine,
            cleaner
                .Clean(lines.Select(line => line.Length > LettersOfALine * 4 ? line[..(LettersOfALine * 4)] : line))
                .Select(line => line.Length > LettersOfALine ? line[..LettersOfALine] + " ..." : line)) + Environment.NewLine);

    private async Task<IReadOnlyList<string>> SummaryAsync(
        DateTimeOffset at,
        IReadOnlyList<(InstallationRecord Record, IReadOnlyDictionary<string, string> Values)> installed,
        CancellationToken cancellationToken)
    {
        var version = (Assembly.GetEntryAssembly() ?? typeof(ProblemReports).Assembly).GetName().Version;
        var lines = new List<string>
        {
            "DevServer problem report",
            Text($"Made:      {at:u}"),
            Text($"DevServer: {version?.ToString(3)}"),
            Text($"Windows:   {RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture}"),
            Text($".NET:      {RuntimeInformation.FrameworkDescription}"),
            Text($"Language:  {CultureInfo.CurrentUICulture.Name}, region {CultureInfo.CurrentCulture.Name}"),
            Text($"Data:      {_paths.DataDirectory}"),
            string.Empty,
            "Installed packages",
        };

        foreach (var (record, values) in installed.OrderBy(entry => entry.Record.PackageId.Value, StringComparer.Ordinal))
        {
            var ports = string.Join(", ", _endpoints.Endpoints(record.PackageId, values).Select(endpoint => endpoint.Port));
            var state = _services.Query(ServiceName.Derive(record.PackageId, record.Version)) is { IsRegistered: true } entry
                ? entry.State.ToString()
                : "no service";

            lines.Add(Text($"  {record.PackageId.Value} {record.Version} | port {(ports.Length > 0 ? ports : "-")} | {state} | {record.InstallRoot}"));
        }

        None(lines, installed.Count);
        lines.AddRange([string.Empty, "Last operations, newest first"]);

        var operations = await _operations
            .QueryAsync(new OperationHistoryQuery { Limit = MostOperations }, cancellationToken)
            .ConfigureAwait(false);

        foreach (var entry in operations.Value ?? [])
        {
            lines.Add(Text(
                $"  {entry.StartedAt:u} | {entry.Operation} {entry.PackageId.Value} {entry.Version} | {entry.Outcome} | {entry.ProblemCode ?? "-"} | steps {entry.StepsCompleted}/{entry.StepsTotal}"));
        }

        Unread(lines, operations);
        None(lines, operations.Value?.Count ?? 1);

        var runs = await _diagnostics.QueryAsync(new DiagnosticsHistoryQuery { Take = 1 }, cancellationToken).ConfigureAwait(false);
        var run = runs.Value?.FirstOrDefault();
        lines.AddRange([string.Empty, run is null ? "Diagnostics" : Text($"Diagnostics of {run.CompletedAt:u}")]);

        foreach (var finding in run?.Findings ?? [])
        {
            lines.Add(Text($"  {finding.Severity} | {finding.Category} | {finding.Code} | {finding.Component} | {finding.Detail ?? "-"}"));
        }

        foreach (var category in run?.NotAssessed ?? [])
        {
            lines.Add(Text($"  not checked | {category.Category} | {category.ReasonCode}"));
        }

        Unread(lines, runs);
        None(lines, (run?.Findings.Count ?? 0) + (run?.NotAssessed.Count ?? 0));

        return lines;
    }

    private static void None(List<string> lines, int count)
    {
        if (count == 0)
        {
            lines.Add("  none");
        }
    }

    private static void Unread(List<string> lines, OperationResult read)
    {
        if (!read.IsSuccess)
        {
            lines.Add(Text($"  could not be read: {string.Join(", ", read.Problems.Select(problem => problem.Code))}"));
        }
    }

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    /// <summary>This application's own, those of each installation, and those of the commands that run with projects.</summary>
    private async Task<IReadOnlyList<(string Name, string Path)>> LogsAsync(
        IReadOnlyList<InstallationRecord> installed, CancellationToken cancellationToken)
    {
        var found = new List<(string Name, string Path)>();

        if (await _logs.OwnAsync(cancellationToken).ConfigureAwait(false) is { } own)
        {
            found.Add(("devserver", own.Path));
        }

        foreach (var record in installed)
        {
            found.AddRange((await _logs.OfAsync(record, cancellationToken).ConfigureAwait(false))
                .Select(log => ($"{record.PackageId.Value}-{record.Version}-{log.Kind.ToString().ToLowerInvariant()}", log.Path)));
        }

        try
        {
            found.AddRange(new DirectoryInfo(Path.Combine(_paths.LogDirectory, "services"))
                .EnumerateFiles("*.log")
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .Select(file => (Path.GetFileNameWithoutExtension(file.Name), file.FullName)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // There is no such folder before the first server has run.
            _log.LogDebug(ex, "The logs of services could not be listed");
        }

        // A name twice would be two files of one name in the zip.
        return
        [
            .. found
                .DistinctBy(log => log.Path, StringComparer.OrdinalIgnoreCase)
                .Take(MostLogs)
                .GroupBy(log => log.Name, StringComparer.OrdinalIgnoreCase)
                .SelectMany(same => same.Select((log, index) => (index == 0 ? log.Name : $"{log.Name}-{index + 1}", log.Path))),
        ];
    }

    /// <summary>
    /// What the projects' settings files hold. They are not part of a report, and a program that writes its
    /// settings into its log would carry them into it.
    /// </summary>
    private async Task<IReadOnlyList<string>> SecretsOfProjectsAsync(CancellationToken cancellationToken)
    {
        var secrets = new List<string>();
        var types = (await _types.ReadAsync(cancellationToken).ConfigureAwait(false)).Value ?? [];

        foreach (var project in await _projects.GetAllAsync(cancellationToken).ConfigureAwait(false))
        {
            var declared = types.FirstOrDefault(type => type.Type == project.Type)?.Settings?.File;

            try
            {
                var files = Directory.EnumerateFiles(project.Location, ".env*");

                if (declared is not null && File.Exists(Path.Combine(project.Location, declared)))
                {
                    files = files.Append(Path.Combine(project.Location, declared));
                }

                foreach (var file in files.Distinct(StringComparer.OrdinalIgnoreCase).Where(file => new FileInfo(file).Length <= MostSettings))
                {
                    secrets.AddRange(ReportCleaner.SecretsIn(await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false)));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.LogDebug(ex, "The settings in {Folder} could not be looked at", project.Location);
            }
        }

        return secrets;
    }
}
