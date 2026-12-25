namespace DevServer.Core.Abstractions;

/// <summary>
/// Supplies declaration documents to the catalog.
/// </summary>
/// <remarks>
/// <para>
/// This contract exists because the Package Definition layer performs no IO
/// (14-SOLUTION_ARCHITECTURE.md §5.6): it interprets declarations, and something else
/// fetches them. Splitting the two is also what makes the whole declaration format
/// testable without a file system — the parser tests pass strings, not paths.
/// </para>
/// <para>
/// Declarations are shipped product content, read from the installation directory and
/// never written to. A user may not supply their own in Version 1 (CR-1): a declaration
/// selects executables to run and paths to write, so accepting one from an arbitrary
/// location would make the trust chain of §12.5 decorative — the file naming what to
/// verify would itself be unverified.
/// </para>
/// </remarks>
public interface IDeclarationSource
{
    /// <summary>
    /// Reads every available declaration, keyed by an origin label for problem reports.
    /// </summary>
    /// <remarks>
    /// A document that cannot be read is omitted and reported, never thrown: one
    /// unreadable file must not deny the user every other package (CR-10).
    /// </remarks>
    Task<IReadOnlyDictionary<string, string>> ReadAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads a template a declaration renders, or null when it is absent.
    /// </summary>
    /// <param name="name">The template name a declaration gave. Never a path.</param>
    Task<string?> ReadTemplateAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>The shipped list of Project kinds (CR-26), or null when it cannot be read.</summary>
    Task<string?> ReadProjectTypesAsync(CancellationToken cancellationToken = default);

    /// <summary>The shipped list of reasons why a first page fails, or null when it cannot be read.</summary>
    Task<string?> ReadPageProblemsAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

    /// <summary>The servers with an installer of their own (CR-107), or null when it could not be read.</summary>
    Task<string?> ReadOutsideServersAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
}
