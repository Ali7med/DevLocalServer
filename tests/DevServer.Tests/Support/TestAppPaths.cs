using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>Application paths rooted inside a temporary directory.</summary>
internal sealed class TestAppPaths : IAppPaths
{
    public TestAppPaths(TemporaryDirectory directory)
        : this(directory.Path)
    {
    }

    private TestAppPaths(string directory)
    {
        ConfigurationDirectory = Path.Combine(directory, "config");
        DataDirectory = Path.Combine(directory, "data");
        LogDirectory = Path.Combine(directory, "logs");
        DefaultDownloadDirectory = Path.Combine(directory, "cache");
        PackagesDirectory = Path.Combine(directory, "packages");
        PackageDataDirectory = Path.Combine(directory, "data");
        SharedProgramsDirectory = Path.Combine(directory, "programs");
        InstallationContentDirectory = Path.Combine(directory, "content");

        ApplicationSettingsFile = Path.Combine(ConfigurationDirectory, "settings.json");
        OperationalStoreFile = Path.Combine(DataDirectory, "devserver.db");
    }

    /// <summary>For a test that reads the paths and never the disk.</summary>
    public static TestAppPaths At(string directory) => new(directory);

    public string ConfigurationDirectory { get; }

    public string DataDirectory { get; }

    public string LogDirectory { get; }

    public string DefaultDownloadDirectory { get; }

    public string PackagesDirectory { get; }

    public string PackageDataDirectory { get; }

    public string SharedProgramsDirectory { get; }

    public string ApplicationSettingsFile { get; }

    public string OperationalStoreFile { get; }

    public string InstallationContentDirectory { get; init; }

    public OperationResult EnsureDirectories()
    {
        Directory.CreateDirectory(ConfigurationDirectory);
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LogDirectory);
        Directory.CreateDirectory(DefaultDownloadDirectory);
        Directory.CreateDirectory(PackagesDirectory);
        Directory.CreateDirectory(PackageDataDirectory);
        return OperationResult.Success();
    }
}
