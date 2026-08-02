namespace DevServer.Infrastructure.Storage;

/// <summary>
/// One ordered, forward-only step in the operational store's schema history.
/// </summary>
/// <param name="Version">
/// The version the store reaches once this step has been applied. Versions are
/// contiguous and start at 1.
/// </param>
/// <param name="Sql">The statements that perform the step.</param>
/// <remarks>
/// A migration is never edited once it has shipped — a store created by an earlier build
/// must still open in a later one (Rule 16). Corrections ship as a new step.
/// </remarks>
internal sealed record SchemaMigration(int Version, string Sql);
