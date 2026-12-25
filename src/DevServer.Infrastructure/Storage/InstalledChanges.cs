using System.Globalization;
using System.IO;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Infrastructure.Packages;
using Microsoft.Data.Sqlite;

namespace DevServer.Infrastructure.Storage;

/// <inheritdoc />
/// <remarks>
/// SQLite itself says whether another connection has written, in this process or another one: that is what
/// <c>data_version</c> is. The number means something only within one connection, so this one is kept open, and
/// reads nothing. The time of the database file would not do: Windows may set it late while a file is open.
/// </remarks>
public sealed class InstalledChanges : IInstalledChanges, IDisposable
{
    private readonly IAppPaths _paths;
    private readonly Lock _gate = new();
    private SqliteConnection? _connection;
    private int _opened;
    private bool _disposed;

    public InstalledChanges(IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        _paths = paths;
    }

    /// <inheritdoc />
    public InstalledStamp Stamp(IReadOnlyList<InstallationRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);

        var settings = new StringBuilder();

        foreach (var record in records)
        {
            // A file that is not there has no size, and one that appears is a change.
            var file = new FileInfo(Path.Combine(record.InstallRoot, JsonPackageConfigurationStore.FileName));

            settings.Append(CultureInfo.InvariantCulture, $"{(file.Exists ? file.Length : -1)}:{file.LastWriteTimeUtc.Ticks};");
        }

        return new InstalledStamp(Store(), settings.ToString());
    }

    private string? Store()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return null;
            }

            try
            {
                if (_connection is null)
                {
                    _connection = OperationalConnection.Open(_paths);
                    _opened++;
                }

                using var command = _connection.CreateCommand();
                command.CommandText = "PRAGMA data_version;";

                return string.Create(CultureInfo.InvariantCulture, $"{_opened}:{command.ExecuteScalar()}");
            }
            catch (SqliteException)
            {
                // The store reports its own failures. Here it only means that nothing can be said.
                Close();

                return null;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Close();
        }
    }

    private void Close()
    {
        _connection?.Dispose();
        _connection = null;
    }
}
