using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;

namespace DevServer.Core.Abstractions;

/// <summary>What the services on this computer are for: who uses them, and which ran last (CR-82).</summary>
public interface IServiceUses
{
    /// <summary>The names of the Projects that are given each version, by that version.</summary>
    Task<ILookup<SuppliedPackage, string>> ProjectsAsync(CancellationToken cancellationToken = default);

    /// <summary>The services that ran when somebody last looked, so that they can be started again.</summary>
    IReadOnlyList<string> Last { get; }

    /// <summary>Keeps what runs now. Nothing running is not kept: that is when it is asked for.</summary>
    Task RememberAsync(IReadOnlyList<string> running, CancellationToken cancellationToken = default);
}
