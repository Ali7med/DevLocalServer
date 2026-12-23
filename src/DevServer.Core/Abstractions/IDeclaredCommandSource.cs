using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>Reads where a Package keeps its program out of its declaration (CR-58).</summary>
public interface IDeclaredCommandSource
{
    /// <summary>The folder that has to be on the search path for its command to be found, or null.</summary>
    string? DirectoryOf(InstallationRecord record);
}
