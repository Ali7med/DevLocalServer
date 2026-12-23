using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Storage;

/// <summary>The downloads that are over, in the operational store (CR-85).</summary>
internal sealed class SqliteDownloadHistory(IAppPaths paths, IOperationalStore store, ILogger<SqliteDownloadHistory> log) : IDownloadHistory
{
    /// <summary>More than anyone reads, and few enough for one list.</summary>
    internal const int Kept = 200;

    private const string Component = "DownloadHistory";

    public Task<OperationResult> AddAsync(DownloadRecord record, CancellationToken cancellationToken = default) => Task.Run(
        () => Run(connection =>
        {
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT INTO Download
                    (DownloadId, Name, Version, PackageId, Address, StartedAt, TookMilliseconds, BytesReceived, TotalBytes, Outcome, ProblemCode)
                VALUES
                    ($DownloadId, $Name, $Version, $PackageId, $Address, $StartedAt, $Took, $BytesReceived, $TotalBytes, $Outcome, $ProblemCode);

                DELETE FROM Download WHERE Sequence <= (SELECT MAX(Sequence) FROM Download) - $Kept;
                """;
            command.Parameters.AddWithValue("$DownloadId", record.Id.ToString("N"));
            command.Parameters.AddWithValue("$Name", record.Subject.Name);
            command.Parameters.AddWithValue("$Version", (object?)record.Subject.Version ?? DBNull.Value);
            command.Parameters.AddWithValue("$PackageId", (object?)record.Subject.Package?.Value ?? DBNull.Value);
            command.Parameters.AddWithValue("$Address", (object?)record.Address?.AbsoluteUri ?? DBNull.Value);
            command.Parameters.AddWithValue("$StartedAt", record.StartedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$Took", (long)record.Took.TotalMilliseconds);
            command.Parameters.AddWithValue("$BytesReceived", record.BytesReceived);
            command.Parameters.AddWithValue("$TotalBytes", (object?)record.TotalBytes ?? DBNull.Value);
            command.Parameters.AddWithValue("$Outcome", record.Outcome.ToString());
            command.Parameters.AddWithValue("$ProblemCode", (object?)record.ProblemCode ?? DBNull.Value);
            command.Parameters.AddWithValue("$Kept", Kept);
            command.ExecuteNonQuery();
            transaction.Commit();
        }),
        cancellationToken);

    public Task<OperationResult> ClearAsync(CancellationToken cancellationToken = default) => Task.Run(
        () => Run(connection =>
        {
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM Download;";
            command.ExecuteNonQuery();
        }),
        cancellationToken);

    public Task<OperationResult<IReadOnlyList<DownloadRecord>>> ReadAsync(CancellationToken cancellationToken = default) => Task.Run(
        () =>
        {
            var records = new List<DownloadRecord>();
            var result = Run(connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText =
                    """
                    SELECT DownloadId, Name, Version, PackageId, Address, StartedAt, TookMilliseconds, BytesReceived, TotalBytes, Outcome, ProblemCode
                    FROM Download ORDER BY Sequence DESC;
                    """;
                using var reader = command.ExecuteReader();

                while (reader.Read())
                {
                    records.Add(Read(reader));
                }
            });

            return result.IsSuccess
                ? OperationResult<IReadOnlyList<DownloadRecord>>.Success(records)
                : OperationResult<IReadOnlyList<DownloadRecord>>.Failure([.. result.Problems]);
        },
        cancellationToken);

    private static DownloadRecord Read(SqliteDataReader reader) => new()
    {
        Id = Guid.ParseExact(reader.GetString(0), "N"),
        Subject = new DownloadSubject(
            reader.GetString(1),
            Text(reader, 2),
            Text(reader, 3) is { } name && PackageId.TryCreate(name, out var package) ? package : null),
        Address = Text(reader, 4) is { } address ? new Uri(address) : null,
        StartedAt = DateTimeOffset.ParseExact(reader.GetString(5), "O", CultureInfo.InvariantCulture),
        Took = TimeSpan.FromMilliseconds(reader.GetInt64(6)),
        BytesReceived = reader.GetInt64(7),
        TotalBytes = reader.IsDBNull(8) ? null : reader.GetInt64(8),
        Outcome = Enum.Parse<DownloadOutcome>(reader.GetString(9)),
        ProblemCode = Text(reader, 10),
    };

    private static string? Text(SqliteDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetString(column);

    private OperationResult Run(Action<SqliteConnection> work)
    {
        if (!store.IsInitialized)
        {
            return OperationResult.Failure(Problem.Error(ProblemCodes.DownloadHistoryUnavailable, Component));
        }

        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = paths.OperationalStoreFile,
                Mode = SqliteOpenMode.ReadWrite,
            }.ToString());
            connection.Open();
            work(connection);

            return OperationResult.Success();
        }
        catch (Exception ex) when (ex is SqliteException or FormatException or ArgumentException)
        {
            log.LogError(ex, "The list of earlier downloads could not be read or written");

            return OperationResult.Failure(Problem.Error(ProblemCodes.DownloadHistoryUnavailable, Component, ex.Message));
        }
    }
}
