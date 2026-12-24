using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>Reads how a Package serves one site per Project out of its declaration (CR-53).</summary>
public interface IDeclaredSiteSource
{
    /// <summary>Null for a Package that declares no sites, or whose port is not known.</summary>
    DeclaredSites? Sites(InstallationRecord record, IReadOnlyDictionary<string, string> configurationValues);
}

/// <summary>How one installation serves sites, with every path resolved.</summary>
public sealed record DeclaredSites
{
    /// <summary>The template that describes one site.</summary>
    public required string Template { get; init; }

    /// <summary>The file every site is written to.</summary>
    public required string File { get; init; }

    /// <summary>The installation's own settings, which have to read <see cref="File"/>.</summary>
    public required string IncludedBy { get; init; }

    public required string InstallRoot { get; init; }

    public required int Port { get; init; }

    /// <summary>The HTTPS port, or null when this Package cannot serve HTTPS.</summary>
    public int? SecurePort { get; init; }

    public string? SecureTemplate { get; init; }

    public string? SecureServerTemplate { get; init; }

    /// <summary>Describes one page as a folder of the web server's own address, or null when it cannot.</summary>
    public string? FolderTemplate { get; init; }

    /// <summary>For a Project that a program of its own answers for, or null when this server cannot pass on (CR-79).</summary>
    public string? AppTemplate { get; init; }

    /// <summary>The same over HTTPS.</summary>
    public string? SecureAppTemplate { get; init; }

    /// <summary>
    /// Refuses every name that is no site's, written after all of them, or null when this server answers
    /// any name with its own first page.
    /// </summary>
    public string? UnknownTemplate { get; init; }

    /// <summary>The same over HTTPS.</summary>
    public string? SecureUnknownTemplate { get; init; }

    /// <summary>The file the folders are written to.</summary>
    public string? FoldersFile { get; init; }

    /// <summary>
    /// Folders inside a Project that are published instead of the Project itself, when they
    /// are where its first page is.
    /// </summary>
    public IReadOnlyList<string> PublicFolders { get; init; } = [];

    /// <summary>The Packages this one may hand a request to, in declared order.</summary>
    public IReadOnlyList<PackageId> Runtimes { get; init; } = [];

    /// <summary>What the installation was configured with, used when the Environment supplies no runtime.</summary>
    public string? RuntimeAddress { get; init; }
}
