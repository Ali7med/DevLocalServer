using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Tests.Support;

/// <summary>
/// What a Package's declaration says about its service, without a declaration.
/// </summary>
/// <remarks>
/// Answers nothing by default, which is what most of the shipped catalog does and what every
/// test that is not about services needs: a double that invented a service would have every
/// installation in the suite attempt a registration.
/// </remarks>
internal sealed class FakeDeclaredServiceSource : IDeclaredServiceSource
{
    private readonly Dictionary<string, DeclaredService> _services = new(StringComparer.Ordinal);

    /// <summary>Every record this was asked about, so a test can assert it was consulted.</summary>
    public List<PackageId> Asked { get; } = [];

    /// <summary>Declares a service for one Package, as its declaration would.</summary>
    public FakeDeclaredServiceSource Declaring(
        PackageId packageId,
        string displayName = "Sample Service",
        ServiceStartType startType = ServiceStartType.Manual,
        ServiceAccount account = ServiceAccount.LocalSystem,
        int? readinessPort = null,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        _services[packageId.Value] = new DeclaredService
        {
            DisplayName = displayName,
            StartType = startType,
            Account = account,
            Executable = @"C:\sample\bin\server.exe",
            Arguments = ["--config", @"C:\sample\server.ini"],

            // CR-42. Empty unless a test is about the environment reaching the registration.
            Environment = environment ?? new Dictionary<string, string>(StringComparer.Ordinal),
            ReadinessPort = readinessPort,
            // Short on purpose. Readiness is probed a number of times derived from this
            // bound, so a realistic thirty seconds would make every unready-start test wait
            // half a minute to assert something it knew after the first probe.
            ReadinessTimeout = TimeSpan.FromMilliseconds(100),
        };

        return this;
    }

    public DeclaredService? Service(
        InstallationRecord record,
        IReadOnlyDictionary<string, string> configurationValues)
    {
        Asked.Add(record.PackageId);

        return _services.GetValueOrDefault(record.PackageId.Value);
    }
}
