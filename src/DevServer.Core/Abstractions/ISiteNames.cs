using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>The Projects' shorter addresses, <c>shop.test</c> beside <c>shop.localhost</c> (CR-70).</summary>
public interface ISiteNames
{
    bool IsOn { get; }

    /// <summary>Gives every Project one. Windows asks the user for permission.</summary>
    Task<OperationResult> TurnOnAsync(CancellationToken cancellationToken = default);

    /// <summary>Takes them out of Windows again. The other addresses work as before.</summary>
    Task<OperationResult> TurnOffAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds the names of Projects that came since, which asks for permission again. Does nothing when
    /// all are there or it is off.
    /// </summary>
    Task<OperationResult> EnsureAsync(CancellationToken cancellationToken = default);
}

/// <summary>The names Windows itself knows (CR-70).</summary>
public interface IHostNames
{
    /// <summary>Those of these that do not lead to this computer yet.</summary>
    IReadOnlyList<string> Missing(IReadOnlyCollection<string> names);

    /// <summary>Whether any name of this application is there.</summary>
    bool HasAny();

    /// <summary>Makes these the names of this application, and no others. Asks for permission.</summary>
    Task<OperationResult> SetAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken = default);
}
