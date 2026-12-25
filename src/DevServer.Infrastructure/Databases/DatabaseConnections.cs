using System.Runtime.InteropServices;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Databases;

/// <summary>Keeps the connections in <c>connections.json</c>, with passwords only this user of Windows can read (CR-109).</summary>
/// <remarks>
/// Read again when the file has changed: the program that answers an AI tool is another one than the window, and both
/// sign in with what is saved here.
/// </remarks>
internal sealed class DatabaseConnections(IJsonFileStore store, IAppPaths paths, ILogger<DatabaseConnections> log) : IDatabaseConnections, IDisposable
{
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly Lock _reading = new();

    private IReadOnlyList<DatabaseConnection> _current = [];
    private DateTime _readAt;

    private string PathOf => Path.Combine(paths.DataDirectory, "connections.json");

    /// <inheritdoc />
    public IReadOnlyList<DatabaseConnection> Current
    {
        get
        {
            lock (_reading)
            {
                var written = File.GetLastWriteTimeUtc(PathOf);

                if (written != _readAt)
                {
                    _current = Read();
                    _readAt = written;
                }

                return _current;
            }
        }
    }

    /// <inheritdoc />
    public Task<OperationResult> SaveAsync(DatabaseConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);

        return ChangeAsync(
            all => all.Any(connection.IsSame) ? [.. all.Select(other => connection.IsSame(other) ? connection : other)] : [.. all, connection],
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<OperationResult> RemoveAsync(DatabaseConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);

        return ChangeAsync(all => [.. all.Where(other => !connection.IsSame(other))], cancellationToken);
    }

    public void Dispose() => _one.Dispose();

    private async Task<OperationResult> ChangeAsync(
        Func<IReadOnlyList<DatabaseConnection>, IReadOnlyList<DatabaseConnection>> change, CancellationToken cancellationToken)
    {
        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var changed = change(Current);
            var written = await store.WriteAsync(PathOf, changed.Select(Entry.Of).ToList(), cancellationToken).ConfigureAwait(false);

            if (written.IsSuccess)
            {
                lock (_reading)
                {
                    _current = changed;
                    _readAt = File.GetLastWriteTimeUtc(PathOf);
                }
            }

            return written.IsSuccess || written.IsCancelled ? written
                : OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseConnectionsUnwritable, detail: PathOf));
        }
        catch (Exception ex) when (ex is ExternalException)
        {
            log.LogError(ex, "Windows could not protect a password, and nothing was saved");
            return OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseConnectionsUnwritable, detail: ex.Message));
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>A file that cannot be read is put aside by the store, and there are none.</summary>
    private IReadOnlyList<DatabaseConnection> Read()
    {
        // Not on the caller's thread, which can be the window's: nothing in there waits for it.
        var entries = Task.Run(() => store.ReadAsync<List<Entry>>(PathOf)).GetAwaiter().GetResult().Value ?? [];

        return [.. entries.Select(entry => entry.Connection(log)).OfType<DatabaseConnection>()];
    }

    /// <summary>How one is written down.</summary>
    internal sealed record Entry(
        string? Package, string? Id, bool IsAdded, string? Name, string? Host, int Port, string? User, string? Password, bool BacksUp = true, string? Folder = null, bool IsEncrypted = false)
    {
        public static Entry Of(DatabaseConnection connection) => new(
            connection.PackageId.Value, connection.Id, connection.IsAdded, connection.Name, connection.Host, connection.Port, connection.User,
            connection.Password.Length == 0 ? null : Convert.ToBase64String(WindowsSecret.Protect(Encoding.UTF8.GetBytes(connection.Password))),
            connection.BacksUp, connection.Folder.Length == 0 ? null : connection.Folder, connection.IsEncrypted);

        public DatabaseConnection? Connection(ILogger log) => PackageId.TryCreate(Package, out var package) && Id is { Length: > 0 }
            ? new DatabaseConnection
            {
                PackageId = package.Value, Id = Id, IsAdded = IsAdded, Name = Name ?? string.Empty, Host = Host ?? string.Empty,
                Port = Port, User = User ?? string.Empty, Password = Readable(log), BacksUp = BacksUp, Folder = Folder ?? string.Empty, IsEncrypted = IsEncrypted,
            }
            : null;

        /// <summary>Empty when it was written by another user or on another computer. The server then says that it is wrong.</summary>
        private string Readable(ILogger log)
        {
            if (string.IsNullOrEmpty(Password))
            {
                return string.Empty;
            }

            try
            {
                return Encoding.UTF8.GetString(WindowsSecret.Unprotect(Convert.FromBase64String(Password)));
            }
            catch (Exception ex) when (ex is ExternalException or FormatException)
            {
                log.LogWarning(ex, "The password of the connection {Id} cannot be read here", Id);
                return string.Empty;
            }
        }
    }
}
