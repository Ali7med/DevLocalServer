using System.Globalization;
using DevServer.Core.Abstractions;
using Microsoft.Data.Sqlite;

namespace DevServer.Infrastructure.Storage;

/// <summary>Opens the operational store, the same way for every type that keeps something in it.</summary>
internal static class OperationalConnection
{
    /// <summary>
    /// The window and the program AI tools start use one file. While the other of the two writes,
    /// SQLite itself waits this long for its turn. The provider then asks again until its own command
    /// limit of 30 seconds, so a statement can wait longer than this before it fails.
    /// </summary>
    internal static readonly TimeSpan BusyTimeout = TimeSpan.FromSeconds(5);

    /// <summary>An open connection. The caller disposes it, which gives it back to the provider's pool.</summary>
    public static SqliteConnection Open(IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        // ReadWrite, not ReadWriteCreate: the schema is the migrator's to create. Opening
        // with Create would silently produce an empty database beside a store that failed
        // to open, and every subsequent write would report a missing table instead of the
        // real fault.
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = paths.OperationalStoreFile,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Default,
        }.ToString();

        var connection = new SqliteConnection(connectionString);

        try
        {
            connection.Open();

            // Both settings are per connection. Foreign keys are OFF by default in SQLite, and
            // without them the child rows of what is removed would stay.
            using var command = connection.CreateCommand();
            command.CommandText = string.Create(
                CultureInfo.InvariantCulture,
                $"PRAGMA busy_timeout = {(int)BusyTimeout.TotalMilliseconds}; PRAGMA foreign_keys = ON;");
            command.ExecuteNonQuery();

            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
