using DevServer.Core.Abstractions;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Packages;

/// <summary>
/// Reads shipped declarations and templates from the installation directory.
/// </summary>
/// <remarks>
/// Read-only by construction: this content is versioned with the application and lives
/// where a standard user cannot write (`13` §7.3). Nothing here writes anything.
/// </remarks>
internal sealed class FileDeclarationSource : IDeclarationSource
{
    private const string DeclarationsFolder = "Declarations";
    private const string TemplatesFolder = "Templates";
    private const string ProjectTypesFile = "ProjectTypes.json";
    private const string PageProblemsFile = "PageProblems.json";
    private const string OutsideServersFile = "OutsideServers.json";

    private readonly IAppPaths _paths;
    private readonly ILogger<FileDeclarationSource> _log;

    public FileDeclarationSource(IAppPaths paths, ILogger<FileDeclarationSource> log)
    {
        _paths = paths;
        _log = log;
    }

    public async Task<IReadOnlyDictionary<string, string>> ReadAllAsync(
        CancellationToken cancellationToken = default)
    {
        var directory = Path.Combine(_paths.InstallationContentDirectory, DeclarationsFolder);
        var documents = new Dictionary<string, string>(StringComparer.Ordinal);

        if (!Directory.Exists(directory))
        {
            // Phase 1 shipped no catalog, and a build output without content is a
            // development state rather than a corrupt installation. An empty catalog is a
            // reportable condition, not a failure to start (§14.2 stage 10).
            _log.LogWarning("No declaration directory at {Directory}", directory);
            return documents;
        }

        foreach (var file in Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly))
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                documents[Path.GetFileName(file)] =
                    await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Omitted and reported. One unreadable file must not deny the user every
                // other package (CR-10).
                _log.LogWarning(ex, "Declaration {File} could not be read", Path.GetFileName(file));
            }
        }

        _log.LogInformation("Read {Count} declaration documents", documents.Count);

        return documents;
    }

    public async Task<string?> ReadTemplateAsync(
        string name,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var root = Path.GetFullPath(
            Path.Combine(_paths.InstallationContentDirectory, TemplatesFolder) +
            Path.DirectorySeparatorChar);

        var candidate = Path.GetFullPath(Path.Combine(root, name));

        // The name comes from a declaration, which is external input even when it is
        // shipped: a template name of "../../../Windows/win.ini" would otherwise read a
        // file outside the content directory. Path.Combine does not protect against this
        // on its own — it silently discards the root when the second argument is rooted.
        if (!candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            _log.LogError("Template name {Name} resolves outside the content directory", name);
            return null;
        }

        if (!File.Exists(candidate))
        {
            _log.LogWarning("Template {Name} is missing", name);
            return null;
        }

        try
        {
            return await File.ReadAllTextAsync(candidate, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "Template {Name} could not be read", name);
            return null;
        }
    }

    /// <inheritdoc />
    public Task<string?> ReadProjectTypesAsync(CancellationToken cancellationToken = default) => ReadAsync(ProjectTypesFile, cancellationToken);

    /// <inheritdoc />
    public Task<string?> ReadPageProblemsAsync(CancellationToken cancellationToken = default) => ReadAsync(PageProblemsFile, cancellationToken);

    /// <inheritdoc />
    public Task<string?> ReadOutsideServersAsync(CancellationToken cancellationToken = default) => ReadAsync(OutsideServersFile, cancellationToken);

    private async Task<string?> ReadAsync(string file, CancellationToken cancellationToken)
    {
        try
        {
            return await File
                .ReadAllTextAsync(Path.Combine(_paths.InstallationContentDirectory, file), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "{File} could not be read", file);
            return null;
        }
    }
}
