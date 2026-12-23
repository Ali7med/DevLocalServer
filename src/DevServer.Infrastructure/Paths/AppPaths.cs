using System.IO;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Infrastructure.Paths;

/// <summary>
/// Resolves application locations from the platform's standard user folders.
/// </summary>
/// <remarks>
/// <para>
/// No absolute path is compiled in — every location derives from a folder the operating
/// system reports, so the application behaves correctly for any user on any machine.
/// </para>
/// <para>
/// Configuration is roaming and the operational store is local, per
/// 14-SOLUTION_ARCHITECTURE.md §10.3: settings are small user preferences that should
/// follow the user, while the store grows and is machine-specific.
/// </para>
/// <para>
/// Public because the composition root constructs it directly: the log directory must be
/// known before the container exists, since logging is established before every stage
/// that could fail (14-SOLUTION_ARCHITECTURE.md §14.1). Naming a concrete type is the
/// composition root's privilege and no other layer's.
/// </para>
/// </remarks>
public sealed class AppPaths : IAppPaths
{
    private const string ApplicationFolderName = "DevServer";

    public AppPaths()
        : this(Of(Environment.SpecialFolder.ApplicationData), Of(Environment.SpecialFolder.LocalApplicationData))
    {
    }

    /// <summary>The same folders under another one, so that a check never touches the user's own.</summary>
    public static AppPaths Under(string folder) => new(Path.Combine(folder, "Roaming"), Path.Combine(folder, "Local"));

    private static string Of(Environment.SpecialFolder folder) =>
        Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);

    private AppPaths(string roaming, string local)
    {
        ConfigurationDirectory = Path.Combine(roaming, ApplicationFolderName);
        DataDirectory = Path.Combine(local, ApplicationFolderName);
        LogDirectory = Path.Combine(DataDirectory, "logs");
        DefaultDownloadDirectory = Path.Combine(DataDirectory, "cache");

        // Under local user data for the reason IAppPaths.PackagesDirectory gives: the
        // application runs as a standard user (CR-13), and this is the one place it can
        // create a versioned root without asking for privilege.
        PackagesDirectory = Path.Combine(DataDirectory, "packages");

        // Beside the packages root rather than inside it: a versioned root is replaced by
        // every update (CR-23) and deleted by every removal, and the user's data must
        // outlive both (CR-29b, CR-14 rule 2).
        PackageDataDirectory = Path.Combine(DataDirectory, "data");

        // Under the local Programs folder Windows already uses for per-user installations,
        // rather than inside this application's own data: these are directories the user
        // will put on their PATH and open by hand, and burying them in an application's
        // store makes its internal layout part of a path the user types (CR-30).
        SharedProgramsDirectory = Path.Combine(local, "Programs", ApplicationFolderName);

        ApplicationSettingsFile = Path.Combine(ConfigurationDirectory, "settings.json");
        OperationalStoreFile = Path.Combine(DataDirectory, "devserver.db");

        InstallationContentDirectory = Path.Combine(InstallationFolder.Path, "content");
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
        var created = new List<string>();

        foreach (var directory in new[]
                 {
                     ConfigurationDirectory,
                     DataDirectory,
                     LogDirectory,
                     DefaultDownloadDirectory,

                     // Created at startup rather than at first install, so a machine on
                     // which the packages root cannot be written says so once, fatally, at
                     // stage 4 — instead of half-way through the first installation the
                     // user approved.
                     PackagesDirectory,

                     // Same reason as the packages root: a machine where this cannot be
                     // written says so once, fatally, at stage 4 — rather than half way
                     // through the first installation of a Package that hosts data.
                     PackageDataDirectory,
                     SharedProgramsDirectory,
                 })
        {
            try
            {
                Directory.CreateDirectory(directory);
                created.Add(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // Report which directories were established before the failure, so the
                // partial state is described rather than merely failed (Rule 13).
                return OperationResult.Partial(
                    created,
                    [directory],
                    Problem.Critical(
                        ProblemCodes.PathsNotWritable,
                        component: directory,
                        detail: ex.Message));
            }
        }

        return OperationResult.Success();
    }
}
