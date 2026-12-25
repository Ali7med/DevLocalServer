using System.Text.RegularExpressions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>The services Windows runs itself. Anybody may look at them; to start or stop one Windows asks the user.</summary>
public interface IWindowsServices
{
    /// <summary>Those whose name fits, in the order of their names.</summary>
    IReadOnlyList<WindowsService> Named(Regex name);

    /// <summary>What Windows says about one now.</summary>
    ServiceRegistryEntry Query(string service);

    /// <summary>Starts it, and returns when it runs. Windows asks the user first.</summary>
    Task<OperationResult> StartAsync(string service, CancellationToken cancellationToken = default);

    /// <summary>Stops it and what depends on it, and returns when it has ended. Windows asks the user first.</summary>
    Task<OperationResult> StopAsync(string service, CancellationToken cancellationToken = default);
}

/// <param name="Program">The full path of what it runs, or an empty text when Windows does not say.</param>
public sealed record WindowsService(string Name, string Program);
