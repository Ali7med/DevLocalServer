using Microsoft.Data.Sqlite;

namespace DevServer.Infrastructure.Storage;

/// <summary>
/// Brings an operational store's schema up to date, one ordered step at a time.
/// </summary>
/// <remarks>
/// <para>
/// The applied version is tracked with SQLite's own <c>user_version</c>, so the
/// mechanism needs no bookkeeping table of its own.
/// </para>
/// <para>
/// Each step runs inside its own transaction together with the version bump, so a
/// failure can never leave the store half-migrated: either the step and its new version
/// are both committed, or neither is
/// (14-SOLUTION_ARCHITECTURE.md §10.6).
/// </para>
/// </remarks>
internal static class SqliteSchemaMigrator
{
    public static int ReadVersion(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Applies every migration newer than the store's current version, in order.
    /// </summary>
    /// <returns>The version the store is at once the method returns.</returns>
    public static int Apply(SqliteConnection connection, IReadOnlyList<SchemaMigration> migrations)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(migrations);

        var current = ReadVersion(connection);

        foreach (var migration in migrations.OrderBy(m => m.Version))
        {
            if (migration.Version <= current)
            {
                continue;
            }

            using var transaction = connection.BeginTransaction();

            // Asked again now that nobody else can write. The window and the program that AI tools use both do this
            // at their start, and the other one may have been first while this one waited for the lock.
            current = ReadVersion(connection, transaction);

            if (migration.Version <= current)
            {
                continue;
            }

            using (var step = connection.CreateCommand())
            {
                step.Transaction = transaction;
                step.CommandText = migration.Sql;
                step.ExecuteNonQuery();
            }

            using (var bump = connection.CreateCommand())
            {
                bump.Transaction = transaction;
                // PRAGMA does not accept parameters; the value is an int from our own
                // migration list, never external input, so there is nothing to inject.
                bump.CommandText = $"PRAGMA user_version = {migration.Version};";
                bump.ExecuteNonQuery();
            }

            transaction.Commit();
            current = migration.Version;
        }

        return current;
    }
}
