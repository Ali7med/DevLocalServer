using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Packages;

/// <summary>
/// Verifies an installation by checking that everything its record created is present.
/// </summary>
/// <remarks>
/// Presence only. Reading the files to judge whether they are correct would be a
/// different capability with a different cost, and one no document asks for; asserting
/// more than it checks is the defect this class exists to avoid in the first place.
/// </remarks>
internal sealed class FileInstallationVerifier : IInstallationVerifier
{
    private readonly ILogger<FileInstallationVerifier> _log;

    public FileInstallationVerifier(ILogger<FileInstallationVerifier> log)
    {
        _log = log;
    }

    public Task<IReadOnlyList<string>> MissingPathsAsync(
        InstallationRecord record,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        var root = Path.GetFullPath(record.InstallRoot).TrimEnd(Path.DirectorySeparatorChar);
        var missing = new List<string>();

        foreach (var declared in record.CreatedPaths)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var full = Path.GetFullPath(declared);

            if (File.Exists(full) || Directory.Exists(full))
            {
                continue;
            }

            missing.Add(Relative(root, full));
        }

        if (missing.Count > 0)
        {
            _log.LogWarning(
                "{Count} recorded path(s) are missing from {Package} {Version}",
                missing.Count,
                record.PackageId.Value,
                record.Version);
        }

        return Task.FromResult<IReadOnlyList<string>>(missing);
    }

    /// <summary>
    /// Names a path the way the report should carry it.
    /// </summary>
    /// <remarks>
    /// A path the record placed outside the root has nothing to be relative to, so it is
    /// returned as its file name alone rather than as a full path. That case is already a
    /// reported condition in removal; here it must not become a way for an absolute
    /// machine path to reach the user (`11`).
    /// </remarks>
    private static string Relative(string root, string full) =>
        full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? full[(root.Length + 1)..]
            : Path.GetFileName(full);
}
