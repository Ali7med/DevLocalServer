using System.IO;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Storage;

/// <summary>
/// The SQLite operational store (10-TECHNOLOGY_STACK.md).
/// </summary>
/// <remarks>
/// <para>
/// Phase 1 delivers the bootstrap: create or open the file, apply the connection
/// settings the application depends on, and bring the schema to the current version.
/// </para>
/// <para>
/// This type holds no open connection. Connections are pooled by the provider, so the
/// correct shape is open-use-dispose per operation; a long-lived connection would
/// serialize every caller through one handle and keep a write lock alive across idle
/// time.
/// </para>
/// </remarks>
internal sealed class SqliteOperationalStore : IOperationalStore
{
    private readonly IAppPaths _paths;
    private readonly ILogger<SqliteOperationalStore> _log;

    public SqliteOperationalStore(IAppPaths paths, ILogger<SqliteOperationalStore> log)
    {
        _paths = paths;
        _log = log;
    }

    public int SchemaVersion { get; private set; }

    public bool IsInitialized { get; private set; }

    public Task<OperationResult> InitializeAsync(CancellationToken cancellationToken = default)
    {
        // SQLite's ADO.NET provider is synchronous underneath; the async signature exists
        // so callers stay uniform and the UI thread is never blocked by the caller.
        return Task.Run(Initialize, cancellationToken);
    }

    private OperationResult Initialize()
    {
        var path = _paths.OperationalStoreFile;

        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Default,
            }.ToString();

            using var connection = new SqliteConnection(connectionString);
            connection.Open();

            ApplyConnectionSettings(connection);

            try
            {
                SchemaVersion = SqliteSchemaMigrator.Apply(connection, SchemaMigrations.All);
            }
            catch (SqliteException ex)
            {
                _log.LogError(ex, "Operational store schema migration failed at {Path}", path);
                return OperationResult.Failure(Problem.Critical(
                    ProblemCodes.StorageMigrationFailed,
                    component: path,
                    detail: ex.Message));
            }

            IsInitialized = true;
            _log.LogInformation(
                "Operational store ready at schema version {SchemaVersion}",
                SchemaVersion);

            return OperationResult.Success();
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            _log.LogError(ex, "Operational store could not be opened at {Path}", path);
            return OperationResult.Failure(Problem.Critical(
                ProblemCodes.StorageOpenFailed,
                component: path,
                detail: ex.Message));
        }
    }

    private static void ApplyConnectionSettings(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();

        // Foreign keys are OFF by default in SQLite — every connection must turn them on
        // or declared relationships are silently unenforced.
        // WAL is set once per database and persists: it stops readers blocking the writer,
        // which matters as soon as a background operation runs while the UI reads.
        command.CommandText =
            """
            PRAGMA foreign_keys = ON;
            PRAGMA journal_mode = WAL;
            """;

        command.ExecuteNonQuery();
    }
}
