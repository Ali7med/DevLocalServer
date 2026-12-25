using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.EndToEnd;

/// <summary>The application's own layout, moved under one folder.</summary>
internal sealed class RunPaths(string root, string? cache) : IAppPaths
{
    public string ConfigurationDirectory => Path.Combine(root, "Roaming", "DevServer");

    public string DataDirectory => Path.Combine(root, "Local", "DevServer");

    public string LogDirectory => Path.Combine(DataDirectory, "logs");

    public string DefaultDownloadDirectory => cache ?? Path.Combine(DataDirectory, "cache");

    public string PackagesDirectory => Path.Combine(DataDirectory, "packages");

    public string PackageDataDirectory => Path.Combine(DataDirectory, "data");

    public string SharedProgramsDirectory => Path.Combine(root, "Local", "Programs", "DevServer");

    public string ApplicationSettingsFile => Path.Combine(ConfigurationDirectory, "settings.json");

    public string OperationalStoreFile => Path.Combine(DataDirectory, "devserver.db");

    public string InstallationContentDirectory => Path.Combine(AppContext.BaseDirectory, "Content");

    public OperationResult EnsureDirectories()
    {
        foreach (var directory in new[]
        {
            ConfigurationDirectory, LogDirectory, DefaultDownloadDirectory,
            PackagesDirectory, PackageDataDirectory, SharedProgramsDirectory,
        })
        {
            Directory.CreateDirectory(directory);
        }

        return OperationResult.Success();
    }
}

/// <summary>Answers yes where the application would ask the user.</summary>
internal sealed class ApproveEverything : IApprovalService
{
    public Task<ApprovalDecision> RequestAsync(ApprovalRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(ApprovalDecision.Approved);

    public Task<IDisposable?> RequestTogetherAsync(ApprovalBundle bundle, CancellationToken cancellationToken = default) =>
        Task.FromResult<IDisposable?>(new MemoryStream());
}

/// <summary>Keeps a run from changing the user's PATH.</summary>
internal sealed class UntouchedUserPath : IUserPathRegistry
{
    public bool Contains(string directory) => false;

    public OperationResult Register(string directory) => OperationResult.Success();

    public OperationResult Remove(string directory) => OperationResult.Success();

    public ShadowedCommand? Shadowing(string directory) => null;
}

/// <summary>Keeps a run from changing the machine's PATH, which would also raise a UAC prompt.</summary>
internal sealed class UntouchedMachinePath : IMachinePathRegistry
{
    public bool Contains(string directory) => false;

    public Task<OperationResult> RegisterAsync(string directory, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Success());

    public Task<OperationResult> RemoveAsync(string directory, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Success());
}

/// <summary>
/// Remembers what it was asked to trust. The real one changes the user's trusted certificates,
/// and Windows would stop the run to ask about it.
/// </summary>
internal sealed class UntouchedTrust : ICertificateTrust
{
    private readonly HashSet<string> _trusted = [];

    public bool IsTrusted(byte[] certificate) => _trusted.Contains(Convert.ToHexString(certificate));

    public bool Trust(byte[] certificate)
    {
        _trusted.Add(Convert.ToHexString(certificate));
        return true;
    }

    public bool Distrust(byte[] certificate)
    {
        _trusted.Remove(Convert.ToHexString(certificate));
        return true;
    }
}

/// <summary>What Windows runs is the user's. A run neither shows nor touches it.</summary>
internal sealed class NoWindowsServices : IWindowsServices
{
    public IReadOnlyList<WindowsService> Named(System.Text.RegularExpressions.Regex name) => [];

    public ServiceRegistryEntry Query(string service) => ServiceRegistryEntry.Absent;

    public Task<OperationResult> StartAsync(string service, CancellationToken cancellationToken = default) => throw new InvalidOperationException(service);

    public Task<OperationResult> StopAsync(string service, CancellationToken cancellationToken = default) => throw new InvalidOperationException(service);
}
