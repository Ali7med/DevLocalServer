using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>Application paths rooted inside a temporary directory.</summary>
internal sealed class TestAppPaths : IAppPaths
{
    public TestAppPaths(TemporaryDirectory directory)
    {
        ConfigurationDirectory = Path.Combine(directory.Path, "config");
        DataDirectory = Path.Combine(directory.Path, "data");
        LogDirectory = Path.Combine(directory.Path, "logs");
        DefaultDownloadDirectory = Path.Combine(directory.Path, "cache");
        PackagesDirectory = Path.Combine(directory.Path, "packages");
        PackageDataDirectory = Path.Combine(directory.Path, "data");
        SharedProgramsDirectory = Path.Combine(directory.Path, "programs");
        InstallationContentDirectory = Path.Combine(directory.Path, "content");

        ApplicationSettingsFile = Path.Combine(ConfigurationDirectory, "settings.json");
        OperationalStoreFile = Path.Combine(DataDirectory, "devserver.db");
    }

    public string ConfigurationDirectory { get; }

    public string DataDirectory { get; }

    public string LogDirectory { get; }

    public string DefaultDownloadDirectory { get; }

    public string PackagesDirectory { get; }

    public string PackageDataDirectory { get; }

    public string SharedProgramsDirectory { get; }

    public string ApplicationSettingsFile { get; }

    public string OperationalStoreFile { get; }

    public string InstallationContentDirectory { get; }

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
