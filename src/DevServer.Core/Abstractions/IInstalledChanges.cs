using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Says whether what is installed, or its settings, may have been written since they were read, without
/// reading them again.
/// </summary>
/// <remarks>
/// It looks at what was written and not at who wrote it, because it may be this window, the program AI tools
/// start, or the user with an editor.
/// </remarks>
public interface IInstalledChanges
{
    /// <summary>How the records, and the settings files of <paramref name="records"/>, are now.</summary>
    InstalledStamp Stamp(IReadOnlyList<InstallationRecord> records);
}

/// <summary>Two that are equal mean that nothing was written between them.</summary>
/// <param name="Store">Null when it could not be told, and then nothing kept may be trusted.</param>
/// <param name="Settings">How each settings file is.</param>
public sealed record InstalledStamp(string? Store, string Settings);
