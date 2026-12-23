using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>What a page showed about its own values, caught before it reached the browser (CR-72).</summary>
/// <param name="Address">The request it happened in.</param>
/// <param name="Ended">Whether the page stopped there.</param>
public sealed record CaughtDump(
    DateTimeOffset At, string File, int Line, string Address, bool Ended, IReadOnlyList<CaughtValue> Values);

/// <param name="Label">The name it was given, or empty.</param>
public sealed record CaughtValue(string Label, string Text);

/// <summary>
/// Catches what sites show with <c>dump()</c> and <c>dd()</c> while the developer wants that.
/// </summary>
/// <remarks>
/// A page that prints its values breaks its own layout, and one that answers with data breaks the
/// program that asked. Caught, they are read beside each other and the page stays as it is.
/// </remarks>
public interface IDumps
{
    bool IsOn { get; }

    /// <summary>What was caught since this application started, newest first.</summary>
    IReadOnlyList<CaughtDump> Caught { get; }

    /// <summary>Raised on any thread when something was caught or cleared.</summary>
    event EventHandler? Changed;

    /// <summary>Starts to catch, if the developer left it on the last time.</summary>
    Task RestoreAsync(CancellationToken cancellationToken = default);

    Task<OperationResult> TurnOnAsync(CancellationToken cancellationToken = default);

    Task<OperationResult> TurnOffAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Tells every installation where to send, also those installed since, and names the ones that were
    /// installed before this existed and need one repair.
    /// </summary>
    Task<DumpSources> RefreshAsync(CancellationToken cancellationToken = default);

    void Clear();
}

/// <param name="Ready">How many installations can send.</param>
/// <param name="NeedRepair">What makes the others able to.</param>
public sealed record DumpSources(int Ready, IReadOnlyList<ProblemFix.Repair> NeedRepair);

/// <summary>Reads from a declaration how its Package sends (Rule 3).</summary>
public interface IDeclaredDumpSource
{
    DeclaredDumpHook? Hook(InstallationRecord record);
}

/// <param name="Script">What the Package reads before every page. There once the installation can send.</param>
/// <param name="Watch">Where it looks whether anybody listens.</param>
public sealed record DeclaredDumpHook(string Script, string Watch);

/// <summary>The place on this computer the values are sent to.</summary>
public interface IDumpListener : IDisposable
{
    /// <summary>Raised on any thread.</summary>
    event EventHandler<CaughtDump>? Caught;

    bool IsOpen { get; }

    OperationResult Open();

    void Close();

    /// <summary>Whether the file is there.</summary>
    bool CanSend(DeclaredDumpHook hook);

    /// <summary>Says at the installation's own place where to send. Withdrawn when it closes.</summary>
    Task<OperationResult> AnnounceAsync(DeclaredDumpHook hook, CancellationToken cancellationToken = default);

    void Withdraw(DeclaredDumpHook hook);
}
