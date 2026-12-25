using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.RepositoryManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>What an installation is given when nobody is asked for it (CR-67).</summary>
public sealed class PackageInstallerTests
{
    private static readonly PackageId Runtime = Id("runtime");
    private static readonly PackageId Files = Id("files");

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : default;

    [Theory]
    [InlineData("9001", "9000", "9002", "9003")]    // both taken: the case that gave one port twice
    [InlineData("9000", "9001", "9002", "9003")]
    [InlineData("9002", "9002", "9002", "9003")]
    [InlineData("8025", "1025", "8025", "1025")]
    public async Task Two_ports_of_one_package_are_never_the_same(string page, string files, string givenPage, string givenFiles)
    {
        var records = new[] { ("8.5", 9000), ("8.6", 9001) }
            .Select(entry => (Record: FakeVersionManager.Record(Runtime, entry.Item1), Port: entry.Item2)).ToArray();
        var configuration = new FakePackageConfigurationStore();

        foreach (var (record, port) in records)
        {
            configuration.With(
                new PackageConfiguration
                {
                    PackageId = Runtime, Version = record.Version, DeclarationRevision = "1",
                    Values = new Dictionary<string, string> { ["port"] = port.ToString(CultureInfo.InvariantCulture) },
                },
                record.InstallRoot);
        }

        var catalog = new FakePackageIndexSource { Packages = [FakePackageIndexSource.Summary("runtime", PackageType.Runtime), FakePackageIndexSource.Summary("files")] };
        var versions = new FakeVersionManager { Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>> { [Runtime] = [.. records.Select(entry => entry.Record)] } };
        var planner = new FakePackageOperationPlanner
        {
            // What it was asked for is all that is looked at.
            RefusesInstall = Problem.Error(ProblemCodes.PlanValueNotSupplied),
            Requires = new DeclaredValues
            {
                Values = [FakeDeclaredValueSource.Value("port", page), FakeDeclaredValueSource.Value("filesPort", files)],
                RequiresDataDirectory = false,
            },
        };

        var installer = new PackageInstaller(
            new FakePackageOperations(), planner,
            new FakeRepositoryOperations
            {
                Versions = new Dictionary<PackageId, IReadOnlyList<AvailableVersion>>
                {
                    [Files] = [new AvailableVersion { Version = "1.1", InLocalCache = true, Availability = VersionAvailability.Cached }],
                },
            },
            versions, catalog, new FakeDeclaredRuntimeAddressSource(), new NoRuntimes(),
            new FreePorts(new InstalledServices(catalog, versions, configuration), new FakeDeclaredValueSource(), new FakePortProbe()), new FakeProjectBuilder(), TestAppPaths.At(@"C:\DevServer"),
            FakeApprovalService.Approving());

        await installer.InstallAsync([new WantedPackage(Files)]);

        var given = Assert.Single(planner.Installs).SuppliedValues;
        Assert.Equal((givenPage, givenFiles), (given["port"], given["filesPort"]));
    }

    [Theory]
    [InlineData(ProblemCodes.PackageVersionAlreadyInstalled, true)]
    [InlineData(ProblemCodes.StepExtractFailed, false)]
    public async Task What_somebody_else_has_installed_meanwhile_is_there(string code, bool isThere)
    {
        var catalog = new FakePackageIndexSource { Packages = [FakePackageIndexSource.Summary("files")] };
        var versions = new FakeVersionManager();
        var packages = new FakePackageOperations
        {
            Installing = (request, _) => Task.FromResult(new InstallReport
            {
                PackageId = request.PackageId, Version = request.Version, Result = OperationResult.Failure(Problem.Error(code)),
            }),
        };
        var installer = new PackageInstaller(
            packages, new FakePackageOperationPlanner { Requires = new DeclaredValues { Values = [], RequiresDataDirectory = false } },
            new FakeRepositoryOperations
            {
                Versions = new Dictionary<PackageId, IReadOnlyList<AvailableVersion>>
                {
                    [Files] = [new AvailableVersion { Version = "1.1", InLocalCache = true, Availability = VersionAvailability.Cached }],
                },
            },
            versions, catalog, new FakeDeclaredRuntimeAddressSource(), new NoRuntimes(),
            new FreePorts(new InstalledServices(catalog, versions, new FakePackageConfigurationStore()), new FakeDeclaredValueSource(), new FakePortProbe()),
            new FakeProjectBuilder(), TestAppPaths.At(@"C:\DevServer"), FakeApprovalService.Approving());

        Assert.Equal(isThere, (await installer.InstallAsync([new WantedPackage(Files)])).IsSuccess);
        Assert.Single(packages.Installs);
    }

    private sealed class NoRuntimes : IRuntimeAddresses
    {
        public Task<IReadOnlyList<RuntimeAddress>> ForAsync(PackageId package, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RuntimeAddress>>([]);
    }
}
