using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>
/// CR-42: a service whose tool is configured by an environment variable is expressible as
/// data — a map on <c>defineService</c> that survives parsing, is resolved with the same
/// substitution its arguments get, reaches both the recorded service definition and the
/// projected registration facts, and never becomes a tool name in a layer scanned for them.
/// </summary>
/// <remarks>
/// These run the map through the declaration layer end to end without a file system, which is
/// the boundary at which the whole format is testable (`14` §5.6). The two halves the map
/// cannot reach from here — the image path the elevated helper writes and the host that reads
/// it — are exercised against the compiled isolated executables in
/// <see cref="Architecture.IsolatedExecutableBehaviourTests"/>.
/// </remarks>
public sealed class ServiceEnvironmentTests
{
    private const string WithEnvironment = """
        {
          "id": "env-sample",
          "name": "Env Sample",
          "type": "Runtime",
          "revision": "1",
          "versions": [{ "version": "1.0.0", "source": "s.zip", "reference": "env/1.0.0" }],
          "discovery": { "path": ["run.exe"] },
          "defaults": { "port": "9000" },
          "operations": {
            "install": [
              { "kind": "extractArchive", "strip": 0 },
              { "kind": "defineService", "executable": "run.exe",
                "arguments": ["-b", "127.0.0.1:{port}"],
                "environment": { "PHP_FCGI_MAX_REQUESTS": "0", "WORKER_ADDRESS": "127.0.0.1:{port}" },
                "readiness": { "kind": "port", "port": "{port}", "timeout": "00:00:30" } }
            ]
          }
        }
        """;

    [Fact]
    public void A_declared_environment_map_survives_parsing()
    {
        var declaration = Parse(WithEnvironment);

        var service = declaration.Operations["install"].OfType<DefineServiceStep>().Single();

        Assert.Equal("0", service.Environment["PHP_FCGI_MAX_REQUESTS"]);

        // Carried verbatim, placeholder and all: substitution is resolution's job, not the
        // parser's.
        Assert.Equal("127.0.0.1:{port}", service.Environment["WORKER_ADDRESS"]);
    }

    [Fact]
    public void An_environment_value_is_substituted_the_way_an_argument_is()
    {
        var service = Parse(WithEnvironment).Operations["install"].OfType<DefineServiceStep>().Single();

        var resolved = StepResolver.Resolve(
            [service],
            new StepResolutionContext
            {
                VersionedRoot = @"C:\install\env-sample\1.0.0",
                ArtifactPath = null,
                Values = new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "9000" },
                Component = "env-sample",
            }).Value!.Single();

        // Emitted under the environment prefix, so the executor and the projection both read
        // the same map, and the {port} it names resolved exactly as it would in an argument.
        Assert.Equal("0", resolved.Parameters["environment.PHP_FCGI_MAX_REQUESTS"]);
        Assert.Equal("127.0.0.1:9000", resolved.Parameters["environment.WORKER_ADDRESS"]);
    }

    [Fact]
    public void An_unknown_placeholder_in_an_environment_value_is_refused()
    {
        // The same closed substitution set the arguments obey. A stray {bogus} that passed
        // here would reach the child's environment as literal braces — a first-start failure
        // pointing nowhere near the declaration that caused it.
        var declaration = """
            {
              "id": "bad-env",
              "name": "Bad Env",
              "type": "Runtime",
              "revision": "1",
              "versions": [{ "version": "1.0.0", "source": "s.zip", "reference": "b/1.0.0" }],
              "discovery": { "path": ["run.exe"] },
              "operations": {
                "install": [
                  { "kind": "defineService", "executable": "run.exe", "arguments": [],
                    "environment": { "X": "{bogus}" },
                    "readiness": { "kind": "processAlive" } }
                ]
              }
            }
            """;

        var result = DeclarationParser.Parse(declaration, "bad-env");

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, problem => problem.Code == ProblemCodes.DeclarationUnknownPlaceholder);
    }

    [Fact]
    public void A_declared_environment_reaches_the_projected_registration_facts()
    {
        // The projection L2 hands the Core (CR-42): a resolved environment read back out of
        // the step and offered as registration data, {port} already substituted.
        var provider = new PackageCatalogProvider();
        provider.Set(PackageCatalog.Load(
            new Dictionary<string, string>(StringComparer.Ordinal) { ["env-sample.json"] = WithEnvironment }));

        var source = new DeclaredServiceSource(provider, TestAppPaths.At(@"C:\DevServer"));

        var record = new InstallationRecord
        {
            PackageId = Id("env-sample"),
            Version = "1.0.0",
            InstallRoot = @"C:\install\env-sample\1.0.0",
            DeclarationRevision = "1",
            InstalledAt = DateTimeOffset.UnixEpoch,
            CreatedPaths = [],
        };

        var service = source.Service(
            record,
            new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "9000" });

        Assert.NotNull(service);
        Assert.Equal("0", service!.Environment["PHP_FCGI_MAX_REQUESTS"]);
        Assert.Equal("127.0.0.1:9000", service.Environment["WORKER_ADDRESS"]);
    }

    [Fact]
    public void A_server_that_cannot_be_given_a_path_with_a_space_is_started_in_its_folder()
    {
        // RustFS splits the path of its data at every space (CR-81), and names of people have them.
        var directory = Path.Combine(AppContext.BaseDirectory, "Content", "Declarations");
        var provider = new PackageCatalogProvider();
        provider.Set(PackageCatalog.Load(
            Directory.GetFiles(directory, "*.json").ToDictionary(file => Path.GetFileName(file), File.ReadAllText, StringComparer.Ordinal)));

        InstallationRecord Record(string id) => new()
        {
            PackageId = Id(id),
            Version = "1.1.0",
            InstallRoot = @"C:\Users\Sara Ahmed\packages",
            DataDirectory = @"C:\Users\Sara Ahmed\data",
            DeclarationRevision = "1",
            InstalledAt = DateTimeOffset.UnixEpoch,
            CreatedPaths = [],
        };

        var source = new DeclaredServiceSource(provider, TestAppPaths.At(@"C:\DevServer"));
        var values = new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "9001", ["filesPort"] = "9000" };
        var files = source.Service(Record("rustfs"), values)!;

        Assert.Equal(@"C:\Users\Sara Ahmed\data\1", Path.GetFullPath(files.WorkingDirectory!));
        Assert.DoesNotContain(files.Arguments, argument => argument.Contains(' ', StringComparison.Ordinal));

        // Every other one is started in its installed root.
        Assert.Null(source.Service(Record("mailpit"), new Dictionary<string, string>(values) { ["mailPort"] = "1025" })!.WorkingDirectory);
    }

    [Theory]
    [InlineData("C:/Windows")]
    [InlineData("{dataDir}/../..")]
    [InlineData("{bogus}")]
    public void A_service_is_not_started_in_a_folder_outside_its_own(string folder)
    {
        var refused = DeclarationParser.Parse(
            WithEnvironment.Replace("\"arguments\": [\"-b\"", $"\"workingDirectory\": \"{folder}\", \"arguments\": [\"-b\"", StringComparison.Ordinal), "test");

        Assert.False(refused.IsSuccess);
    }

    [Fact]
    public void The_shipped_php_declaration_sets_the_recycle_count_to_zero()
    {
        // The user-facing point of CR-42: php-cgi exits after a built-in number of requests
        // and takes the host with it. Zero means never recycle, so the service does not stop
        // itself on a working day. Read from the file that ships, so it is this value and not
        // a copy of it that is asserted.
        var directory = Path.Combine(AppContext.BaseDirectory, "Content", "Declarations");
        var php = Parse(File.ReadAllText(Path.Combine(directory, "php.json")));

        foreach (var operation in new[] { "install", "update", "repair" })
        {
            var service = php.Operations[operation].OfType<DefineServiceStep>().Single();

            Assert.Equal("0", service.Environment["PHP_FCGI_MAX_REQUESTS"]);
        }
    }

    private static PackageDeclaration Parse(string content)
    {
        var result = DeclarationParser.Parse(content, "test");

        Assert.True(result.IsSuccess, string.Join("; ", result.Problems.Select(problem => problem.Code)));

        return result.Value!;
    }

    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id!.Value;
    }
}
