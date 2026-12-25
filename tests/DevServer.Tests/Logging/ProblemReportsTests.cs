using System.IO.Compression;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.HealthManager;
using DevServer.Core.Results;
using DevServer.Infrastructure.Logging;
using DevServer.Infrastructure.Reports;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Logging;

/// <summary>What a user hands to somebody who helps, over real files.</summary>
public sealed class ProblemReportsTests : IDisposable
{
    private const string Key = "KeyOfTheSearchServer";

    private static readonly PackageId Web = PackageId.TryCreate("web", out var id) ? id.Value : default;

    private readonly TemporaryDirectory _directory = new();
    private readonly TestAppPaths _paths;
    private readonly FakeInstalledPackageStore _installed = new();
    private readonly FakePackageConfigurationStore _configuration = new();
    private readonly FakeServiceRegistry _services = new();
    private readonly FakeProjectStore _projects = new();
    private readonly FakeOperationHistory _operations = new();
    private readonly FakeDiagnosticsHistory _diagnostics = new();

    public ProblemReportsTests()
    {
        _paths = new TestAppPaths(_directory);
        _paths.EnsureDirectories();

        var root = Path.Combine(_paths.PackagesDirectory, "web", "1.2.3");
        _installed.With("web", "1.2.3", root);
        _configuration.With(
            new PackageConfiguration
            {
                PackageId = Web, Version = "1.2.3", DeclarationRevision = "1",
                Values = new Dictionary<string, string> { ["port"] = "8080", ["key"] = Key, ["note"] = "not asked for" },
            },
            root);
        _services.Seed(ServiceName.Derive(Web, "1.2.3"), ServiceRunState.Running);
    }

    public void Dispose() => _directory.Dispose();

    private ProblemReports Reports() => new(
        _paths, _installed, _configuration, new Values(), new FakeServiceEndpointSource { Ports = [8080] }, _services, _projects,
        new FakeProjectTypes(), _operations, _diagnostics, new LogFiles(new Declared(_directory.Path), _paths, NullLogger<LogFiles>.Instance),
        new TestClock(), NullLogger<ProblemReports>.Instance);

    private string Log(string name, params string[] lines)
    {
        var path = Path.Combine(_directory.Path, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path, lines);
        return path;
    }

    [Fact]
    public async Task The_summary_says_what_is_installed_what_was_done_and_what_was_found()
    {
        await _operations.RecordAsync(new OperationHistoryEntry
        {
            OperationId = Guid.NewGuid(), StartedAt = DateTimeOffset.UnixEpoch, CompletedAt = DateTimeOffset.UnixEpoch, PackageId = Web,
            Version = "1.2.3", Operation = "repair", Outcome = OperationOutcome.Failed, ProblemCode = ProblemCodes.StepExtractFailed,
            StepsCompleted = 0, StepsTotal = 2,
        });
        await _diagnostics.RecordAsync(new DiagnosticRunRecord
        {
            RunId = Guid.NewGuid(), StartedAt = DateTimeOffset.UnixEpoch, CompletedAt = DateTimeOffset.UnixEpoch, NotAssessed = [],
            Findings =
            [
                new DiagnosticFinding
                {
                    Category = DiagnosticCategory.PortConflict, Code = ProblemCodes.DiagnosticPortInUse, Severity = ProblemSeverity.Warning,
                    Component = "web:8080", Detail = "other.exe",
                },
            ],
        });

        var summary = (await Reports().CollectAsync()).Parts[0];

        Assert.Equal(ProblemReports.SummaryName, summary.Name);
        Assert.Contains("Windows", summary.Text, StringComparison.Ordinal);
        Assert.Contains("web 1.2.3 | port 8080 | Running | ", summary.Text, StringComparison.Ordinal);
        Assert.Contains($"repair web 1.2.3 | Failed | {ProblemCodes.StepExtractFailed} | steps 0/2", summary.Text, StringComparison.Ordinal);
        Assert.Contains($"Warning | PortConflict | {ProblemCodes.DiagnosticPortInUse} | web:8080 | other.exe", summary.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("not asked for", summary.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_end_of_each_log_is_there_without_secrets_and_without_the_user()
    {
        var project = Directory.CreateDirectory(Path.Combine(_directory.Path, "shop")).FullName;
        await File.WriteAllTextAsync(Path.Combine(project, ".env"), "DB_PASSWORD=\"four words of it\"\nAPP_NAME=Shop\n");
        await _projects.AddAsync(new Project
        {
            Id = ProjectId.New(), Name = "shop", Location = project, Type = ProjectType.TryCreate("acme", out var type) ? type.Value : default,
            Origin = ProjectOrigin.Registered, RegisteredAt = DateTimeOffset.UnixEpoch,
        });

        Log("logs/devserver-20261224.log", $"2026 started for {Environment.UserName} on {Environment.MachineName}");
        Log("web-errors.log", [.. Enumerable.Range(1, 500).Select(number => $"line {number}."), $"master key is {Key}", new string('x', 9000)]);
        Log("logs/services/DevServer_project_1_queue.log", "connected with four words of it to Shop", @"at C:\Users\Somebody Else\x.php");

        var parts = (await Reports().CollectAsync()).Parts.ToDictionary(part => part.Name, part => part.Text);

        Assert.Equal(["logs/DevServer_project_1_queue.txt", "logs/devserver.txt", "logs/web-1.2.3-errors.txt", "report.txt"], parts.Keys.Order(StringComparer.Ordinal));
        var errors = parts["logs/web-1.2.3-errors.txt"].TrimEnd().Split(Environment.NewLine);
        Assert.Equal(ProblemReports.LinesOfALog, errors.Length);
        Assert.Equal("line 403.", errors[0]);
        Assert.Equal("master key is [removed]", errors[^2]);
        Assert.True(errors[^1].Length < ProblemReports.LettersOfALine + 10);
        Assert.Equal($"connected with [removed] to Shop{Environment.NewLine}at C:\\Users\\[user]\\x.php{Environment.NewLine}", parts["logs/DevServer_project_1_queue.txt"]);
        Assert.Contains("[user]", parts["logs/devserver.txt"], StringComparison.Ordinal);
        Assert.All(parts.Values, text =>
        {
            Assert.DoesNotContain(Key, text, StringComparison.Ordinal);
            Assert.DoesNotContain("four words", text, StringComparison.Ordinal);
            Assert.DoesNotContain(@"Users\" + Environment.UserName, text, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task What_is_saved_is_what_was_shown_and_a_folder_that_is_gone_is_reported()
    {
        Log("web-errors.log", "a line");
        var report = await Reports().CollectAsync();

        var saved = await Reports().SaveAsync(report, _directory.Path);

        Assert.True(saved.IsSuccess);
        await using (var zip = await ZipFile.OpenReadAsync(saved.Value!))
        {
            Assert.Equal(report.Parts.Select(part => part.Name), zip.Entries.Select(entry => entry.FullName));
            Assert.Equal(report.Parts.Select(part => part.Text), zip.Entries.Select(entry =>
            {
                using var reader = new StreamReader(entry.Open());
                return reader.ReadToEnd();
            }));
        }

        var refused = await Reports().SaveAsync(report, Path.Combine(_directory.Path, "gone"));
        Assert.Equal(ProblemCodes.ReportNotSaved, Assert.Single(refused.Problems).Code);
    }

    [Fact]
    public void The_catalog_says_which_values_are_secret()
    {
        var provider = ShippedDeclarations.Provider();
        var values = new DevServer.Packages.Declarations.DeclaredValueSource(provider);

        Assert.Equal(["key"], values.Secrets(PackageId.TryCreate("meilisearch", out var search) ? search.Value : default));
        Assert.Empty(values.Secrets(Web));
    }

    private sealed class Values : IDeclaredValueSource
    {
        public IReadOnlyList<string> Secrets(PackageId packageId) => ["key"];

        public OperationResult<DeclaredValues> Required(PackageId packageId, PackageOperation operation) => throw new NotSupportedException();

        public DeclaredSetting Setting(PackageId packageId, string name) => throw new NotSupportedException();
    }

    private sealed class Declared(string directory) : IDeclaredLogSource
    {
        public IReadOnlyList<DeclaredLog> Logs(InstallationRecord record) => [new DeclaredLog(LogKind.Errors, Path.Combine(directory, "web-errors.log"))];
    }
}
