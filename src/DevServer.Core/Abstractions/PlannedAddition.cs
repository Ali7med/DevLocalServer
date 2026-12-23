using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;

namespace DevServer.Core.Abstractions;

/// <summary>A module to download and put into an installation (CR-62).</summary>
public sealed record PlannedAddition
{
    /// <summary>Its name among the modules of the Package it goes into.</summary>
    public required string Name { get; init; }

    /// <summary>What it is kept and verified under.</summary>
    public required PackageId PackageId { get; init; }

    public required string Version { get; init; }

    /// <summary>Its own version, without the release line it is made for.</summary>
    public required string ShownVersion { get; init; }

    /// <summary>Where it goes, inside the installation.</summary>
    public required string Target { get; init; }

    /// <summary>The name of the one file wanted, when what is fetched is an archive.</summary>
    public string? Entry { get; init; }

    public required DeclaredArtifact Artifact { get; init; }

    /// <summary>Whether it is an archive that is unpacked over the Package's own (CR-80), and not one file.</summary>
    public bool IsPart { get; init; }
}
